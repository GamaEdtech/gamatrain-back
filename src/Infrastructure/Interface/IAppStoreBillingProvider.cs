namespace GamaEdtech.Infrastructure.Interface
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.Service.Factory;
    using GamaEdtech.Data.Dto.Provider.PaymentGateway;
    using GamaEdtech.Domain.Enumeration;

    /// <summary>
    /// An app store whose purchases happen in the app, not in a checkout this backend starts (Google Play). The backend
    /// reads a purchase by its token and acknowledges it. Resolved through
    /// <c>IGenericFactory&lt;IAppStoreBillingProvider, PaymentGateway&gt;</c>; the same class also implements
    /// <see cref="IRecurringPaymentGatewayProvider"/>, so renewal checks, cancel and admin revoke work as for Stripe.
    /// </summary>
    [Injectable]
    public interface IAppStoreBillingProvider : IProvider<PaymentGateway>
    {
        /// <summary>Reads a subscription purchase from the store. Never touches local state.</summary>
        Task<ResultData<StoreSubscriptionPurchaseDto>> GetSubscriptionPurchaseAsync([NotNull] string purchaseToken);

        /// <summary>
        /// Acknowledges a subscription purchase. The store refunds and ends a purchase that isn't acknowledged within
        /// 3 days, so it is acknowledged only after the plan was granted here.
        /// </summary>
        Task<ResultData<bool>> AcknowledgeSubscriptionAsync([NotNull] string productId, [NotNull] string purchaseToken);
    }
}
