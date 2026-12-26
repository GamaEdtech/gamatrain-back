namespace GamaEdtech.Data.Dto.Subscription
{
    public sealed class RefundSubscriptionPaymentResultDto
    {
        public decimal RefundedAmount { get; set; }

        /// <summary>
        /// The subscription is over. False when that wasn't asked for, and also when it was asked for but failed: the
        /// money is already back then, so the caller must say so instead of reporting the whole action as failed.
        /// </summary>
        public bool SubscriptionCancelled { get; set; }

        /// <summary>Set when the caller should enqueue the confirmation email (once per refund).</summary>
        public SubscriptionRefundEmailRequestDto? EmailNotification { get; set; }
    }
}
