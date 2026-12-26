namespace GamaEdtech.Data.Dto.Subscription
{
    /// <summary>Background-job payload for the refund confirmation email - primitives only, Hangfire serializes it.</summary>
    public sealed class SubscriptionRefundEmailRequestDto
    {
        public required long UserId { get; set; }
        public required string PlanTitle { get; set; }

        /// <summary>With its currency, e.g. "19.00 USD".</summary>
        public required string Amount { get; set; }

        /// <summary>What happens to the subscription now, in one sentence.</summary>
        public required string SubscriptionNote { get; set; }
    }
}
