namespace GamaEdtech.Data.Dto.Subscription
{
    public sealed class RefundSubscriptionPaymentRequestDto
    {
        public required long UserSubscriptionId { get; set; }
        public required long PaymentId { get; set; }
        public required long AdminUserId { get; set; }
        public required string? TwoFactorCode { get; set; }

        /// <summary>Also end the subscription now: billing stops and it can't be used any more.</summary>
        public bool CancelSubscription { get; set; }
    }
}
