namespace GamaEdtech.Domain.Entity
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAccess.Entities;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Common.DataAnnotation.Schema;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;
    using Microsoft.EntityFrameworkCore.Metadata.Builders;

    [Table(nameof(UserSubscription))]
    public class UserSubscription : IEntity<UserSubscription, long>, IUserId<long>, ICreationDate
    {
        [System.ComponentModel.DataAnnotations.Key]
        [Column(nameof(Id), DataType.Long)]
        [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
        [Required]
        public long Id { get; set; }

        [Column(nameof(UserId), DataType.Long)]
        [Required]
        public long UserId { get; set; }
        public ApplicationUser? User { get; set; }

        [Column(nameof(SubscriptionPlanId), DataType.Long)]
        [Required]
        public long SubscriptionPlanId { get; set; }
        public SubscriptionPlan? SubscriptionPlan { get; set; }

        [Column(nameof(Status), DataType.Byte)]
        [Required]
        public UserSubscriptionStatus Status { get; set; }

        [Column(nameof(CreationDate), DataType.DateTimeOffset)]
        [Required]
        public DateTimeOffset CreationDate { get; set; }

        [Column(nameof(StartDate), DataType.DateTimeOffset)]
        public DateTimeOffset? StartDate { get; set; }

        [Column(nameof(ExpirationDate), DataType.DateTimeOffset)]
        public DateTimeOffset? ExpirationDate { get; set; }

        /// <summary>Snapshot of the resolved plan price at purchase time; plan price edits never affect it.</summary>
        [Column(nameof(PricePaid), DataType.Decimal)]
        [Required]
        public decimal PricePaid { get; set; }

        [Column(nameof(Currency), DataType.Byte)]
        [Required]
        public Currency Currency { get; set; }

        /// <summary>Snapshot of the resolved plan price's billing interval at purchase time; later price/plan edits never affect it.</summary>
        [Column(nameof(BillingInterval), DataType.Byte)]
        [Required]
        public BillingInterval BillingInterval { get; set; }

        /// <summary>
        /// The gateway's own recurring-subscription id (e.g. Stripe's <c>sub_...</c>, Google Play's purchase token), captured at activation
        /// from the completed Checkout Session. <see langword="null"/> for a one-time/GamaTrain subscription,
        /// or a Stripe subscription that hasn't finished activating yet - doubles as the "is this actually
        /// recurring" signal, so a client-facing AutoRenews flag is just <c>ExternalSubscriptionId is not null</c>.
        /// </summary>
        [Column(nameof(ExternalSubscriptionId), DataType.String)]
        [StringLength(500)]
        public string? ExternalSubscriptionId { get; set; }

        /// <summary>
        /// Set when the user requests cancellation (<c>POST subscriptions/me/cancel</c>). The subscription stays
        /// <see cref="UserSubscriptionStatus.Active"/> - quota still usable - until <see cref="ExpirationDate"/>,
        /// at which point the existing <c>customer.subscription.deleted</c> webhook path (unchanged) flips
        /// <see cref="Status"/> to <see cref="UserSubscriptionStatus.Cancelled"/>, exactly like it already does
        /// for any other subscription-ended reason.
        /// </summary>
        [Column(nameof(CancelAtPeriodEnd), DataType.Boolean)]
        [Required]
        public bool CancelAtPeriodEnd { get; set; }

        /// <summary>
        /// Set when the user requests a downgrade (<c>POST subscriptions/me/switch</c> to a cheaper plan) -
        /// the subscription stays on its current <see cref="SubscriptionPlanId"/>/<see cref="PricePaid"/> until
        /// <see cref="ExpirationDate"/>, at which point the renewal webhook path (<c>RenewSubscriptionAsync</c>)
        /// applies this plan instead of just extending the current one. <see langword="null"/> when no downgrade
        /// is pending. An upgrade never sets this - it applies immediately instead.
        /// </summary>
        [Column(nameof(PendingSwitchSubscriptionPlanId), DataType.Long)]
        public long? PendingSwitchSubscriptionPlanId { get; set; }
        public SubscriptionPlan? PendingSwitchSubscriptionPlan { get; set; }

        /// <summary>
        /// Snapshot of the resolved price for <see cref="PendingSwitchSubscriptionPlanId"/> at request time, not
        /// re-resolved at renewal - must match whatever price the gateway's own Subscription Schedule already
        /// locked in, not a possibly-since-edited <see cref="SubscriptionPlanPrice"/> row. No paired
        /// PendingSwitchCurrency column - a pending switch is only ever created when it's already the same
        /// <see cref="Currency"/> as the current subscription, so nothing new to track there.
        /// </summary>
        [Column(nameof(PendingSwitchPricePaid), DataType.Decimal)]
        public decimal? PendingSwitchPricePaid { get; set; }

        /// <summary>
        /// Set alongside <see cref="PendingSwitchSubscriptionPlanId"/> whenever a pending downgrade also moves
        /// the subscription to a different <see cref="BillingInterval"/> (e.g. a deferred Annual -&gt; Monthly
        /// move, plan unchanged or not) - <see langword="null"/> whenever no switch is pending.
        /// <c>RenewSubscriptionAsync</c> applies it together with the other PendingSwitch* fields at the next
        /// renewal boundary, the same "keep what you have until period end" deferral a plan-only downgrade
        /// already gets - nothing is billed differently in the meantime, so there's no forfeited-value/refund
        /// question to answer. Added 2026-08-19 (issue reported live: <c>me/switch</c> rejected every interval
        /// downgrade outright via <c>IntervalDowngradeNotSupported</c>, even though deferring it to period end
        /// needed no proration decision at all - see docs/business/subscriptions.md, "Plan upgrade/downgrade
        /// with proration").
        /// </summary>
        [Column(nameof(PendingSwitchBillingInterval), DataType.Byte)]
        public BillingInterval? PendingSwitchBillingInterval { get; set; }

        /// <summary>
        /// Set when the gateway reports a failed renewal charge (Stripe's <c>invoice.payment_failed</c>,
        /// while its own Smart Retries are still ongoing) - cleared back to <see langword="null"/> the next
        /// time <c>RenewSubscriptionAsync</c> succeeds (a later retry succeeded, or a manual card update
        /// triggered a successful charge). Visibility only - deliberately never changes <see cref="Status"/>,
        /// <see cref="ExpirationDate"/>, or quota consumption; the subscription stays exactly as usable as
        /// before until <see cref="ExpirationDate"/> naturally passes or Stripe's own retries exhaust and fire
        /// <c>customer.subscription.deleted</c> (unchanged, see <c>CancelSubscriptionAsync</c>). Lets a client
        /// show a "payment failed, please update your card" prompt during Stripe's own dunning window, which
        /// was previously entirely invisible locally - see docs/business/subscriptions.md, "Dunning
        /// visibility".
        /// </summary>
        [Column(nameof(LastPaymentFailedDate), DataType.DateTimeOffset)]
        public DateTimeOffset? LastPaymentFailedDate { get; set; }

        /// <summary>
        /// Short-lived claim (see <c>SubscriptionService.SwitchSubscriptionPlanAsync</c>) preventing a
        /// second, concurrent switch/purchase-as-switch request from ever reaching the gateway while one is
        /// already in flight for this same row - found 2026-08-15: the Stripe call
        /// (<c>ProrationBehavior = "always_invoice"</c>, billed immediately for an upgrade) happened before any
        /// local write, and Stripe's own idempotency key was regenerated fresh on every call, so a double-click
        /// or client retry could reach Stripe twice and charge the card twice for one logical action. Claimed
        /// via a guarded conditional `UPDATE` (same pattern as <see cref="UserSubscriptionQuota"/> consumption)
        /// *before* the gateway call, not after - a second concurrent request sees this still in the future and
        /// is rejected locally, never reaching Stripe at all. Cleared back to <see langword="null"/> by
        /// <c>ApplyPlanSwitchAsync</c>/<c>RequestPlanSwitchAsync</c> once the switch actually completes;
        /// otherwise expires on its own after a short TTL (a failed attempt isn't blocked forever).
        /// </summary>
        [Column(nameof(SwitchLockedUntil), DataType.DateTimeOffset)]
        public DateTimeOffset? SwitchLockedUntil { get; set; }

        public virtual ICollection<UserSubscriptionQuota> Quotas { get; set; } = [];

        public virtual ICollection<Payment> Payments { get; set; } = [];

        public void Configure([NotNull] EntityTypeBuilder<UserSubscription> builder)
        {
            _ = builder.Property(t => t.PricePaid).HasPrecision(36, 18);
            _ = builder.Property(t => t.PendingSwitchPricePaid).HasPrecision(36, 18);
            _ = builder.OwnEnumeration<UserSubscription, UserSubscriptionStatus, byte>(t => t.Status);
            _ = builder.OwnEnumeration<UserSubscription, Currency, byte>(t => t.Currency);
            _ = builder.OwnEnumeration<UserSubscription, BillingInterval, byte>(t => t.BillingInterval);
            _ = builder.OwnEnumeration<UserSubscription, BillingInterval, byte>(t => t.PendingSwitchBillingInterval);
            _ = builder.HasOne(t => t.User).WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.NoAction);
            _ = builder.HasOne(t => t.SubscriptionPlan).WithMany().HasForeignKey(t => t.SubscriptionPlanId).OnDelete(DeleteBehavior.NoAction);
            _ = builder.HasOne(t => t.PendingSwitchSubscriptionPlan).WithMany().HasForeignKey(t => t.PendingSwitchSubscriptionPlanId).OnDelete(DeleteBehavior.NoAction);
            _ = builder.HasIndex(t => new { t.UserId, t.Status });
            _ = builder.HasIndex(t => new { t.Status, t.ExpirationDate });
            // A Google Play purchase is found by its token (the confirm call, later Google's notifications).
            _ = builder.HasIndex(t => t.ExternalSubscriptionId);
        }
    }
}
