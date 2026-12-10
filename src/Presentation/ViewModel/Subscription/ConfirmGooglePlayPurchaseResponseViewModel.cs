namespace GamaEdtech.Presentation.ViewModel.Subscription
{
    public sealed class ConfirmGooglePlayPurchaseResponseViewModel
    {
        public long UserSubscriptionId { get; set; }

        public DateTimeOffset? ExpirationDate { get; set; }

        /// <summary>True when this purchase was already confirmed for this account; nothing new was granted.</summary>
        public bool AlreadyConfirmed { get; set; }

        /// <summary>False when Google couldn't be told yet: the plan is granted, but call again later (Google refunds an unacknowledged purchase after 3 days).</summary>
        public bool Acknowledged { get; set; }
    }
}
