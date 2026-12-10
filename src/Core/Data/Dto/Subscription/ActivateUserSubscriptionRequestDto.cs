namespace GamaEdtech.Data.Dto.Subscription
{
    public sealed class ActivateUserSubscriptionRequestDto
    {
        public required long UserSubscriptionId { get; set; }

        /// <summary>The gateway's own recurring-subscription id, when the purchase was a Stripe subscription checkout - null otherwise.</summary>
        public string? ExternalSubscriptionId { get; set; }

        /// <summary>The end of the paid period as the store reports it (Google Play); null computes it from the billing interval.</summary>
        public DateTimeOffset? ExpirationDate { get; set; }
    }
}
