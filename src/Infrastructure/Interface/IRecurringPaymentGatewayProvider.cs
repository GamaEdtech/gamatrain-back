namespace GamaEdtech.Infrastructure.Interface
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.Service.Factory;
    using GamaEdtech.Data.Dto.Provider.PaymentGateway;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;

    /// <summary>
    /// Optional capability alongside <see cref="IPaymentGatewayProvider"/> - only implemented by gateways that
    /// support native recurring billing (Stripe today; GamaTrain's crypto wallet has no saved-payment-method/
    /// auto-charge concept and never will implement this). Resolved the same way, via
    /// <c>IGenericFactory&lt;IRecurringPaymentGatewayProvider, PaymentGateway&gt;.GetProvider(gateway)</c>, which
    /// already returns <see langword="null"/> gracefully for a gateway that doesn't register one - callers branch
    /// on that instead of a capability flag.
    /// </summary>
    [Injectable]
    public interface IRecurringPaymentGatewayProvider : IProvider<PaymentGateway>
    {
        /// <summary>Creates the gateway's own recurring subscription/checkout - never resolves pricing/mapping itself, the caller hands it an already-resolved external price id.</summary>
        Task<ResultData<CreateResponseDto>> CreateSubscriptionCheckoutAsync([NotNull] CreateSubscriptionCheckoutRequestDto requestDto);

        /// <summary>
        /// Reads the raw body/signature header itself (mirroring <c>IEmailProvider.ProccessInboundEmailAsync</c>'s
        /// inbound-webhook handling) and verifies+parses into a typed event - no DB access; the caller
        /// (<c>PaymentService</c>) does all persistence based on the result.
        /// </summary>
        Task<ResultData<RecurringWebhookEventDto>> ParseWebhookEventAsync([NotNull] HttpRequest request);

        /// <summary>
        /// Requests cancel-at-period-end on the gateway's own recurring subscription - the gateway keeps tracking
        /// the exact end date and still fires its own subscription-ended event then, which the existing webhook
        /// handler already processes unchanged. Never touches local state itself.
        /// </summary>
        Task<ResultData<bool>> CancelSubscriptionAsync([NotNull] string externalSubscriptionId);

        /// <summary>Reverses a pending cancel-at-period-end - the subscription goes back to renewing normally. Never touches local state itself.</summary>
        Task<ResultData<bool>> ResumeSubscriptionAsync([NotNull] string externalSubscriptionId);

        /// <summary>
        /// Immediately cancels the gateway's own recurring subscription - unlike <see cref="CancelSubscriptionAsync"/>
        /// (which waits for the current period to end), this stops billing right away. Admin-initiated revoke for a
        /// support case only - the self-service <c>subscriptions/me/cancel</c> flow always uses the period-end
        /// version instead. Never touches local state itself.
        /// </summary>
        Task<ResultData<bool>> TerminateSubscriptionAsync([NotNull] string externalSubscriptionId);

        /// <summary>
        /// Gives a subscription payment back in full. <paramref name="externalTransactionId"/> is the payment's own
        /// TransactionId (Stripe: an invoice id, or a Checkout Session id on older rows). Safe to repeat for the same
        /// <paramref name="paymentId"/>: a payment already refunded at the gateway is reported as refunded, never paid
        /// back twice. Only the money: the subscription and local state are untouched.
        /// </summary>
        Task<ResultData<RefundPaymentResultDto>> RefundPaymentAsync(long paymentId, [NotNull] string externalTransactionId);

        /// <summary>
        /// Swaps the gateway's own recurring subscription onto a different price. <paramref name="immediate"/> =
        /// <see langword="true"/> (upgrade): bills the prorated difference right away via a plain price/item
        /// update (releasing any attached schedule first, so the update is actually honored) - the returned
        /// <see cref="SwitchSubscriptionPlanResultDto.PaymentConfirmed"/> reflects whether that charge actually
        /// collected, since the update call itself can report overall success before the charge resolves; the
        /// caller must not apply the plan/quota change unless this is true. <paramref name="targetSubscriptionPlanId"/>/
        /// <paramref name="targetPricePaid"/>/<paramref name="targetBillingInterval"/> are stamped onto the
        /// gateway subscription's own metadata (only meaningful when <paramref name="immediate"/> is true) so
        /// that if the charge is instead still pending/declined at this call and later succeeds on one of the
        /// gateway's own retries, the resulting webhook can still find and apply the intended plan/quota change
        /// (<c>RecurringWebhookEventDto.TargetSubscriptionPlanId</c>'s own doc comment) - without this, that
        /// later success would have nothing local to act on. <paramref name="immediate"/> = <see langword=
        /// "false"/> (downgrade): the new price must not take effect or bill until the current period ends - a
        /// bare update with no-proration still applies immediately, it only skips generating a proration
        /// invoice line, so this is managed via a 2-phase subscription schedule instead (the gateway's own
        /// documented mechanism for deferring a price change to period end); nothing bills now, so
        /// PaymentConfirmed is always true here and the target-plan metadata isn't written (a deferred switch's
        /// own pending-plan tracking is entirely local - see <c>UserSubscription.PendingSwitchSubscriptionPlanId</c>).
        /// Never touches local state itself.
        /// </summary>
        Task<ResultData<SwitchSubscriptionPlanResultDto>> SwitchSubscriptionPlanAsync(
            [NotNull] string externalSubscriptionId, [NotNull] string newExternalPriceId, bool immediate,
            long targetSubscriptionPlanId, decimal targetPricePaid, [NotNull] BillingInterval targetBillingInterval);

        /// <summary>
        /// No-side-effect preview of exactly what an immediate <see cref="SwitchSubscriptionPlanAsync"/>(...,
        /// immediate: true) call would charge right now - the same proration Stripe itself would compute, via
        /// the gateway's own dedicated preview API, never a locally-approximated estimate. Only meaningful for
        /// the immediate/upgrade case; a deferred switch never bills anything now; callers only ask for a
        /// preview before an immediate switch specifically because real money moves synchronously on that path.
        /// Never touches local state, never touches the gateway's own subscription either - purely a read.
        /// </summary>
        Task<ResultData<decimal>> PreviewSwitchSubscriptionPlanAsync([NotNull] string externalSubscriptionId, [NotNull] string newExternalPriceId);

        /// <summary>
        /// Reads the gateway's own live status and current billing period end for a recurring subscription -
        /// the source of truth a caller checks before trusting (or overriding) local state that looks overdue:
        /// a subscription's own renewal webhook can be missed or delayed (confirmed live - a subscription's
        /// invoice.paid arrived consistently ~1 hour after the naive expectation, every cycle, still perfectly
        /// healthy) without the gateway itself having actually lapsed. Used by
        /// <c>SubscriptionQuotaService.ExpireOverdueSubscriptionsAsync</c> before ever expiring/terminating a
        /// recurring subscription that's overdue only locally, and by the admin "resync from gateway" action
        /// (<c>SubscriptionService.ResyncUserSubscriptionAsync</c>) for a support case. Never touches local
        /// state or the gateway's own subscription - purely a read, same as
        /// <see cref="PreviewSwitchSubscriptionPlanAsync"/>.
        /// </summary>
        Task<ResultData<SubscriptionStatusResponseDto>> GetSubscriptionStatusAsync([NotNull] string externalSubscriptionId);

        /// <summary>
        /// How a closed first-subscription checkout ended, for the purchase funnel: whether a card was tried, why it was refused
        /// and the card's country. <paramref name="transactionId"/> is <c>Payment.TransactionId</c>: the checkout's own id
        /// (unpaid) or its first invoice's (paid). A read only. NotFound: the gateway doesn't know that id, so asking again is
        /// pointless; Failed: the gateway couldn't be asked now.
        /// </summary>
        Task<ResultData<CheckoutOutcomeDto>> GetCheckoutOutcomeAsync([NotNull] string transactionId);
    }
}
