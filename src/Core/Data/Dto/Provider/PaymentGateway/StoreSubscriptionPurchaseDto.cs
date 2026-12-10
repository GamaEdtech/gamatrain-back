namespace GamaEdtech.Data.Dto.Provider.PaymentGateway
{
    /// <summary>The store's own state of a subscription purchase (Google Play's <c>SubscriptionState</c>).</summary>
    public enum StoreSubscriptionState
    {
        Unknown,

        /// <summary>Bought, but the payment hasn't cleared yet (e.g. a cash payment): nothing is granted until it does.</summary>
        Pending,

        Active,

        /// <summary>A renewal payment failed and the store is retrying; the user keeps access meanwhile.</summary>
        InGracePeriod,

        /// <summary>The grace period ended without payment; no access.</summary>
        OnHold,

        Paused,

        /// <summary>Auto-renew was turned off; still paid for until the expiry time.</summary>
        Canceled,

        Expired,

        PendingPurchaseCanceled,
    }

    /// <summary>A store subscription purchase as the store reports it. Read only; nothing here is trusted from the client.</summary>
    public sealed class StoreSubscriptionPurchaseDto
    {
        public required StoreSubscriptionState State { get; set; }

        /// <summary>The store's product (subscription) id.</summary>
        public required string ProductId { get; set; }

        /// <summary>Google Play's base plan id: which billing period of the product was bought.</summary>
        public string? BasePlanId { get; set; }

        public DateTimeOffset? StartTime { get; set; }

        /// <summary>The end of the paid (or grace) period.</summary>
        public DateTimeOffset? ExpiryTime { get; set; }

        /// <summary>The order of the latest successful payment (Google: <c>GPA.xxxx-xxxx-xxxx-xxxxx</c>, renewals add <c>..0</c>, <c>..1</c>, ...).</summary>
        public string? LatestOrderId { get; set; }

        /// <summary>The purchase this one replaced (an upgrade, downgrade or resubscription), if any.</summary>
        public string? LinkedPurchaseToken { get; set; }

        /// <summary>Whether the purchase was acknowledged. Google refunds one that isn't within 3 days.</summary>
        public bool Acknowledged { get; set; }

        public bool AutoRenewing { get; set; }

        /// <summary>A license-tester purchase: no money moved.</summary>
        public bool TestPurchase { get; set; }

        /// <summary>
        /// Whether the user is entitled right now: paid (active, or auto-renew turned off but not ended yet) or in the
        /// store's grace period, and not past the expiry time.
        /// </summary>
        public bool IsEntitled(DateTimeOffset now) =>
            State is StoreSubscriptionState.Active or StoreSubscriptionState.Canceled or StoreSubscriptionState.InGracePeriod
            && ExpiryTime > now;
    }
}
