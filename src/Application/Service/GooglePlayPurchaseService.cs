namespace GamaEdtech.Application.Service
{
    using System.Diagnostics.CodeAnalysis;
    using System.Linq;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Common.Service.Factory;
    using GamaEdtech.Data.Dto.Provider.PaymentGateway;
    using GamaEdtech.Data.Dto.Subscription;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.Interface;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    /// <inheritdoc cref="IGooglePlayPurchaseService"/>
    public sealed class GooglePlayPurchaseService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor
        , Lazy<IStringLocalizer<GooglePlayPurchaseService>> localizer, Lazy<ILogger<GooglePlayPurchaseService>> logger
        , Lazy<IGenericFactory<IAppStoreBillingProvider, PaymentGateway>> storeFactory, Lazy<ISubscriptionQuotaService> subscriptionQuotaService)
        : LocalizableServiceBase<GooglePlayPurchaseService>(unitOfWorkProvider, httpContextAccessor, localizer, logger), IGooglePlayPurchaseService
    {
        public async Task<ResultData<ConfirmGooglePlayPurchaseResponseDto>> ConfirmPurchaseAsync([NotNull] ConfirmGooglePlayPurchaseRequestDto requestDto)
        {
            try
            {
                var store = storeFactory.Value.GetProvider(PaymentGateway.GooglePlay);
                if (store is null)
                {
                    return Error(OperationResult.Failed, "GooglePlayUnavailable");
                }

                // Repeated call (the app retrying, or its acknowledgement failed last time): answer from what was granted.
                var confirmed = await FindByTokenAsync(requestDto.PurchaseToken);
                if (confirmed is not null)
                {
                    return confirmed.UserId == requestDto.UserId
                        ? await AnswerConfirmedAsync(store, requestDto, confirmed.Id, confirmed.ExpirationDate)
                        : Error(OperationResult.NotValid, "GooglePlayPurchaseOfAnotherAccount");
                }

                var read = await store.GetSubscriptionPurchaseAsync(requestDto.PurchaseToken);
                if (read.OperationResult is not OperationResult.Succeeded || read.Data is null)
                {
                    return new(read.OperationResult) { Errors = read.Errors };
                }

                var purchase = read.Data;
                if (!string.Equals(purchase.ProductId, requestDto.ProductId, StringComparison.Ordinal))
                {
                    return Error(OperationResult.NotValid, "GooglePlayProductMismatch");
                }

                if (purchase.State is StoreSubscriptionState.Pending)
                {
                    // Paid by a method that clears later (e.g. cash): granted once it does, when the app calls again.
                    return Error(OperationResult.NotValid, "GooglePlayPaymentPending");
                }

                if (!purchase.IsEntitled(DateTimeOffset.UtcNow) || purchase.LatestOrderId is null)
                {
                    return Error(OperationResult.NotValid, "GooglePlayPurchaseNotActive");
                }

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var price = await uow.GetRepository<SubscriptionPlanGatewayMapping>()
                    .GetManyQueryable(t => t.Gateway == PaymentGateway.GooglePlay && t.ExternalProductId == purchase.ProductId && t.ExternalPlanId == purchase.BasePlanId)
                    .Select(t => new
                    {
                        t.SubscriptionPlanPrice!.SubscriptionPlanId,
                        t.SubscriptionPlanPrice.Price,
                        t.SubscriptionPlanPrice.Currency,
                        t.SubscriptionPlanPrice.BillingInterval,
                    })
                    .FirstOrDefaultAsync();
                if (price is null)
                {
                    Logger.Value.LogError("No GooglePlay gateway mapping for product {ProductId} base plan {BasePlanId}", purchase.ProductId, purchase.BasePlanId);
                    return Error(OperationResult.NotValid, "RecurringGatewayMappingMissing");
                }

                // One active subscription per account, whichever store sold it. A purchase that replaces this account's own
                // Play subscription (a plan change made in Google Play) names it as its linked token and takes its place.
                var active = await uow.GetRepository<UserSubscription>()
                    .GetManyQueryable(t => t.UserId == requestDto.UserId && t.Status == UserSubscriptionStatus.Active)
                    .Select(t => new { t.Id, t.ExternalSubscriptionId })
                    .FirstOrDefaultAsync();
                var replaces = active is not null && purchase.LinkedPurchaseToken is not null && active.ExternalSubscriptionId == purchase.LinkedPurchaseToken;
                if (active is not null && !replaces)
                {
                    // Not acknowledged, so Google refunds it within 3 days: the account must not pay twice.
                    Logger.Value.LogWarning("Google Play purchase refused for user {UserId}: subscription {UserSubscriptionId} is already active", requestDto.UserId, active.Id);
                    return Error(OperationResult.Duplicate, "SubscriptionAlreadyActive");
                }

                long userSubscriptionId;
                try
                {
                    using var trn = uow.CreateTransactionScope();

                    if (replaces)
                    {
                        // Saved with the new row below, in the same transaction.
                        var replaced = await uow.GetRepository<UserSubscription>().GetAsync(active!.Id);
                        replaced!.Status = UserSubscriptionStatus.Cancelled;
                    }

                    var subscription = new UserSubscription
                    {
                        UserId = requestDto.UserId,
                        SubscriptionPlanId = price.SubscriptionPlanId,
                        Status = UserSubscriptionStatus.Pending,
                        CreationDate = DateTimeOffset.UtcNow,
                        PricePaid = price.Price,
                        Currency = price.Currency,
                        BillingInterval = price.BillingInterval,
                    };
                    uow.GetRepository<UserSubscription>().Add(subscription);
                    _ = await uow.SaveChangesAsync();

                    // Keyed by Google's order id: the (TransactionId, Gateway) unique index is what stops a second account
                    // from claiming the same order, and the renewal check records each later order the same way.
                    // A license tester's purchase moves no money: recorded at 0 so it never counts as revenue.
                    var amount = purchase.TestPurchase ? 0m : price.Price;
                    var usd = price.Currency == Currency.USD;
                    uow.GetRepository<Payment>().Add(new()
                    {
                        UserId = requestDto.UserId,
                        Amount = amount,
                        Currency = price.Currency,
                        Status = PaymentStatus.Paid,
                        Gateway = PaymentGateway.GooglePlay,
                        Kind = PaymentKind.NewSubscription,
                        CreationDate = DateTimeOffset.UtcNow,
                        VerifyDate = DateTimeOffset.UtcNow,
                        TransactionId = purchase.LatestOrderId,
                        UserSubscriptionId = subscription.Id,
                        BaseCurrencyAmount = usd ? amount : null,
                        ExchangeRate = usd ? 1m : null,
                        Comment = purchase.TestPurchase ? "Google Play test purchase" : null,
                    });
                    _ = await uow.SaveChangesAsync();

                    var activation = await subscriptionQuotaService.Value.ActivateSubscriptionAsync(new()
                    {
                        UserSubscriptionId = subscription.Id,
                        ExternalSubscriptionId = requestDto.PurchaseToken,
                        ExpirationDate = purchase.ExpiryTime,
                    });
                    if (activation.OperationResult is not OperationResult.Succeeded)
                    {
                        return new(activation.OperationResult) { Errors = activation.Errors };
                    }

                    trn.Complete();
                    userSubscriptionId = subscription.Id;
                }
                catch (DbUpdateException)
                {
                    // The order was recorded meanwhile: by this account (two calls at once) or by another one.
                    var winner = await FindByTokenAsync(requestDto.PurchaseToken);
                    return winner is not null && winner.UserId == requestDto.UserId
                        ? await AnswerConfirmedAsync(store, requestDto, winner.Id, winner.ExpirationDate)
                        : Error(OperationResult.NotValid, "GooglePlayPurchaseOfAnotherAccount");
                }

                var acknowledged = purchase.Acknowledged || await AcknowledgeAsync(store, requestDto);
                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        UserSubscriptionId = userSubscriptionId,
                        ExpirationDate = purchase.ExpiryTime,
                        Acknowledged = acknowledged,
                    },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return Error(OperationResult.Failed, "GeneralError");
            }
        }

        public async Task<ResultData<GooglePlaySyncOutcome>> SyncPurchaseAsync([NotNull] string purchaseToken)
        {
            try
            {
                var store = storeFactory.Value.GetProvider(PaymentGateway.GooglePlay);
                if (store is null)
                {
                    return SyncError(OperationResult.Failed, "GooglePlayUnavailable");
                }

                // The notification only says which purchase changed; what changed is read from Google.
                var read = await store.GetSubscriptionPurchaseAsync(purchaseToken);
                if (read.OperationResult is not OperationResult.Succeeded || read.Data is null)
                {
                    return new(read.OperationResult) { Errors = read.Errors };
                }

                var purchase = read.Data;
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var local = await uow.GetRepository<UserSubscription>()
                    .GetManyQueryable(t => t.ExternalSubscriptionId == purchaseToken && t.Payments.Any(p => p.Gateway == PaymentGateway.GooglePlay))
                    .Select(t => new { t.Id, t.UserId, t.Status, t.ExpirationDate, t.CancelAtPeriodEnd, t.LastPaymentFailedDate })
                    .FirstOrDefaultAsync();
                if (local is null)
                {
                    return await GrantReplacementAsync(purchase, purchaseToken);
                }

                var now = DateTimeOffset.UtcNow;
                var paid = purchase.State is StoreSubscriptionState.Active or StoreSubscriptionState.Canceled;
                if (local.Status == UserSubscriptionStatus.Expired && paid && purchase.IsEntitled(now))
                {
                    // Ended while on hold, then paid after all (the user fixed the payment method in Google Play).
                    var reactivated = await ReactivateAsync(local.Id, local.UserId);
                    if (!reactivated)
                    {
                        return Unchanged();
                    }
                }
                else if (local.Status != UserSubscriptionStatus.Active)
                {
                    // Pending, cancelled (replaced, or ended by an admin) or expired and still not paid: nothing to follow.
                    return Unchanged();
                }

                if (!purchase.IsEntitled(now))
                {
                    if (purchase.State is StoreSubscriptionState.Pending or StoreSubscriptionState.Unknown)
                    {
                        // Never end a subscription on a state that can't be read.
                        return Unchanged();
                    }

                    // Expired, revoked (refunded), on hold or paused: Google gives no access now, so neither do we.
                    var ended = await uow.GetRepository<UserSubscription>().GetAsync(local.Id);
                    ended!.Status = UserSubscriptionStatus.Expired;
                    _ = await uow.SaveChangesAsync();
                    return new(OperationResult.Succeeded) { Data = GooglePlaySyncOutcome.Ended };
                }

                var outcome = GooglePlaySyncOutcome.Unchanged;
                if (paid && purchase.ExpiryTime is { } expiry && expiry > (local.ExpirationDate ?? DateTimeOffset.MinValue))
                {
                    // Same path as the expiry job's check: a renewal order is recorded once (keyed by its order id) and moves
                    // the expiry; the first order was already recorded when the purchase was confirmed.
                    var synced = await subscriptionQuotaService.Value.SyncExpirationFromGatewayAsync(local.Id, expiry, purchase.LatestOrderId,
                        invoiceIsRenewal: purchase.LatestOrderId?.Contains("..", StringComparison.Ordinal) == true,
                        invoiceIsPaid: true,
                        invoiceAmountPaid: purchase.TestPurchase ? 0m : null);
                    if (synced.Data)
                    {
                        outcome = GooglePlaySyncOutcome.Renewed;
                    }
                }

                if (purchase.State is StoreSubscriptionState.Canceled && !local.CancelAtPeriodEnd)
                {
                    _ = await subscriptionQuotaService.Value.RequestCancellationAsync(local.Id);
                    outcome = outcome is GooglePlaySyncOutcome.Unchanged ? GooglePlaySyncOutcome.CancelAtPeriodEnd : outcome;
                }
                else if (purchase.State is StoreSubscriptionState.Active && local.CancelAtPeriodEnd)
                {
                    _ = await subscriptionQuotaService.Value.ResumeSubscriptionAsync(local.Id);
                    outcome = outcome is GooglePlaySyncOutcome.Unchanged ? GooglePlaySyncOutcome.Resumed : outcome;
                }
                else if (purchase.State is StoreSubscriptionState.InGracePeriod && local.LastPaymentFailedDate is null)
                {
                    // Access stays while Google retries the charge; the flag lets the app ask the user to fix the payment.
                    var failing = await uow.GetRepository<UserSubscription>().GetAsync(local.Id);
                    failing!.LastPaymentFailedDate = now;
                    _ = await uow.SaveChangesAsync();
                    outcome = GooglePlaySyncOutcome.GracePeriod;
                }

                return new(OperationResult.Succeeded) { Data = outcome };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return SyncError(OperationResult.Failed, "GeneralError");
            }
        }

        public async Task<ResultData<GooglePlaySyncOutcome>> RecordRefundAsync([NotNull] string purchaseToken, string? orderId)
        {
            try
            {
                if (orderId is not null)
                {
                    var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                    var payment = await uow.GetRepository<Payment>().GetAsync(t => t.TransactionId == orderId && t.Gateway == PaymentGateway.GooglePlay);
                    if (payment is not null)
                    {
                        payment.Comment = string.IsNullOrEmpty(payment.Comment) ? RefundNote : $"{payment.Comment}; {RefundNote}";
                        _ = await uow.SaveChangesAsync();
                    }

                    Logger.Value.LogWarning("Google Play order refunded or charged back (payment {PaymentId})", payment?.Id);
                }

                return await SyncPurchaseAsync(purchaseToken);
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return SyncError(OperationResult.Failed, "GeneralError");
            }
        }

        private const string RefundNote = "Refunded or charged back in Google Play";

        /// <summary>
        /// A token this backend hasn't granted. Granted here only when it replaces one of this backend's Play subscriptions
        /// (a plan change or resubscribe in Google Play, which names the old token): the owner of that token is known, so the
        /// purchase goes through the same confirmation as the app's, one-active-subscription rule included. Any other new
        /// purchase is left to the app, which knows the account; if it never reports it, Google refunds it in 3 days.
        /// </summary>
        private async Task<ResultData<GooglePlaySyncOutcome>> GrantReplacementAsync(StoreSubscriptionPurchaseDto purchase, string purchaseToken)
        {
            if (purchase.LinkedPurchaseToken is null)
            {
                return Unchanged();
            }

            var owner = await FindByTokenAsync(purchase.LinkedPurchaseToken);
            if (owner is null)
            {
                return Unchanged();
            }

            var granted = await ConfirmPurchaseAsync(new()
            {
                UserId = owner.UserId,
                ProductId = purchase.ProductId,
                PurchaseToken = purchaseToken,
            });
            if (granted.OperationResult is not OperationResult.Succeeded)
            {
                Logger.Value.LogWarning("Google Play replacement purchase for user {UserId} not granted: {Error}", owner.UserId, granted.Errors?.FirstOrDefault().Message);
                return Unchanged();
            }

            return new(OperationResult.Succeeded) { Data = granted.Data!.AlreadyConfirmed ? GooglePlaySyncOutcome.Unchanged : GooglePlaySyncOutcome.Granted };
        }

        /// <summary>Back to Active, unless the account has another active subscription meanwhile (then it is logged for an admin).</summary>
        private async Task<bool> ReactivateAsync(long userSubscriptionId, long userId)
        {
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            var other = await uow.GetRepository<UserSubscription>()
                .GetManyQueryable(t => t.UserId == userId && t.Status == UserSubscriptionStatus.Active && t.Id != userSubscriptionId)
                .Select(t => (long?)t.Id)
                .FirstOrDefaultAsync();
            if (other is not null)
            {
                Logger.Value.LogError("Google Play subscription {UserSubscriptionId} was paid again but user {UserId} has subscription {OtherId} active: refund it in the Play Console", userSubscriptionId, userId, other);
                return false;
            }

            var subscription = await uow.GetRepository<UserSubscription>().GetAsync(userSubscriptionId);
            subscription!.Status = UserSubscriptionStatus.Active;
            _ = await uow.SaveChangesAsync();
            return true;
        }

        private static ResultData<GooglePlaySyncOutcome> Unchanged() => new(OperationResult.Succeeded) { Data = GooglePlaySyncOutcome.Unchanged };

        private ResultData<GooglePlaySyncOutcome> SyncError(OperationResult result, string key) =>
            new(result) { Errors = [new() { Message = Localizer.Value[key] }] };

        private async Task<ConfirmedPurchase?> FindByTokenAsync(string purchaseToken) =>
            await UnitOfWorkProvider.Value.CreateUnitOfWork().GetRepository<UserSubscription>()
                .GetManyQueryable(t => t.ExternalSubscriptionId == purchaseToken && t.Payments.Any(p => p.Gateway == PaymentGateway.GooglePlay))
                .Select(t => new ConfirmedPurchase(t.Id, t.UserId, t.ExpirationDate))
                .FirstOrDefaultAsync();

        private async Task<ResultData<ConfirmGooglePlayPurchaseResponseDto>> AnswerConfirmedAsync(IAppStoreBillingProvider store, ConfirmGooglePlayPurchaseRequestDto requestDto
            , long userSubscriptionId, DateTimeOffset? expirationDate)
        {
            var read = await store.GetSubscriptionPurchaseAsync(requestDto.PurchaseToken);
            var acknowledged = read.Data is { Acknowledged: true } || (read.Data is not null && await AcknowledgeAsync(store, requestDto));
            return new(OperationResult.Succeeded)
            {
                Data = new()
                {
                    UserSubscriptionId = userSubscriptionId,
                    ExpirationDate = expirationDate,
                    AlreadyConfirmed = true,
                    Acknowledged = acknowledged,
                },
            };
        }

        private async Task<bool> AcknowledgeAsync(IAppStoreBillingProvider store, ConfirmGooglePlayPurchaseRequestDto requestDto)
        {
            var result = await store.AcknowledgeSubscriptionAsync(requestDto.ProductId, requestDto.PurchaseToken);
            if (result.OperationResult is not OperationResult.Succeeded)
            {
                // Granted but not acknowledged: the app calls again; Google refunds it if no call gets through in 3 days.
                Logger.Value.LogWarning("Google Play purchase for user {UserId} was granted but not acknowledged yet", requestDto.UserId);
                return false;
            }

            return true;
        }

        private ResultData<ConfirmGooglePlayPurchaseResponseDto> Error(OperationResult result, string key) =>
            new(result) { Errors = [new() { Message = Localizer.Value[key] }] };

        private sealed record ConfirmedPurchase(long Id, long UserId, DateTimeOffset? ExpirationDate);
    }
}
