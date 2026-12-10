namespace GamaEdtech.Domain.Enumeration
{
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAnnotation;

    public sealed class DownloadChannel : Enumeration<DownloadChannel, byte>
    {
        [Display]
        public static readonly DownloadChannel Website = new(nameof(Website), 1);

        [Display]
        public static readonly DownloadChannel ExamImport = new(nameof(ExamImport), 2);

        public DownloadChannel()
        {
        }

        public DownloadChannel(string name, byte value) : base(name, value)
        {
        }
    }
}
