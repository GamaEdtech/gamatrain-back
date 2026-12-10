namespace GamaEdtech.Presentation.ViewModel.Subscription
{
    using GamaEdtech.Common.DataAnnotation;

    public sealed class ConfirmGooglePlayPurchaseRequestViewModel
    {
        /// <summary>The Play subscription (product) id the app bought.</summary>
        [Display]
        [Required]
        [StringLength(200)]
        public string? ProductId { get; set; }

        /// <summary>The purchase token Google Play returned to the app.</summary>
        [Display]
        [Required]
        [StringLength(500)]
        public string? PurchaseToken { get; set; }
    }
}
