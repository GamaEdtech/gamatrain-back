namespace GamaEdtech.Application.Interface
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.Subscription;

    /// <summary>
    /// Subscriptions bought with Google Play Billing in the Android app (docs/business/subscriptions.md, "Google Play
    /// subscriptions"). The app sends the purchase token; it is checked with Google, the plan is granted, and only then is
    /// the purchase acknowledged.
    /// </summary>
    [Injectable]
    public interface IGooglePlayPurchaseService
    {
        /// <summary>
        /// Grants the plan a Google Play purchase paid for. Safe to call again with the same token (the app does, to retry an
        /// acknowledgement). Refuses a token another account already used, and a purchase while the account already has an
        /// active subscription from any store: that purchase is left unacknowledged, so Google refunds it.
        /// </summary>
        Task<ResultData<ConfirmGooglePlayPurchaseResponseDto>> ConfirmPurchaseAsync([NotNull] ConfirmGooglePlayPurchaseRequestDto requestDto);

        /// <summary>
        /// Brings the subscription with this purchase token in line with what Google reports now (on a real-time notification):
        /// a paid renewal is recorded and extends it, auto-renew off/on is mirrored, a grace period is flagged, and a purchase
        /// that no longer gives access (expired, on hold, paused, revoked) ends it. A token not granted here yet is granted only
        /// when it replaces this backend's own Play subscription (a plan change the app didn't report); any other one waits for
        /// the app. Returns what was done, for the log.
        /// </summary>
        Task<ResultData<GooglePlaySyncOutcome>> SyncPurchaseAsync([NotNull] string purchaseToken);

        /// <summary>
        /// A refund or chargeback of one order: noted on that order's payment (there is no refunded payment status; a Stripe
        /// refund isn't recorded either), logged, and the subscription synced with Google, which ends it when the refund
        /// revoked access.
        /// </summary>
        Task<ResultData<GooglePlaySyncOutcome>> RecordRefundAsync([NotNull] string purchaseToken, string? orderId);
    }
}
