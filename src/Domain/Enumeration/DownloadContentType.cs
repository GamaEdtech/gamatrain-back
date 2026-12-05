namespace GamaEdtech.Domain.Enumeration
{
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.DataAnnotation;

    /// <summary>
    /// What POST downloads/{id}/type/... downloads. Deliberately separate from the broader ContentType (used by the
    /// unrelated games/spends endpoint, which also has a Test member) so this feature's API surface - including its
    /// Swagger schema - only exposes the values it supports. Multimedia (2) was removed with the multimedia pages
    /// (2026-12); the value is never reused.
    /// </summary>
    public sealed class DownloadContentType : Enumeration<DownloadContentType, byte>
    {
        [Display]
        public static readonly DownloadContentType PastPaper = new(nameof(PastPaper), 1);

        [Display]
        public static readonly DownloadContentType Exam = new(nameof(Exam), 3);

        public DownloadContentType()
        {
        }

        public DownloadContentType(string name, byte value) : base(name, value)
        {
        }
    }
}
