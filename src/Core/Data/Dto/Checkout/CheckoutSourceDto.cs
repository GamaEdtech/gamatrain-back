namespace GamaEdtech.Data.Dto.Checkout
{
    /// <summary>Where a checkout was opened from, as the browser (and the edge, for the country) reported it. Raw: see <see cref="CheckoutSourceRules"/>.</summary>
    public sealed class CheckoutSourceDto
    {
        public string? Country { get; set; }
        public string? Device { get; set; }
        public string? Platform { get; set; }
        public string? Path { get; set; }
        public string? Referrer { get; set; }
        public string? UtmSource { get; set; }
        public string? UtmMedium { get; set; }
        public string? UtmCampaign { get; set; }
    }
}
