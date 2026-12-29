namespace GamaEdtech.Presentation.ViewModel.Dashboard
{
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>The dashboard's date range, plus optional filters taken from the report's own group keys.</summary>
    public sealed class PurchaseFunnelRequestViewModel
    {
        [Display]
        public DateOnly? StartDate { get; set; }

        [Display]
        public DateOnly? EndDate { get; set; }

        /// <summary>The viewer's time zone (IANA or Windows id), which the days are in. Omitted or unknown: UTC.</summary>
        [Display]
        public string? TimeZone { get; set; }

        /// <summary>ISO 3166-1 alpha-2.</summary>
        [Display]
        public string? Country { get; set; }

        [Display]
        public string? Device { get; set; }

        [Display]
        public string? Platform { get; set; }

        [Display]
        public string? Channel { get; set; }

        [Display]
        public long? SubscriptionPlanId { get; set; }
    }
}
