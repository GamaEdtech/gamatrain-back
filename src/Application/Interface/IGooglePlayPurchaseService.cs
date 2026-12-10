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
    }
}
