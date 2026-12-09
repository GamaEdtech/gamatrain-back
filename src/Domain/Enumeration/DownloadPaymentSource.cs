namespace GamaEdtech.Domain.Enumeration
{
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAnnotation;

    public sealed class DownloadPaymentSource : Enumeration<DownloadPaymentSource, byte>
    {
        [Display]
        public static readonly DownloadPaymentSource Unknown = new(nameof(Unknown), 0);

        [Display]
        public static readonly DownloadPaymentSource Free = new(nameof(Free), 1);

        [Display]
        public static readonly DownloadPaymentSource Owned = new(nameof(Owned), 2);

        [Display]
        public static readonly DownloadPaymentSource Points = new(nameof(Points), 3);

        [Display]
        public static readonly DownloadPaymentSource SubscriptionQuota = new(nameof(SubscriptionQuota), 4);

        public DownloadPaymentSource()
        {
        }

        public DownloadPaymentSource(string name, byte value) : base(name, value)
        {
        }
    }
}
