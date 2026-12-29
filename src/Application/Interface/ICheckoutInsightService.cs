namespace GamaEdtech.Application.Interface
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.Checkout;

    /// <summary>The purchase funnel: where checkouts come from and how they end. Analytics only. See docs/business/purchase-funnel.md.</summary>
    [Injectable]
    public interface ICheckoutInsightService
    {
        /// <summary>Records where a checkout was opened from. Never throws and reports nothing: a purchase must go on without it.</summary>
        Task RecordCheckoutAsync(long paymentId, CheckoutSourceDto? source);

        /// <summary>
        /// Hourly job: asks the gateway how closed checkouts ended, newest first, a limited number a run (also fills payments made
        /// before this existed). Stops when the gateway can't be asked. Returns how many were filled.
        /// </summary>
        Task<ResultData<int>> EnrichCheckoutsAsync();

        /// <summary>The report for first-subscription checkouts opened in the range.</summary>
        Task<ResultData<PurchaseFunnelDto>> GetPurchaseFunnelAsync([NotNull] PurchaseFunnelRequestDto requestDto);
    }
}
