namespace GamaEdtech.Application.Service
{
    using System.Diagnostics.CodeAnalysis;
    using System.Threading.Tasks;

    using EntityFramework.Exceptions.Common;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Core.Extensions.Linq;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Specification;
    using GamaEdtech.Common.DataAccess.Specification.Impl;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Common.Service.Factory;
    using GamaEdtech.Data.Dto.Payment;
    using GamaEdtech.Data.Dto.Provider.PaymentGateway;
    using GamaEdtech.Data.Dto.Subscription;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.Interface;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    public class PaymentService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor, Lazy<IStringLocalizer<PaymentService>> localizer
        , Lazy<ILogger<PaymentService>> logger, Lazy<IGenericFactory<IPaymentGatewayProvider, PaymentGateway>> gatewayFactory, Lazy<IConfiguration> configuration, Lazy<ITransactionService> transactionService
        , Lazy<IIdentityService> identityService, Lazy<IGenericFactory<ICurrencyConverterProvider, Currency>> currencyConverterFactory, Lazy<ISubscriptionQuotaService> subscriptionQuotaService
        , Lazy<IGenericFactory<IRecurringPaymentGatewayProvider, PaymentGateway>> recurringGatewayFactory
        , Lazy<IGooglePlayPurchaseService> googlePlayPurchaseService)
        : LocalizableServiceBase<PaymentService>(unitOfWorkProvider, httpContextAccessor, localizer, logger), IPaymentService
    {
        /// <summary>
        /// Locks the base-currency (USD) reporting amount at verify time. Stablecoins pegged 1:1 to
        /// USD convert directly; other currencies (SOL, GET) have no reliable peg yet and are left
        /// null until a real FX source is introduced.
        /// </summary>
        private static (decimal? BaseCurrencyAmount, decimal? ExchangeRate) ResolveBaseCurrency(Currency currency, decimal amount) =>
            currency == Currency.USD || currency == Currency.USDC || currency == Currency.USDT
                ? (amount, 1m)
                : (null, null);

        public async Task<ResultData<ListDataSource<PaymentDto>>> GetPaymentsAsync(ListRequestDto<Payment>? requestDto = null)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var result = await uow.GetRepository<Payment>().GetManyQueryable(requestDto?.Specification).FilterListAsync(requestDto?.PagingDto);
                var users = await result.List.Select(t => new PaymentDto
                {
                    Id = t.Id,
                    CreationDate = t.CreationDate,
                    VerifyDate = t.VerifyDate,
                    UserId = t.UserId,
                    FirstName = t.User!.FirstName,
                    LastName = t.User.LastName,
                    City = t.User.City != null ? t.User.City.Title : null,
                    State = t.User.City != null && t.User.City.Parent != null ? t.User.City.Parent.Title : null,
                    Country = t.User.City != null && t.User.City.Parent != null && t.User.City.Parent.Parent != null ? t.User.City.Parent.Parent.Title : null,
                    Currency = t.Currency,
                    Amount = t.Amount,
                    Status = t.Status,
                    SourceWallet = t.SourceWallet,
                    Comment = t.Comment,
                    TransactionId = t.TransactionId,
                    Gateway = t.Gateway,
                    Kind = t.Kind,
                }).ToListAsync();
                return new(OperationResult.Succeeded) { Data = new() { List = users, TotalRecordsCount = result.TotalRecordsCount } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<CreatePaymentResponseDto>> CreatePaymentAsync([NotNull] CreatePaymentRequestDto requestDto)
        {
            try
            {
                // A Google Play purchase happens in the Android app and is confirmed with its purchase token, so there is no
                // checkout to start for it, and points can't be bought with it.
                if (requestDto.Gateway == PaymentGateway.GooglePlay)
                {
                    return new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["GooglePlayPurchaseInApp"] },] };
                }

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<Payment, long>();

                var payment = new Payment
                {
                    Amount = requestDto.Amount,
                    Currency = requestDto.Currency,
                    UserId = requestDto.UserId,
                    CreationDate = DateTimeOffset.UtcNow,
                    Status = PaymentStatus.Pending,
                    Gateway = requestDto.Gateway,
                    UserSubscriptionId = requestDto.UserSubscriptionId,
                    CampaignId = requestDto.CampaignId,
                    // Always a subscription's first period here - PurchaseSubscriptionAsync redirects an
                    // existing-subscription purchase to SwitchSubscriptionPlanAsync instead of reaching this
                    // method, and a switch's own charge is recorded separately by
                    // HandlePlanChangeInvoicePaidAsync, never through this Pending-then-verify flow.
                    Kind = requestDto.UserSubscriptionId.HasValue ? PaymentKind.NewSubscription : PaymentKind.PointsTopUp,
                };
                repository.Add(payment);
                _ = await uow.SaveChangesAsync();

                var email = await identityService.Value.GetUsersEmailAsync(new IdEqualsSpecification<ApplicationUser, long>(requestDto.UserId));
                var callbackUrl = $"{configuration.Value.GetValue<string>("PaymentGateway:CallbackBaseUrl")}/payments/{payment.Id}/verify";

                // Only a gateway that both supports recurring billing (Stripe today, GamaTrain never will) and
                // was asked to resolve a specific plan price takes the recurring-checkout path - a plain points
                // top-up (no SubscriptionPlanPriceId) always takes the one-time path below, on any gateway.
                var recurringProvider = requestDto.SubscriptionPlanPriceId.HasValue ? recurringGatewayFactory.Value.GetProvider(requestDto.Gateway) : null;

                ResultData<CreateResponseDto> result;
                if (recurringProvider is not null)
                {
                    if (requestDto.UserSubscriptionId is null)
                    {
                        // Defensive: SubscriptionPlanPriceId is only ever set alongside UserSubscriptionId (both
                        // come from PurchaseSubscriptionAsync together) - guard rather than crash on a caller bug.
                        return new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["InvalidRequest"], }] };
                    }

                    var mapping = await uow.GetRepository<SubscriptionPlanGatewayMapping>()
                        .GetManyQueryable(t => t.SubscriptionPlanPriceId == requestDto.SubscriptionPlanPriceId && t.Gateway == requestDto.Gateway)
                        .Select(t => new { t.ExternalPlanId })
                        .FirstOrDefaultAsync();

                    result = mapping?.ExternalPlanId is null
                        ? new(OperationResult.NotValid) { Errors = [new() { Message = Localizer.Value["RecurringGatewayMappingMissing"], }] }
                        : await recurringProvider.CreateSubscriptionCheckoutAsync(new()
                        {
                            PaymentId = payment.Id,
                            UserSubscriptionId = requestDto.UserSubscriptionId.Value,
                            ExternalPriceId = mapping.ExternalPlanId,
                            Email = email.Data?[0],
                            CallbackUrl = callbackUrl,
                            DiscountPercent = requestDto.DiscountPercent,
                            CampaignId = requestDto.CampaignId,
                            CampaignTitle = requestDto.CampaignTitle,
                        });
                }
                else
                {
                    result = await gatewayFactory.Value.GetProvider(requestDto.Gateway)!.CreateAsync(new()
                    {
                        Amount = requestDto.Amount,
                        Currency = requestDto.Currency,
                        Description = requestDto.Description,
                        Title = requestDto.Title,
                        PaymentId = payment.Id,
                        Email = email.Data?[0],
                        CallbackUrl = callbackUrl,
                    });
                }

                if (result.OperationResult is OperationResult.Succeeded)
                {
                    payment.TransactionId = result.Data?.TransactionId;
                    _ = await uow.SaveChangesAsync();

                    return new(OperationResult.Succeeded)
                    {
                        Data = new()
                        {
                            PaymentId = payment.Id,
                            Url = result.Data?.Url,
                        }
                    };
                }

                var message = result.Errors?.FirstOrDefault().Message;
                _ = await repository.GetManyQueryable(t => t.Id == payment.Id).ExecuteUpdateAsync(t => t
                    .SetProperty(p => p.Status, PaymentStatus.Failed)
                    .SetProperty(p => p.Comment, message)
                    .SetProperty(p => p.VerifyDate, DateTimeOffset.UtcNow));
                return new(OperationResult.Failed) { Errors = result.Errors };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message, }] };
            }
        }

        public async Task<ResultData<bool>> VerifyPaymentAsync([NotNull] VerifyPaymentRequestDto requestDto)
        {
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            var repository = uow.GetRepository<Payment, long>();

            var payment = await repository.GetManyQueryable(t => t.Id == requestDto.Id).Select(t => new
            {
                t.Status,
                t.Currency,
                t.Amount,
                t.Gateway,
                t.UserId,
                t.UserSubscriptionId,
                t.TransactionId,
            }).FirstOrDefaultAsync();

            // Someone else's payment answers exactly like a missing one: verify must not let a caller touch (or learn
            // about) another user's payment - a made-up transaction id used to close it as Failed.
            if (payment is null || (requestDto.UserId.HasValue && requestDto.UserId != payment.UserId))
            {
                return new(OperationResult.NotFound)
                {
                    Errors = [new() { Message = Localizer.Value["PaymentNotFound"] },],
                };
            }

            // A gateway without a checkout (Google Play: confirmed with its purchase token, already Paid) has nothing to verify here.
            var gateway = gatewayFactory.Value.GetProvider(payment.Gateway);
            if (gateway is null)
            {
                return new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["InvalidPaymentStatus"] },] };
            }

            VerifyRequestDto verifyRequest = new()
            {
                PaymentId = requestDto.Id,
                Amount = payment.Amount,
                Currency = payment.Currency,
                TransactionId = requestDto.TransactionId,
            };

            // The redirect, the checkout webhook and the sweep all land here, so the one that comes second finds the
            // payment already Paid. It reports success when the gateway confirms this same transaction is paid for
            // this payment - and grants nothing again.
            if (payment.Status == PaymentStatus.Paid)
            {
                var recheck = await gateway.VerifyAsync(verifyRequest);
                return recheck.OperationResult is OperationResult.Succeeded
                    ? new(OperationResult.Succeeded) { Data = true }
                    : new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["InvalidPaymentStatus"] },] };
            }

            if (payment.Status != PaymentStatus.Pending)
            {
                return new(OperationResult.NotFound)
                {
                    Errors = [new() { Message = Localizer.Value["InvalidPaymentStatus"] },],
                };
            }

            // A gateway that issued its own transaction id at checkout (Stripe: the Checkout Session id) must get that
            // same id back; anything else is rejected without touching the payment.
            if (payment.TransactionId is not null && payment.TransactionId != requestDto.TransactionId)
            {
                return new(OperationResult.NotValid)
                {
                    Errors = [new() { Message = Localizer.Value["PaymentMissMatch"] },],
                };
            }

            var result = await gateway.VerifyAsync(verifyRequest);
            if (result.OperationResult is not OperationResult.Succeeded)
            {
                if (!requestDto.FailWhenUnpaid)
                {
                    return new(result.OperationResult) { Errors = result.Errors, };
                }

                var comment = result.Errors?.FirstOrDefault().Message;
                _ = await repository.GetManyQueryable(t => t.Id == requestDto.Id && t.Status == PaymentStatus.Pending).ExecuteUpdateAsync(t => t
                        .SetProperty(p => p.Status, PaymentStatus.Failed)
                        .SetProperty(p => p.TransactionId, requestDto.TransactionId)
                        .SetProperty(p => p.Comment, comment)
                        .SetProperty(p => p.VerifyDate, DateTimeOffset.UtcNow));

                return new(result.OperationResult) { Errors = result.Errors, };
            }

            var (baseCurrencyAmount, exchangeRate) = ResolveBaseCurrency(payment.Currency, payment.Amount);

            if (payment.UserSubscriptionId.HasValue)
            {
                using var subscriptionTrn = uow.CreateTransactionScope();

                // Persists the gateway's own invoice id (VerifyResponseDto.ExternalInvoiceId) as this first
                // period's TransactionId, not the Checkout Session id requestDto.TransactionId carries - so this
                // period is recorded under the *same* id scheme every later renewal/reconciliation Payment uses
                // (both key off the invoice id - see HandleInvoicePaidAsync/SyncExpirationFromGatewayAsync).
                // Falls back to the Checkout Session id when the gateway doesn't report one (a gateway without
                // invoices at all, or the pre-existing GamaTrain provider, which never sets this field). Found
                // live in production: recording the first period under the Checkout Session id let a later
                // reconciliation-job Payment for the *same* invoice slip past the (TransactionId, Gateway)
                // uniqueness guard - different id, no collision - silently double-recording that charge.
                var firstPeriodTransactionId = result.Data?.ExternalInvoiceId ?? requestDto.TransactionId;

                // Guarded on Pending: a concurrent/duplicate verify call can affect at most one of these.
                var paymentUpdated = await repository.GetManyQueryable(t => t.Id == requestDto.Id && t.Status == PaymentStatus.Pending).ExecuteUpdateAsync(t => t
                    .SetProperty(p => p.Status, PaymentStatus.Paid)
                    .SetProperty(p => p.SourceWallet, result.Data!.SourceWallet)
                    .SetProperty(p => p.TransactionId, firstPeriodTransactionId)
                    .SetProperty(p => p.VerifyDate, DateTimeOffset.UtcNow)
                    .SetProperty(p => p.BaseCurrencyAmount, baseCurrencyAmount)
                    .SetProperty(p => p.ExchangeRate, exchangeRate));
                if (paymentUpdated == 0)
                {
                    return await ConcurrentlyCompletedAsync();
                }

                var activation = await subscriptionQuotaService.Value.ActivateSubscriptionAsync(new()
                {
                    UserSubscriptionId = payment.UserSubscriptionId.Value,
                    ExternalSubscriptionId = result.Data?.ExternalSubscriptionId,
                });
                if (activation.OperationResult is not OperationResult.Succeeded)
                {
                    return new(activation.OperationResult) { Errors = activation.Errors };
                }

                subscriptionTrn.Complete();

                return new(OperationResult.Succeeded) { Data = true };
            }

            var points = await currencyConverterFactory.Value.GetProvider(payment.Currency)!.GetPointsAsync(new()
            {
                Amount = payment.Amount,
                Mint = result.Data!.Mint,
            });
            if (points.OperationResult is not OperationResult.Succeeded)
            {
                return new(points.OperationResult) { Errors = points.Errors, };
            }

            using var trn = uow.CreateTransactionScope();

            // Guarded on Pending like the subscription path: the redirect and the webhook can arrive together, and
            // only the one that flips the row may add the points - without the guard both did, crediting them twice.
            var topUpUpdated = await repository.GetManyQueryable(t => t.Id == requestDto.Id && t.Status == PaymentStatus.Pending).ExecuteUpdateAsync(t => t
                .SetProperty(p => p.Status, PaymentStatus.Paid)
                .SetProperty(p => p.SourceWallet, result.Data!.SourceWallet)
                .SetProperty(p => p.TransactionId, requestDto.TransactionId)
                .SetProperty(p => p.VerifyDate, DateTimeOffset.UtcNow)
                .SetProperty(p => p.BaseCurrencyAmount, baseCurrencyAmount)
                .SetProperty(p => p.ExchangeRate, exchangeRate));
            if (topUpUpdated == 0)
            {
                return await ConcurrentlyCompletedAsync();
            }

            _ = await transactionService.Value.IncreaseBalanceAsync(new()
            {
                UserId = payment.UserId,
                Description = "Payment",
                IdentifierId = requestDto.Id,
                Points = points.Data!.Point,
                TransactionType = TransactionType.Payment,
            });

            trn.Complete();

            return new(OperationResult.Succeeded)
            {
                Data = true,
            };

            // Another confirmation path flipped the row between the read above and this update. Success if it was
            // paid (read through the same context, so no second connection joins the open transaction scope).
            async Task<ResultData<bool>> ConcurrentlyCompletedAsync() =>
                await repository.GetManyQueryable(t => t.Id == requestDto.Id && t.Status == PaymentStatus.Paid).AnyAsync()
                    ? new(OperationResult.Succeeded) { Data = true }
                    : new(OperationResult.NotFound) { Errors = [new() { Message = Localizer.Value["InvalidPaymentStatus"] },] };
        }

        public async Task<ResultData<int>> CompletePendingPaymentsAsync()
        {
            try
            {
                // Old enough that the customer is no longer mid-checkout, recent enough that a checkout never
                // finished isn't re-asked about forever. Only payments with a gateway transaction id at checkout
                // (Stripe) can be looked up; their expiry is closed by the checkout.session.expired webhook.
                var now = DateTimeOffset.UtcNow;
                var from = now.AddDays(-3);
                var to = now.AddHours(-1);
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var pending = await uow.GetRepository<Payment, long>()
                    .GetManyQueryable(t => t.Status == PaymentStatus.Pending && t.TransactionId != null && t.CreationDate >= from && t.CreationDate <= to)
                    .OrderBy(t => t.Id)
                    .Select(t => new { t.Id, t.TransactionId })
                    .Take(200)
                    .ToListAsync();

                var completed = 0;
                foreach (var item in pending)
                {
                    // One payment that throws (a gateway outage, a unique-index collision) must not stop the rest.
                    try
                    {
                        var result = await VerifyPaymentAsync(new() { Id = item.Id, TransactionId = item.TransactionId, FailWhenUnpaid = false, });
                        if (result.OperationResult is OperationResult.Succeeded)
                        {
                            completed++;
                            Logger.Value.LogWarning("CompletePendingPayments: payment {PaymentId} was paid but never confirmed - completed by the sweep", item.Id);
                        }
                    }
                    catch (Exception exc)
                    {
                        Logger.Value.LogException(exc);
                    }
                }

                return new(OperationResult.Succeeded) { Data = completed };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<List<PaymentsSummaryDto>>> GetPaymentsSummaryAsync(ISpecification<Payment>? specification, TimeZoneInfo? timeZone = null)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var zone = timeZone ?? TimeZoneInfo.Utc;
                // Grouped by (Date, Status, Kind) together - one row per combination actually present, not a
                // full cross-product - so the caller can independently pivot by Status (existing
                // Paid/Failed/Pending breakdown) and by Kind (new subscription/renewal/switch/points top-up
                // breakdown) from the same result set, summing across the other dimension for each pivot.
                //
                // "Date" is a calendar day of the caller's time zone, not a UTC day. SQL only aggregates into
                // 15-minute UTC buckets (CreationDate is stored in UTC); those are folded into local days here,
                // with the zone's real offset for each bucket, so DST changes inside the range stay exact.
                var buckets = await uow.GetRepository<Payment>().GetManyQueryable(specification)
                    .GroupBy(t => new { t.CreationDate.Date, t.CreationDate.Hour, Quarter = t.CreationDate.Minute / 15, t.Status, t.Kind })
                    .Select(t => new
                    {
                        t.Key.Date,
                        t.Key.Hour,
                        t.Key.Quarter,
                        t.Key.Status,
                        t.Key.Kind,
                        Amount = t.Sum(p => p.Amount),
                        Count = t.LongCount(),
                    }).ToListAsync();

                var result = buckets
                    .GroupBy(t => new { Date = PaymentsSummaryDto.ToLocalDate(t.Date, t.Hour, t.Quarter, zone), t.Status, t.Kind })
                    .Select(t => new PaymentsSummaryDto
                    {
                        Date = t.Key.Date,
                        Status = t.Key.Status,
                        Kind = t.Key.Kind,
                        Amount = t.Sum(p => p.Amount),
                        Count = t.Sum(p => p.Count),
                    }).OrderBy(t => t.Date).ToList();

                return new(OperationResult.Succeeded) { Data = result };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message },] };
            }
        }

        public async Task<ResultData<bool>> HandleRecurringWebhookAsync(PaymentGateway gateway, [NotNull] HttpRequest request)
        {
            try
            {
                var provider = recurringGatewayFactory.Value.GetProvider(gateway);
                if (provider is null)
                {
                    // Not a gateway that supports recurring billing at all - nothing to do, not an error.
                    return new(OperationResult.Succeeded) { Data = true };
                }

                var parsed = await provider.ParseWebhookEventAsync(request);
                if (parsed.OperationResult is not OperationResult.Succeeded || parsed.Data is null)
                {
                    return new(parsed.OperationResult) { Data = false, Errors = parsed.Errors };
                }

                switch (parsed.Data.EventType)
                {
                    case RecurringWebhookEventType.InvoicePaid when parsed.Data.UserSubscriptionId is long userSubscriptionId:
                        return await HandleInvoicePaidAsync(gateway, userSubscriptionId, parsed.Data.ExternalTransactionId, parsed.Data.PeriodEnd, parsed.Data.Amount);

                    case RecurringWebhookEventType.PlanChangeInvoicePaid when parsed.Data.UserSubscriptionId is long switchUserSubscriptionId:
                        return await HandlePlanChangeInvoicePaidAsync(
                            gateway, switchUserSubscriptionId, parsed.Data.ExternalTransactionId, parsed.Data.Amount,
                            parsed.Data.TargetSubscriptionPlanId, parsed.Data.TargetPricePaid, parsed.Data.TargetBillingInterval);

                    case RecurringWebhookEventType.SubscriptionEnded when parsed.Data.UserSubscriptionId is long userSubscriptionId:
                        var cancellation = await subscriptionQuotaService.Value.CancelSubscriptionAsync(userSubscriptionId);
                        return new(cancellation.OperationResult) { Data = cancellation.Data, Errors = cancellation.Errors };

                    case RecurringWebhookEventType.PaymentFailed when parsed.Data.UserSubscriptionId is long failedUserSubscriptionId:
                        return await HandlePaymentFailedAsync(failedUserSubscriptionId);

                    case RecurringWebhookEventType.CheckoutCompleted when parsed.Data.PaymentId is long completedPaymentId:
                        // Same completion as the browser's verify redirect (whichever comes second is a no-op). The
                        // event's signature was checked, so there is no caller to match against the payment's owner.
                        var completion = await VerifyPaymentAsync(new() { Id = completedPaymentId, TransactionId = parsed.Data.ExternalTransactionId, });
                        if (completion.OperationResult is not OperationResult.Succeeded)
                        {
                            Logger.Value.LogWarning("Checkout webhook could not complete payment {PaymentId}: {Error}", completedPaymentId, completion.Errors?.FirstOrDefault().Message);
                        }

                        return completion;

                    case RecurringWebhookEventType.CheckoutFailed when parsed.Data.PaymentId is long failedPaymentId:
                        return await FailCheckoutAsync(failedPaymentId, parsed.Data.ExternalTransactionId);

                    case RecurringWebhookEventType.StoreSubscriptionChanged when parsed.Data.ExternalSubscriptionId is { } changedToken:
                        return LogStoreSync(await googlePlayPurchaseService.Value.SyncPurchaseAsync(changedToken));

                    case RecurringWebhookEventType.StorePurchaseRefunded when parsed.Data.ExternalSubscriptionId is { } refundedToken:
                        return LogStoreSync(await googlePlayPurchaseService.Value.RecordRefundAsync(refundedToken, parsed.Data.ExternalTransactionId));

                    default:
                        // Ignored, or a recognized event with no resolvable UserSubscriptionId (metadata
                        // missing/corrupt) - not something a client is waiting on, so no-op rather than making
                        // the gateway retry a webhook that will never succeed differently.
                        return new(OperationResult.Succeeded) { Data = true };
                }
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = exc.Message, }] };
            }
        }

        private ResultData<bool> LogStoreSync(ResultData<GooglePlaySyncOutcome> result)
        {
            if (result.OperationResult is not OperationResult.Succeeded)
            {
                // Not fatal: the expiry job reads the same purchase again when the subscription falls due.
                Logger.Value.LogWarning("Google Play notification not applied: {Error}", result.Errors?.FirstOrDefault().Message);
            }

            return new(result.OperationResult) { Data = result.OperationResult is OperationResult.Succeeded, Errors = result.Errors };
        }

        /// <summary>
        /// Closes a checkout that expired unpaid (or whose delayed payment failed) as Failed, so abandoned checkouts no
        /// longer sit Pending forever. Only the Pending payment that checkout was created for is touched.
        /// </summary>
        private async Task<ResultData<bool>> FailCheckoutAsync(long paymentId, string? externalTransactionId)
        {
            var comment = Localizer.Value["CheckoutExpired"].Value;
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            _ = await uow.GetRepository<Payment, long>()
                .GetManyQueryable(t => t.Id == paymentId && t.Status == PaymentStatus.Pending && t.TransactionId == externalTransactionId)
                .ExecuteUpdateAsync(t => t
                    .SetProperty(p => p.Status, PaymentStatus.Failed)
                    .SetProperty(p => p.Comment, comment)
                    .SetProperty(p => p.VerifyDate, DateTimeOffset.UtcNow));

            return new(OperationResult.Succeeded) { Data = true };
        }

        /// <summary>
        /// Records the period's Payment row and renews the subscription - only for the *first* delivery of a
        /// given invoice. <c>Payment.TransactionId</c>+<c>Gateway</c>'s existing unique index is the idempotency
        /// guard against webhook redelivery: a duplicate insert throws <see cref="UniqueConstraintException"/>,
        /// caught below - critically, the renewal call is skipped in that case too, not just the insert, or a
        /// redelivered event would extend ExpirationDate a second time for the same period.
        /// </summary>
        private async Task<ResultData<bool>> HandleInvoicePaidAsync(PaymentGateway gateway, long userSubscriptionId, string? externalTransactionId, DateTimeOffset? periodEnd, decimal? invoiceAmountPaid)
        {
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            var subscriptionInfo = await uow.GetRepository<UserSubscription>()
                .GetManyQueryable(t => t.Id == userSubscriptionId)
                .Select(t => new { t.UserId, t.PricePaid, t.Currency, t.PendingSwitchPricePaid })
                .FirstOrDefaultAsync();
            if (subscriptionInfo is null)
            {
                // The webhook's own metadata pointed at a UserSubscriptionId that doesn't exist locally -
                // nothing to record a payment against. Shouldn't happen (we set that metadata ourselves at
                // checkout), logged for visibility, treated as a no-op rather than erroring the webhook.
                Logger.Value.LogWarning("Recurring webhook InvoicePaid for unknown UserSubscriptionId {UserSubscriptionId}", userSubscriptionId);
                return new(OperationResult.Succeeded) { Data = true };
            }

            // A pending downgrade (UserSubscription.PendingSwitchSubscriptionPlanId) keeps PricePaid at the
            // *old* price until RenewSubscriptionAsync below applies it, at this exact renewal boundary, to
            // match the gateway's own Subscription Schedule - so this invoice is genuinely being charged at
            // PendingSwitchPricePaid, not the still-current PricePaid. Reusing PricePaid here (found live in
            // production: a renewal's recorded Payment amount didn't match what the gateway's own invoice
            // actually charged, the new downgraded price) would silently record every such renewal at the
            // stale pre-downgrade amount. No pending-upgrade equivalent to worry about - an upgrade applies
            // (and bills) immediately via HandlePlanChangeInvoicePaidAsync, never leaves anything pending.
            // The invoice's own AmountPaid is preferred over both whenever the gateway reports it - it is what
            // was actually charged; the local snapshot is only the fallback.
            var amount = invoiceAmountPaid ?? subscriptionInfo.PendingSwitchPricePaid ?? subscriptionInfo.PricePaid;
            var (baseCurrencyAmount, exchangeRate) = ResolveBaseCurrency(subscriptionInfo.Currency, amount);

            bool isFirstDeliveryOfThisInvoice;
            try
            {
                uow.GetRepository<Payment>().Add(new()
                {
                    UserId = subscriptionInfo.UserId,
                    Amount = amount,
                    Currency = subscriptionInfo.Currency,
                    Status = PaymentStatus.Paid,
                    Gateway = gateway,
                    CreationDate = DateTimeOffset.UtcNow,
                    VerifyDate = DateTimeOffset.UtcNow,
                    TransactionId = externalTransactionId,
                    UserSubscriptionId = userSubscriptionId,
                    BaseCurrencyAmount = baseCurrencyAmount,
                    ExchangeRate = exchangeRate,
                    Kind = PaymentKind.Renewal,
                });
                _ = await uow.SaveChangesAsync();
                isFirstDeliveryOfThisInvoice = true;
            }
            catch (UniqueConstraintException)
            {
                isFirstDeliveryOfThisInvoice = false;
            }

            if (!isFirstDeliveryOfThisInvoice)
            {
                // Already recorded (and already renewed) by an earlier delivery of this same invoice event.
                return new(OperationResult.Succeeded) { Data = true };
            }

            var renewal = await subscriptionQuotaService.Value.RenewSubscriptionAsync(userSubscriptionId, periodEnd);
            return new(renewal.OperationResult) { Data = renewal.Data, Errors = renewal.Errors };
        }

        /// <summary>
        /// Records the Payment row for an immediate plan/interval switch's prorated invoice - only for the
        /// *first* delivery (same <c>Payment.TransactionId</c>+<c>Gateway</c> unique-index idempotency guard as
        /// <see cref="HandleInvoicePaidAsync"/>). Deliberately never calls <see cref="ISubscriptionQuotaService.
        /// RenewSubscriptionAsync"/>: unlike an ordinary renewal, this invoice doesn't represent a new billing
        /// period. The plan/price/quota change itself (<c>SubscriptionQuotaService.ApplyPlanSwitchAsync</c>) is
        /// usually already applied synchronously at request time, once <c>SwitchSubscriptionPlanResultDto.
        /// PaymentConfirmed</c> confirmed the charge collected in that same call (fixed 2026-09-20 - it used to
        /// apply unconditionally, before the charge was confirmed at all, granting a higher tier on a card
        /// that then went on to decline paying for it) - in which case <paramref name="targetSubscriptionPlanId"/>
        /// below matches what's already on the subscription and this method only records the payment. If
        /// request-time confirmation instead saw the charge still pending/declined and rejected the switch, and
        /// Stripe's own Smart Retries later succeed on this same invoice, *this* delivery is what applies the
        /// plan/quota change - the metadata `SwitchSubscriptionPlanAsync` stamped onto the gateway subscription
        /// at request time is what lets this delivery still know the intended target plan even though the
        /// request that wanted it already returned a rejection. Calling Renew here would incorrectly push
        /// <c>ExpirationDate</c> forward by a full extra period and reset quota <c>Used</c> to 0 as a side
        /// effect of a mid-cycle upgrade. <paramref name="amount"/> is the invoice's own actually-charged
        /// amount (see <see cref="RecurringWebhookEventDto.Amount"/>'s doc comment for why this can't reuse
        /// <c>UserSubscription.PricePaid</c> the way <see cref="HandleInvoicePaidAsync"/> does).
        /// </summary>
        private async Task<ResultData<bool>> HandlePlanChangeInvoicePaidAsync(
            PaymentGateway gateway, long userSubscriptionId, string? externalTransactionId, decimal? amount,
            long? targetSubscriptionPlanId, decimal? targetPricePaid, BillingInterval? targetBillingInterval)
        {
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            var subscriptionInfo = await uow.GetRepository<UserSubscription>()
                .GetManyQueryable(t => t.Id == userSubscriptionId)
                .Select(t => new { t.UserId, t.Currency, t.SubscriptionPlanId })
                .FirstOrDefaultAsync();
            if (subscriptionInfo is null)
            {
                // The webhook's own metadata pointed at a UserSubscriptionId that doesn't exist locally -
                // nothing to record a payment against. Shouldn't happen (we set that metadata ourselves at
                // checkout), logged for visibility, treated as a no-op rather than erroring the webhook.
                Logger.Value.LogWarning("Recurring webhook PlanChangeInvoicePaid for unknown UserSubscriptionId {UserSubscriptionId}", userSubscriptionId);
                return new(OperationResult.Succeeded) { Data = true };
            }

            var resolvedAmount = amount ?? 0;
            var (baseCurrencyAmount, exchangeRate) = ResolveBaseCurrency(subscriptionInfo.Currency, resolvedAmount);

            bool isFirstDeliveryOfThisInvoice;
            try
            {
                uow.GetRepository<Payment>().Add(new()
                {
                    UserId = subscriptionInfo.UserId,
                    Amount = resolvedAmount,
                    Currency = subscriptionInfo.Currency,
                    Status = PaymentStatus.Paid,
                    Gateway = gateway,
                    CreationDate = DateTimeOffset.UtcNow,
                    VerifyDate = DateTimeOffset.UtcNow,
                    TransactionId = externalTransactionId,
                    UserSubscriptionId = userSubscriptionId,
                    BaseCurrencyAmount = baseCurrencyAmount,
                    ExchangeRate = exchangeRate,
                    Kind = PaymentKind.PlanSwitch,
                });
                _ = await uow.SaveChangesAsync();
                isFirstDeliveryOfThisInvoice = true;
            }
            catch (UniqueConstraintException)
            {
                // Already recorded by an earlier delivery of this same invoice event - benign redelivery.
                isFirstDeliveryOfThisInvoice = false;
            }

            // Closes the gap fixed 2026-09-20 (docs/business/subscriptions.md, "Immediate upgrade granted
            // access before payment was confirmed"): request-time confirmation already applied the plan/quota
            // change when it saw this same charge succeed synchronously, in which case the subscription is
            // already on the target plan and there's nothing left to do here - only apply it if that didn't
            // happen (the charge was still pending/declined at request time, and only this later delivery is
            // what confirms it actually succeeded, on one of Stripe's own retries). Skipped entirely on a
            // redelivery, same as the Payment insert - it would otherwise needlessly re-snapshot quota buckets
            // a second time for a charge already fully processed by the first delivery.
            if (isFirstDeliveryOfThisInvoice && targetSubscriptionPlanId.HasValue && targetPricePaid.HasValue
                && targetBillingInterval is not null && subscriptionInfo.SubscriptionPlanId != targetSubscriptionPlanId.Value)
            {
                var applied = await subscriptionQuotaService.Value.ApplyPlanSwitchAsync(
                    userSubscriptionId, targetSubscriptionPlanId.Value, targetPricePaid.Value, targetBillingInterval);
                if (applied.OperationResult is not OperationResult.Succeeded)
                {
                    return new(applied.OperationResult) { Data = false, Errors = applied.Errors };
                }
            }

            return new(OperationResult.Succeeded) { Data = true };
        }

        /// <summary>
        /// Visibility only - stamps <see cref="UserSubscription.LastPaymentFailedDate"/> so a client can prompt
        /// the user to update their card while Stripe's own Smart Retries are still ongoing. Deliberately never
        /// touches <see cref="UserSubscription.Status"/>/<see cref="UserSubscription.ExpirationDate"/> or quota -
        /// access is unaffected until either ExpirationDate naturally passes or Stripe's retries exhaust and
        /// fire customer.subscription.deleted (unchanged, see HandleRecurringWebhookAsync's SubscriptionEnded
        /// case). Guarded on Active, same idempotency style as CancelSubscriptionAsync - a stray delivery for a
        /// subscription that's already Expired/Cancelled/Pending is a safe no-op, not an error.
        /// </summary>
        private async Task<ResultData<bool>> HandlePaymentFailedAsync(long userSubscriptionId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var affected = await uow.GetRepository<UserSubscription>()
                    .GetManyQueryable(t => t.Id == userSubscriptionId && t.Status == UserSubscriptionStatus.Active)
                    .ExecuteUpdateAsync(t => t.SetProperty(p => p.LastPaymentFailedDate, DateTimeOffset.UtcNow));

                return new(OperationResult.Succeeded) { Data = affected > 0 };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Data = false, Errors = [new() { Message = exc.Message, }] };
            }
        }
    }
}
