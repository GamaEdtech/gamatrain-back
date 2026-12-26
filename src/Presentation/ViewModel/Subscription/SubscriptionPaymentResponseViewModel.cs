namespace GamaEdtech.Presentation.ViewModel.Subscription
{
    using System.Text.Json.Serialization;

    using GamaEdtech.Common.Converter;
    using GamaEdtech.Domain.Enumeration;

    /// <summary>One payment of a subscription, <c>GET admin/subscriptions/users/{id}/payments</c>.</summary>
    public sealed class SubscriptionPaymentResponseViewModel
    {
        public long Id { get; set; }
        public decimal Amount { get; set; }

        [JsonConverter(typeof(EnumerationConverter<Currency, byte>))]
        public Currency? Currency { get; set; }

        [JsonConverter(typeof(EnumerationConverter<PaymentStatus, byte>))]
        public PaymentStatus? Status { get; set; }

        [JsonConverter(typeof(EnumerationConverter<PaymentKind, byte>))]
        public PaymentKind? Kind { get; set; }

        public DateTimeOffset Date { get; set; }
        public decimal? RefundedAmount { get; set; }
        public DateTimeOffset? RefundDate { get; set; }

        /// <summary>Whether <c>POST admin/subscriptions/users/{id}/payments/{paymentId}/refund</c> can give it back.</summary>
        public bool Refundable { get; set; }
    }
}
