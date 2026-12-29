namespace GamaEdtech.Presentation.ViewModel.Subscription
{
    using GamaEdtech.Common.DataAnnotation;

    public sealed class CheckoutRecoveryOfferRequestViewModel
    {
        /// <summary>The token from the checkout recovery email's link.</summary>
        [Display]
        [Required]
        [StringLength(1000)]
        public string? Token { get; set; }

        /// <summary>Where the checkout was opened from (purchase funnel). Optional, and never a reason to refuse the purchase.</summary>
        [Display]
        public CheckoutSourceViewModel? Source { get; set; }
    }
}
