namespace GamaEdtech.Presentation.ViewModel.Subscription
{
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>Body of <c>POST admin/subscriptions/users/{id}/payments/{paymentId}/refund</c>.</summary>
    public sealed class RefundSubscriptionPaymentRequestViewModel
    {
        /// <summary>The admin's current 6-digit authenticator code (admin/twofactor).</summary>
        [Display]
        [Required]
        [StringLength(10)]
        public string? TwoFactorCode { get; set; }

        /// <summary>Also end the subscription now: billing stops and it can't be used any more. False leaves it as it is.</summary>
        [Display]
        public bool CancelSubscription { get; set; }
    }
}
