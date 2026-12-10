namespace GamaEdtech.Presentation.ViewModel.DownloadReport
{
    using System.ComponentModel.DataAnnotations;

    public sealed class DownloadReportRequestViewModel
    {
        public DateOnly? From { get; set; }
        public DateOnly? To { get; set; }

        [Range(1, int.MaxValue)]
        public int? BoardId { get; set; }

        [Range(0, int.MaxValue)]
        public int? ClassificationId { get; set; }

        [StringLength(32)]
        public string? FileType { get; set; }

        public bool? Paid { get; set; }

        [StringLength(20)]
        public string? Channel { get; set; }

        [Range(1, 10000000)]
        public int Page { get; set; } = 1;

        public int PageSize { get; set; } = 10;
    }
}
