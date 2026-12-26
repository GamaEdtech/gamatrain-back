namespace GamaEdtech.Data.Dto.Subscription
{
    using GamaEdtech.Domain.Enumeration;

    /// <summary>One payment of a subscription, for the admin refund dialog.</summary>
    public sealed class SubscriptionPaymentDto
    {
        public long Id { get; set; }
        public decimal Amount { get; set; }
        public required Currency Currency { get; set; }
        public required PaymentStatus Status { get; set; }
        public PaymentKind? Kind { get; set; }
        public DateTimeOffset Date { get; set; }
        public decimal? RefundedAmount { get; set; }
        public DateTimeOffset? RefundDate { get; set; }

        /// <summary>Paid, not free, and through a gateway that can give it back.</summary>
        public bool Refundable { get; set; }
    }
}
