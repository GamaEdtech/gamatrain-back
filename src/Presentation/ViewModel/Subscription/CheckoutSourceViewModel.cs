namespace GamaEdtech.Presentation.ViewModel.Subscription
{
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>
    /// Where a checkout was opened from. No length or value checks on purpose: a bad value is dropped or cut when it is stored
    /// (CheckoutSourceRules), it must not fail the purchase.
    /// </summary>
    public sealed class CheckoutSourceViewModel
    {
        /// <summary>Desktop, Mobile or Tablet.</summary>
        [Display]
        public string? Device { get; set; }

        /// <summary>Website, Pwa or AndroidApp.</summary>
        [Display]
        public string? Platform { get; set; }

        /// <summary>The page the plan was chosen on.</summary>
        [Display]
        public string? Path { get; set; }

        /// <summary>The site the visit came from.</summary>
        [Display]
        public string? Referrer { get; set; }

        [Display]
        public string? UtmSource { get; set; }

        [Display]
        public string? UtmMedium { get; set; }

        [Display]
        public string? UtmCampaign { get; set; }
    }
}
