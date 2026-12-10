namespace GamaEdtech.Data.Dto.Subscription
{
    /// <summary>What a Google Play notification changed locally (<c>IGooglePlayPurchaseService.SyncPurchaseAsync</c>), for the log and tests.</summary>
    public enum GooglePlaySyncOutcome
    {
        /// <summary>Nothing to change: already in line with Google, or not a subscription this backend granted or can grant.</summary>
        Unchanged,

        /// <summary>A paid renewal was recorded and the expiry moved to Google's.</summary>
        Renewed,

        /// <summary>Auto-renew was turned off in Google Play: it ends at its expiry.</summary>
        CancelAtPeriodEnd,

        /// <summary>Auto-renew was turned back on.</summary>
        Resumed,

        /// <summary>A renewal charge failed and Google is retrying; access is kept.</summary>
        GracePeriod,

        /// <summary>It no longer gives access (expired, on hold, paused or revoked) and was ended.</summary>
        Ended,

        /// <summary>A purchase that replaced this account's own Play subscription in Google Play was granted.</summary>
        Granted,
    }
}
