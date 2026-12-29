namespace GamaEdtech.Application.Interface
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Specification;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.Checkout;
    using GamaEdtech.Data.Dto.Subscription;
    using GamaEdtech.Domain.Entity;

    [Injectable]
    public interface ISubscriptionService
    {
        Task<ResultData<ListDataSource<SubscriptionPlanDto>>> GetSubscriptionPlansAsync(ListRequestDto<SubscriptionPlan>? requestDto = null);
        Task<ResultData<SubscriptionPlanDto>> GetSubscriptionPlanAsync([NotNull] ISpecification<SubscriptionPlan> specification);
        Task<ResultData<long>> ManageSubscriptionPlanAsync([NotNull] ManageSubscriptionPlanRequestDto requestDto);
        Task<ResultData<bool>> RemoveSubscriptionPlanAsync([NotNull] ISpecification<SubscriptionPlan> specification);

        Task<ResultData<ListDataSource<FeatureDto>>> GetFeaturesAsync(ListRequestDto<Feature>? requestDto = null);
        Task<ResultData<int>> ManageFeatureAsync([NotNull] ManageFeatureRequestDto requestDto);
        Task<ResultData<bool>> RemoveFeatureAsync([NotNull] ISpecification<Feature> specification);
        IReadOnlyList<string> GetFeatureCodes();

        Task<ResultData<IEnumerable<PlanFeatureGroupDto>>> GetPlanFeaturesAsync(long subscriptionPlanId);
        Task<ResultData<bool>> SetPlanFeaturesAsync([NotNull] SetPlanFeaturesRequestDto requestDto);

        Task<ResultData<ListDataSource<SubscriptionPlanPriceDto>>> GetPlanPricesAsync(ListRequestDto<SubscriptionPlanPrice>? requestDto = null);
        Task<ResultData<long>> ManagePlanPriceAsync([NotNull] ManageSubscriptionPlanPriceRequestDto requestDto);
        Task<ResultData<bool>> RemovePlanPriceAsync([NotNull] ISpecification<SubscriptionPlanPrice> specification);

        Task<ResultData<ListDataSource<GatewayMappingDto>>> GetGatewayMappingsAsync(ListRequestDto<SubscriptionPlanGatewayMapping>? requestDto = null);
        Task<ResultData<long>> ManageGatewayMappingAsync([NotNull] ManageGatewayMappingRequestDto requestDto);
        Task<ResultData<bool>> RemoveGatewayMappingAsync([NotNull] ISpecification<SubscriptionPlanGatewayMapping> specification);

        Task<ResultData<SubscriptionPlanPriceDto>> ResolvePriceAsync([NotNull] ResolvePriceRequestDto requestDto);
        Task<ResultData<PurchaseSubscriptionResponseDto>> PurchaseSubscriptionAsync([NotNull] PurchaseSubscriptionRequestDto requestDto);

        /// <summary>
        /// Records a checkout recovery offer for an expired first-subscription checkout (the CheckoutAbandoned nudge) at
        /// the admin-set discount and lifetime, and returns the token its email link carries.
        /// </summary>
        Task<ResultData<CreateCheckoutRecoveryOfferResponseDto>> CreateCheckoutRecoveryOfferAsync([NotNull] CreateCheckoutRecoveryOfferRequestDto requestDto);

        /// <summary>
        /// The offer behind <paramref name="token"/> for the offer page. NotFound for a bad token or another user's offer,
        /// NotValid once it expired or the user has subscribed since (it is for a first payment only).
        /// </summary>
        Task<ResultData<CheckoutRecoveryOfferDto>> GetCheckoutRecoveryOfferAsync(long userId, [NotNull] string token);

        /// <summary>
        /// Opens a new Stripe checkout for the offer's plan and interval with its discount on the first payment only. Same
        /// checks as <see cref="GetCheckoutRecoveryOfferAsync"/>; each call opens a fresh checkout.
        /// </summary>
        Task<ResultData<PurchaseSubscriptionResponseDto>> RedeemCheckoutRecoveryOfferAsync(long userId, [NotNull] string token, CheckoutSourceDto? source = null);

        /// <summary>
        /// User-initiated cancel-at-period-end for the caller's own current active subscription. NotValid/
        /// SubscriptionNotRecurring for a one-time/GamaTrain subscription (ExternalSubscriptionId is null) -
        /// it was never going to renew, so there's nothing to cancel. Idempotent if already requested.
        /// Data.EmailNotification is set only when the caller should enqueue the notification email.
        /// </summary>
        Task<ResultData<SubscriptionActionResultDto>> CancelSubscriptionAsync(long userId);

        /// <summary>
        /// Reverses a pending cancel-at-period-end request for the caller's own current active subscription.
        /// NotValid/SubscriptionNotRecurring for a one-time/GamaTrain subscription; idempotent no-op if nothing
        /// was pending. Data.EmailNotification is set only when the caller should enqueue the notification email.
        /// </summary>
        Task<ResultData<SubscriptionActionResultDto>> ResumeSubscriptionAsync(long userId);

        /// <summary>Fire-and-forget Hangfire job target, enqueued by CancelSubscriptionAsync - not meant to be called directly.</summary>
        Task SendSubscriptionCancelledEmailAsync([NotNull] SubscriptionEmailRequestDto requestDto);

        /// <summary>Fire-and-forget Hangfire job target, enqueued by ResumeSubscriptionAsync - not meant to be called directly.</summary>
        Task SendSubscriptionResumedEmailAsync([NotNull] SubscriptionEmailRequestDto requestDto);

        /// <summary>
        /// User-initiated plan switch for the caller's own current active subscription. Stripe-recurring only -
        /// NotValid/SubscriptionNotRecurring for a one-time/GamaTrain subscription. An upgrade (target plan's
        /// price beats the current PricePaid) applies immediately with a prorated invoice; a downgrade is
        /// deferred to the current period's end (no proration/credit). Data.Immediate/EffectiveDate reflect which
        /// happened. Data.EmailNotification is set only when the caller should enqueue the notification email.
        /// </summary>
        Task<ResultData<SubscriptionSwitchResultDto>> SwitchSubscriptionPlanAsync([NotNull] SwitchSubscriptionPlanRequestDto requestDto);

        /// <summary>Fire-and-forget Hangfire job target, enqueued by SwitchSubscriptionPlanAsync - not meant to be called directly.</summary>
        Task SendSubscriptionSwitchedEmailAsync([NotNull] SubscriptionEmailRequestDto requestDto);

        /// <summary>Admin visibility: list any user's subscription(s), filterable/pageable via the specification (e.g. by UserId, Status).</summary>
        Task<ResultData<ListDataSource<AdminUserSubscriptionDto>>> GetUserSubscriptionsAsync(ListRequestDto<UserSubscription>? requestDto = null);

        /// <summary>
        /// Self-service: the caller's own past subscriptions (Status Expired or Cancelled), paged. GET
        /// subscriptions/me only ever returns the current one - this is the history behind it.
        /// </summary>
        Task<ResultData<ListDataSource<UserSubscriptionHistoryDto>>> GetUserSubscriptionHistoryAsync(long userId, PagingDto? pagingDto = null);

        /// <summary>Admin visibility: a single user subscription's detail, including its current quota status
        /// (live Used/Limit per feature group, via <see cref="AdminUserSubscriptionDto.FeatureGroups"/>) - unlike
        /// the paged <see cref="GetUserSubscriptionsAsync"/>, which never sets that field.</summary>
        Task<ResultData<AdminUserSubscriptionDto>> GetUserSubscriptionAsync([NotNull] ISpecification<UserSubscription> specification);

        /// <summary>Admin-initiated comped grant for a support case - creates and activates a new subscription immediately, bypassing payment. Returns the new subscription's id.</summary>
        Task<ResultData<long>> GrantSubscriptionAsync([NotNull] GrantUserSubscriptionRequestDto requestDto);

        /// <summary>
        /// Admin-initiated immediate revocation for a support case (unlike the user-facing cancel-at-period-end
        /// flow). If the subscription is gateway-recurring, also terminates it gateway-side first so no further
        /// billing happens, then flips it locally Cancelled right away - access stops immediately, not at period end.
        /// </summary>
        Task<ResultData<bool>> RevokeUserSubscriptionAsync(long userSubscriptionId);

        /// <summary>
        /// Admin: adds the plan's current features to every Active subscription on it that is missing them (see
        /// ISubscriptionQuotaService.SyncPlanFeaturesAsync). Requires the admin's authenticator code (step-up 2FA,
        /// ITwoFactorService.VerifyCodeAsync) and refuses without it.
        /// </summary>
        Task<ResultData<SyncPlanFeaturesResponseDto>> SyncPlanFeaturesAsync(long subscriptionPlanId, long adminUserId, string? twoFactorCode);

        /// <summary>Admin-initiated support-case extension: pushes the subscription's ExpirationDate forward by the given number of days. Local record only - never re-bills or touches the gateway side.</summary>
        Task<ResultData<bool>> ExtendUserSubscriptionAsync(long userSubscriptionId, int days);

        /// <summary>
        /// Admin-initiated support-case "resync from gateway" - the source-of-truth counterpart to
        /// <see cref="ExtendUserSubscriptionAsync"/>'s blunt day-count guess. Reads the gateway's own live
        /// status/current period end (<c>IRecurringPaymentGatewayProvider.GetSubscriptionStatusAsync</c>) for a
        /// recurring subscription that looks overdue and, if the gateway confirms it's still active, syncs
        /// <c>ExpirationDate</c> directly to its real period end and resets quota (<c>ISubscriptionQuotaService.
        /// SyncExpirationFromGatewayAsync</c>) - the same self-healing check
        /// <c>SubscriptionQuotaService.ExpireOverdueSubscriptionsAsync</c>'s nightly job does automatically once
        /// past its own grace period (<c>SubscriptionQuotaService.OverdueGracePeriod</c>), available here for a
        /// support case without waiting for that job to run. NotValid/SubscriptionNotRecurring for a
        /// one-time/GamaTrain subscription (nothing to ask a gateway about - use
        /// <see cref="ExtendUserSubscriptionAsync"/> instead). <see cref="ResyncSubscriptionResponseDto.Synced"/>
        /// is false (not an error) when the gateway reports anything other than active with a future period end
        /// - <see cref="ResyncSubscriptionResponseDto.GatewayStatus"/> carries the raw reason; the admin can
        /// follow up with <see cref="RevokeUserSubscriptionAsync"/> if they agree it should be cut off locally
        /// too, rather than this action silently doing that itself.
        /// </summary>
        Task<ResultData<ResyncSubscriptionResponseDto>> ResyncUserSubscriptionAsync(long userSubscriptionId);

        /// <summary>Admin visibility: the raw consumption event log, filterable/pageable via the specification (e.g. by UserId, FeatureId, date range).</summary>
        Task<ResultData<ListDataSource<SubscriptionUsageEventDto>>> GetUsageHistoryAsync(ListRequestDto<SubscriptionQuotaConsumptionLog>? requestDto = null);

        /// <summary>Admin visibility: per-feature usage totals within a date range - scoped to one user when UserId is set, aggregated across every user otherwise.</summary>
        Task<ResultData<IEnumerable<SubscriptionUsageAggregateDto>>> GetUsageAggregateAsync([NotNull] GetUsageAggregateRequestDto requestDto);

        /// <summary>
        /// Admin refund of one charge in the usage log (support case): credits its amount back to the subscription's
        /// bucket and returns the amount credited. Needs the admin's current authenticator code. NotFound when the
        /// log does not exist; NotValid when it is a refund row, was already refunded, its subscription is no longer
        /// active, or there is nothing left to credit (bucket re-created by a plan switch, or Used already 0).
        /// </summary>
        Task<ResultData<int>> RefundUsageEventAsync(long logId, long adminUserId, string? twoFactorCode);

        /// <summary>Admin visibility: what a subscription's customer paid for the current period, newest first, for the refund dialog.</summary>
        Task<ResultData<IReadOnlyList<SubscriptionPaymentDto>>> GetSubscriptionPaymentsAsync(long userSubscriptionId);

        /// <summary>
        /// Admin refund of one subscription payment, in full, through its gateway; with CancelSubscription the
        /// subscription also ends now. Needs the admin's current authenticator code. NotFound when the payment isn't
        /// this subscription's; NotValid when it was already refunded, its period is over, or it can't be. The refund comes first: when only the
        /// cancellation fails the result still succeeds, with SubscriptionCancelled false.
        /// </summary>
        Task<ResultData<RefundSubscriptionPaymentResultDto>> RefundSubscriptionPaymentAsync([NotNull] RefundSubscriptionPaymentRequestDto requestDto);

        /// <summary>Fire-and-forget Hangfire job target, enqueued after RefundSubscriptionPaymentAsync - not meant to be called directly.</summary>
        Task SendSubscriptionRefundedEmailAsync([NotNull] SubscriptionRefundEmailRequestDto requestDto);
    }
}
