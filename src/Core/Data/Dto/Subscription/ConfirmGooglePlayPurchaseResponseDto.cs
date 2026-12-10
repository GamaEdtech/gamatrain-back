namespace GamaEdtech.Data.Dto.Subscription
{
    public sealed class ConfirmGooglePlayPurchaseResponseDto
    {
        public long UserSubscriptionId { get; set; }

        public DateTimeOffset? ExpirationDate { get; set; }

        /// <summary>True when this purchase had already been confirmed for this account (a repeated call); nothing new was granted.</summary>
        public bool AlreadyConfirmed { get; set; }

        /// <summary>
        /// False when Google couldn't be told yet. The plan is granted either way; the app should call again later, because
        /// Google refunds a purchase that isn't acknowledged within 3 days.
        /// </summary>
        public bool Acknowledged { get; set; }
    }
}
