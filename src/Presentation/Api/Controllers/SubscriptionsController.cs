namespace GamaEdtech.Presentation.Api.Controllers
{
    using System.Diagnostics.CodeAnalysis;

    using Asp.Versioning;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Specification;
    using GamaEdtech.Common.Identity;
    using GamaEdtech.Data.Dto.Subscription;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Specification;
    using GamaEdtech.Domain.Specification.Subscription;
    using GamaEdtech.Presentation.ViewModel.Subscription;

    using Hangfire;

    using Microsoft.AspNetCore.Mvc;

    [Route("api/v{version:apiVersion}/[controller]")]
    [ApiVersion("1.0")]
    [Permission(policy: null)]
    public class SubscriptionsController(Lazy<ILogger<SubscriptionsController>> logger, Lazy<ISubscriptionService> subscriptionService
        , Lazy<ISubscriptionQuotaService> subscriptionQuotaService, Lazy<ICampaignService> campaignService, Lazy<IGooglePlayPurchaseService> googlePlayPurchaseService)
        : ApiControllerBase<SubscriptionsController>(logger)
    {
        [HttpGet("plans"), Produces<ApiResponse<SubscriptionPlansResponseViewModel>>()]
        public async Task<IActionResult<SubscriptionPlansResponseViewModel>> GetSubscriptionsList()
        {
            try
            {
                var result = await subscriptionService.Value.GetSubscriptionPlansAsync(new()
                {
                    Specification = new ActiveSpecification(),
                });

                // Regional pricing is currently disabled; the global default rows (null CountryCode) are the resolved prices,
                // one per billing interval the plan is offered at.
                var defaultPricesByPlan = (result.Data.List ?? []).ToDictionary(t => t.Id, t => t.Prices?.Where(p => p.CountryCode is null).ToList());

                // The same lookup the purchase makes, so a campaign price shown here is the price charged.
                var campaign = await campaignService.Value.GetCheckoutCampaignAsync(User.UserId());

                var plans = result.Data.List is null
                    ? []
                    : result.Data.List.Select(t => new ActiveSubscriptionPlanResponseViewModel
                    {
                        Id = t.Id,
                        Title = t.Title,
                        Highlight = t.Highlight,
                        Prices = defaultPricesByPlan[t.Id]?.Select(p => new ActiveSubscriptionPlanPriceViewModel
                        {
                            BillingInterval = p.BillingInterval,
                            Currency = p.Currency,
                            CurrencySymbol = p.Currency.Symbol,
                            Price = p.Price,
                            CampaignPrice = campaign is null ? null : CheckoutRecoveryPricing.DiscountedPrice(p.Price, campaign.DiscountPercent),
                        }),
                        FeatureGroups = t.FeatureGroups?.Select(g => new PlanFeatureGroupViewModel
                        {
                            Features = g.Features.Select(f => new PlanFeatureViewModel
                            {
                                FeatureId = f.FeatureId,
                                FeatureCode = f.FeatureCode,
                                FeatureName = f.FeatureName,
                            }),
                            Limits = g.Limits.Select(l => new PlanFeatureLimitViewModel { BillingInterval = l.BillingInterval, Limit = l.Limit }),
                            Description = g.Description,
                        }),
                    });

                // Ready-made tab/period manifest: distinct intervals present anywhere above, in interval order,
                // so the caller doesn't have to scan every plan's prices to know which periods exist.
                var availableBillingIntervals = defaultPricesByPlan.Values
                    .SelectMany(prices => prices ?? [])
                    .Select(p => p.BillingInterval)
                    .Distinct()
                    .OrderBy(bi => bi.Value)
                    .Select(bi => bi.Name)
                    .ToList();

                return Ok<SubscriptionPlansResponseViewModel>(new(result.Errors)
                {
                    Data = new() { Plans = plans, AvailableBillingIntervals = availableBillingIntervals },
                });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);

                return Ok<SubscriptionPlansResponseViewModel>(new() { Errors = [new() { Message = exc.Message }] });
            }
        }

        [HttpPost("plans/{id:long}/purchase"), Produces<ApiResponse<PurchaseSubscriptionResponseViewModel>>()]
        public async Task<IActionResult<PurchaseSubscriptionResponseViewModel>> PurchaseSubscription([FromRoute] long id, [NotNull][FromBody] PurchaseSubscriptionRequestViewModel request)
        {
            try
            {
                var result = await subscriptionService.Value.PurchaseSubscriptionAsync(new()
                {
                    UserId = User.UserId(),
                    SubscriptionPlanId = id,
                    BillingInterval = request.BillingInterval!,
                    Gateway = request.Gateway!,
                    Confirm = request.Confirm,
                });
                if (result.Data?.EmailNotification is not null)
                {
                    _ = BackgroundJob.Enqueue<ISubscriptionService>(t => t.SendSubscriptionSwitchedEmailAsync(result.Data.EmailNotification));
                }

                return Ok<PurchaseSubscriptionResponseViewModel>(new(result.Errors)
                {
                    Data = result.Data is null ? null : new()
                    {
                        UserSubscriptionId = result.Data.UserSubscriptionId,
                        PaymentId = result.Data.PaymentId,
                        Url = result.Data.Url,
                        Switched = result.Data.Switched,
                        RequiresConfirmation = result.Data.RequiresConfirmation,
                        PreviewAmount = result.Data.PreviewAmount,
                        PreviewCurrency = result.Data.PreviewCurrency,
                        PaymentProcessing = result.Data.PaymentProcessing,
                        PaymentActionUrl = result.Data.PaymentActionUrl,
                    },
                });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);

                return Ok<PurchaseSubscriptionResponseViewModel>(new() { Errors = [new() { Message = exc.Message }] });
            }
        }

        /// <summary>
        /// Grants the plan a Google Play purchase in the Android app paid for. The token is checked with Google; the
        /// purchase is acknowledged to Google only after the plan was granted. Safe to repeat with the same token: call
        /// again while <c>acknowledged</c> is false. Refused while the account already has an active subscription (from any
        /// store), and for a token another account used.
        /// </summary>
        [HttpPost("google-play"), Produces<ApiResponse<ConfirmGooglePlayPurchaseResponseViewModel>>()]
        public async Task<IActionResult<ConfirmGooglePlayPurchaseResponseViewModel>> ConfirmGooglePlayPurchase([NotNull][FromBody] ConfirmGooglePlayPurchaseRequestViewModel request)
        {
            try
            {
                var result = await googlePlayPurchaseService.Value.ConfirmPurchaseAsync(new()
                {
                    UserId = User.UserId(),
                    ProductId = request.ProductId!,
                    PurchaseToken = request.PurchaseToken!,
                });

                return Ok<ConfirmGooglePlayPurchaseResponseViewModel>(new(result.Errors)
                {
                    Data = result.Data is null ? null : new()
                    {
                        UserSubscriptionId = result.Data.UserSubscriptionId,
                        ExpirationDate = result.Data.ExpirationDate,
                        AlreadyConfirmed = result.Data.AlreadyConfirmed,
                        Acknowledged = result.Data.Acknowledged,
                    },
                });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);

                return Ok<ConfirmGooglePlayPurchaseResponseViewModel>(new() { Errors = [new() { Message = exc.Message }] });
            }
        }

        /// <summary>
        /// The checkout recovery offer behind an emailed link, for the offer page. POST so the token stays out of URLs
        /// and access logs. Fails (succeeded=false) for someone else's offer, an expired one, or once the caller has subscribed.
        /// </summary>
        [HttpPost("checkout-offers/details"), Produces<ApiResponse<CheckoutRecoveryOfferResponseViewModel>>()]
        public async Task<IActionResult<CheckoutRecoveryOfferResponseViewModel>> GetCheckoutRecoveryOffer([NotNull][FromBody] CheckoutRecoveryOfferRequestViewModel request)
        {
            try
            {
                var result = await subscriptionService.Value.GetCheckoutRecoveryOfferAsync(User.UserId(), request.Token!);

                return Ok<CheckoutRecoveryOfferResponseViewModel>(new(result.Errors)
                {
                    Data = result.Data is null ? null : new()
                    {
                        SubscriptionPlanId = result.Data.SubscriptionPlanId,
                        PlanTitle = result.Data.PlanTitle,
                        BillingInterval = result.Data.BillingInterval,
                        DiscountPercent = result.Data.DiscountPercent,
                        Price = result.Data.Price,
                        DiscountedPrice = result.Data.DiscountedPrice,
                        Currency = result.Data.Currency,
                        ExpirationDate = result.Data.ExpirationDate,
                    },
                });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);

                return Ok<CheckoutRecoveryOfferResponseViewModel>(new() { Errors = [new() { Message = exc.Message }] });
            }
        }

        /// <summary>Opens a discounted Stripe checkout for the offer; redirect the caller to the returned url.</summary>
        [HttpPost("checkout-offers/redeem"), Produces<ApiResponse<PurchaseSubscriptionResponseViewModel>>()]
        public async Task<IActionResult<PurchaseSubscriptionResponseViewModel>> RedeemCheckoutRecoveryOffer([NotNull][FromBody] CheckoutRecoveryOfferRequestViewModel request)
        {
            try
            {
                var result = await subscriptionService.Value.RedeemCheckoutRecoveryOfferAsync(User.UserId(), request.Token!);

                return Ok<PurchaseSubscriptionResponseViewModel>(new(result.Errors)
                {
                    Data = result.Data is null ? null : new()
                    {
                        UserSubscriptionId = result.Data.UserSubscriptionId,
                        PaymentId = result.Data.PaymentId,
                        Url = result.Data.Url,
                    },
                });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);

                return Ok<PurchaseSubscriptionResponseViewModel>(new() { Errors = [new() { Message = exc.Message }] });
            }
        }

        [HttpGet("me"), Produces<ApiResponse<UserSubscriptionResponseViewModel>>()]
        public async Task<IActionResult<UserSubscriptionResponseViewModel>> GetCurrentSubscription()
        {
            try
            {
                var result = await subscriptionQuotaService.Value.GetCurrentSubscriptionAsync(User.UserId());

                return Ok<UserSubscriptionResponseViewModel>(new(result.Errors)
                {
                    Data = result.Data is null ? null : new()
                    {
                        Id = result.Data.Id,
                        SubscriptionPlanId = result.Data.SubscriptionPlanId,
                        PlanTitle = result.Data.PlanTitle,
                        Status = result.Data.Status,
                        StartDate = result.Data.StartDate,
                        ExpirationDate = result.Data.ExpirationDate,
                        PricePaid = result.Data.PricePaid,
                        Currency = result.Data.Currency,
                        BillingInterval = result.Data.BillingInterval,
                        AutoRenews = result.Data.AutoRenews,
                        CancelAtPeriodEnd = result.Data.CancelAtPeriodEnd,
                        PendingSwitchPlanId = result.Data.PendingSwitchPlanId,
                        PendingSwitchPlanTitle = result.Data.PendingSwitchPlanTitle,
                        PendingSwitchBillingInterval = result.Data.PendingSwitchBillingInterval,
                        LastPaymentFailedDate = result.Data.LastPaymentFailedDate,
                        FeatureGroups = result.Data.FeatureGroups?.Select(t => new UserSubscriptionQuotaViewModel
                        {
                            Features = t.Features.Select(f => new UserSubscriptionQuotaFeatureViewModel
                            {
                                FeatureCode = f.FeatureCode,
                                FeatureName = f.FeatureName,
                                Description = f.Description,
                            }),
                            Limit = t.Limit,
                            Used = t.Used,
                            Remaining = t.Remaining,
                            Description = t.Description,
                            PlanLimits = t.PlanLimits.Select(l => new PlanFeatureLimitViewModel { BillingInterval = l.BillingInterval, Limit = l.Limit }),
                        }),
                    },
                });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);

                return Ok<UserSubscriptionResponseViewModel>(new() { Errors = [new() { Message = exc.Message }] });
            }
        }

        /// <summary>
        /// The caller's own past subscriptions (Status Expired or Cancelled), paged, newest first. GET
        /// subscriptions/me only ever returns the current one - this is the history behind it.
        /// </summary>
        [HttpGet("me/history"), Produces<ApiResponse<ListDataSource<UserSubscriptionHistoryResponseViewModel>>>()]
        public async Task<IActionResult<ListDataSource<UserSubscriptionHistoryResponseViewModel>>> GetSubscriptionHistory([NotNull, FromQuery] UserSubscriptionHistoryRequestViewModel request)
        {
            try
            {
                var result = await subscriptionService.Value.GetUserSubscriptionHistoryAsync(User.UserId(), request.PagingDto);

                return Ok<ListDataSource<UserSubscriptionHistoryResponseViewModel>>(new(result.Errors)
                {
                    Data = result.Data.List is null ? new() : new()
                    {
                        List = result.Data.List.Select(t => new UserSubscriptionHistoryResponseViewModel
                        {
                            Id = t.Id,
                            SubscriptionPlanId = t.SubscriptionPlanId,
                            PlanTitle = t.PlanTitle,
                            Status = t.Status,
                            CreationDate = t.CreationDate,
                            StartDate = t.StartDate,
                            ExpirationDate = t.ExpirationDate,
                            PricePaid = t.PricePaid,
                            Currency = t.Currency,
                            BillingInterval = t.BillingInterval,
                            AutoRenews = t.AutoRenews,
                            LastPaymentFailedDate = t.LastPaymentFailedDate,
                        }),
                        TotalRecordsCount = result.Data.TotalRecordsCount,
                    },
                });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);

                return Ok<ListDataSource<UserSubscriptionHistoryResponseViewModel>>(new() { Errors = [new() { Message = exc.Message }] });
            }
        }

        /// <summary>
        /// The caller's own quota usage log (what used their subscription allowance, and when), paged, newest first.
        /// The same log as admin/subscriptions/usage, always scoped to the caller. A negative Amount is a refund.
        /// </summary>
        [HttpGet("me/usage"), Produces<ApiResponse<ListDataSource<UserSubscriptionUsageEventResponseViewModel>>>()]
        public async Task<IActionResult<ListDataSource<UserSubscriptionUsageEventResponseViewModel>>> GetUsageHistory([NotNull, FromQuery] UserSubscriptionUsageRequestViewModel request)
        {
            try
            {
                ISpecification<SubscriptionQuotaConsumptionLog> specification = new UserIdEqualsSpecification<SubscriptionQuotaConsumptionLog, long>(User.UserId());

                if (!string.IsNullOrWhiteSpace(request.FeatureCode))
                {
                    specification = specification.And(new ConsumptionLogFeatureCodeEqualsSpecification(request.FeatureCode));
                }

                if (request.FromDate.HasValue || request.ToDate.HasValue)
                {
                    specification = specification.And(new ConsumptionLogDateRangeSpecification(request.FromDate, request.ToDate));
                }

                // Only the client's paging is passed on. The order is fixed to newest first, and a client search filter
                // has no use here.
                var result = await subscriptionService.Value.GetUsageHistoryAsync(new ListRequestDto<SubscriptionQuotaConsumptionLog>
                {
                    PagingDto = new()
                    {
                        PageFilter = request.PagingDto?.PageFilter ?? new(),
                        SortFilter = [new() { Column = nameof(SubscriptionQuotaConsumptionLog.CreationDate), SortType = Constants.SortType.Desc }],
                    },
                    Specification = specification,
                });

                return Ok<ListDataSource<UserSubscriptionUsageEventResponseViewModel>>(new(result.Errors)
                {
                    Data = result.Data.List is null ? new() : new()
                    {
                        List = result.Data.List.Select(t => new UserSubscriptionUsageEventResponseViewModel
                        {
                            Id = t.Id,
                            UserSubscriptionId = t.UserSubscriptionId,
                            PlanTitle = t.PlanTitle,
                            FeatureCode = t.FeatureCode,
                            FeatureName = t.FeatureName,
                            Amount = t.Amount,
                            IdentifierId = t.IdentifierId,
                            CreationDate = t.CreationDate,
                        }),
                        TotalRecordsCount = result.Data.TotalRecordsCount,
                    },
                });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);

                return Ok<ListDataSource<UserSubscriptionUsageEventResponseViewModel>>(new() { Errors = [new() { Message = exc.Message }] });
            }
        }

        /// <summary>The caller's own per-feature usage totals for a date range, refunds netted out.</summary>
        [HttpGet("me/usage/summary"), Produces<ApiResponse<IEnumerable<UserSubscriptionUsageSummaryResponseViewModel>>>()]
        public async Task<IActionResult<IEnumerable<UserSubscriptionUsageSummaryResponseViewModel>>> GetUsageSummary([NotNull, FromQuery] UserSubscriptionUsageSummaryRequestViewModel request)
        {
            try
            {
                var result = await subscriptionService.Value.GetUsageAggregateAsync(new()
                {
                    UserId = User.UserId(),
                    FromDate = request.FromDate!.Value,
                    ToDate = request.ToDate!.Value,
                });

                return Ok<IEnumerable<UserSubscriptionUsageSummaryResponseViewModel>>(new(result.Errors)
                {
                    Data = result.Data?.Select(t => new UserSubscriptionUsageSummaryResponseViewModel
                    {
                        FeatureCode = t.FeatureCode,
                        FeatureName = t.FeatureName,
                        TotalAmount = t.TotalAmount,
                        UseCount = t.NetUseCount,
                    }),
                });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);

                return Ok<IEnumerable<UserSubscriptionUsageSummaryResponseViewModel>>(new() { Errors = [new() { Message = exc.Message }] });
            }
        }

        /// <summary>
        /// Cancel-at-period-end for the caller's own current active subscription - quota stays usable until
        /// ExpirationDate. NotValid/SubscriptionNotRecurring for a one-time/GamaTrain subscription, which was
        /// never going to renew.
        /// </summary>
        [HttpPost("me/cancel"), Produces<ApiResponse<bool>>()]
        public async Task<IActionResult<bool>> CancelSubscription()
        {
            try
            {
                var result = await subscriptionService.Value.CancelSubscriptionAsync(User.UserId());
                if (result.Data?.EmailNotification is not null)
                {
                    _ = BackgroundJob.Enqueue<ISubscriptionService>(t => t.SendSubscriptionCancelledEmailAsync(result.Data.EmailNotification));
                }

                return Ok<bool>(new(result.Errors) { Data = result.Data?.Success ?? false });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);

                return Ok<bool>(new() { Errors = [new() { Message = exc.Message }] });
            }
        }

        /// <summary>Reverses a pending cancel-at-period-end request for the caller's own current active subscription - back to renewing normally. Idempotent no-op if nothing was pending.</summary>
        [HttpPost("me/resume"), Produces<ApiResponse<bool>>()]
        public async Task<IActionResult<bool>> ResumeSubscription()
        {
            try
            {
                var result = await subscriptionService.Value.ResumeSubscriptionAsync(User.UserId());
                if (result.Data?.EmailNotification is not null)
                {
                    _ = BackgroundJob.Enqueue<ISubscriptionService>(t => t.SendSubscriptionResumedEmailAsync(result.Data.EmailNotification));
                }

                return Ok<bool>(new(result.Errors) { Data = result.Data?.Success ?? false });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);

                return Ok<bool>(new() { Errors = [new() { Message = exc.Message }] });
            }
        }

        /// <summary>
        /// Switches the caller's own current active subscription to a different plan (Stripe-recurring only,
        /// same NotValid/SubscriptionNotRecurring as me/cancel for a one-time/GamaTrain subscription). An upgrade
        /// applies immediately with a prorated invoice; a downgrade is deferred to the current period's end.
        /// </summary>
        [HttpPost("me/switch"), Produces<ApiResponse<SwitchSubscriptionPlanResponseViewModel>>()]
        public async Task<IActionResult<SwitchSubscriptionPlanResponseViewModel>> SwitchSubscriptionPlan([NotNull] SwitchSubscriptionPlanRequestViewModel request)
        {
            try
            {
                var result = await subscriptionService.Value.SwitchSubscriptionPlanAsync(new()
                {
                    UserId = User.UserId(),
                    SubscriptionPlanId = request.SubscriptionPlanId!.Value,
                    BillingInterval = request.BillingInterval,
                    Confirm = request.Confirm,
                });
                if (result.Data?.EmailNotification is not null)
                {
                    _ = BackgroundJob.Enqueue<ISubscriptionService>(t => t.SendSubscriptionSwitchedEmailAsync(result.Data.EmailNotification));
                }

                return Ok<SwitchSubscriptionPlanResponseViewModel>(new(result.Errors)
                {
                    Data = new()
                    {
                        Success = result.Data?.Success ?? false,
                        Immediate = result.Data?.Immediate ?? false,
                        EffectiveDate = result.Data?.EffectiveDate,
                        RequiresConfirmation = result.Data?.RequiresConfirmation ?? false,
                        PreviewAmount = result.Data?.PreviewAmount,
                        PreviewCurrency = result.Data?.PreviewCurrency,
                        PaymentProcessing = result.Data?.PaymentProcessing ?? false,
                        PaymentActionUrl = result.Data?.PaymentActionUrl,
                    },
                });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);

                return Ok<SwitchSubscriptionPlanResponseViewModel>(new() { Errors = [new() { Message = exc.Message }] });
            }
        }
    }
}
