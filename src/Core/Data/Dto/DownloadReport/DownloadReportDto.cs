namespace GamaEdtech.Data.Dto.DownloadReport
{
    using GamaEdtech.Domain.Enumeration;

    public sealed record PaperDownloadDetailsDto(long PaperId, long FileId, string? PaperTitle, PastPaperFileKind Kind, string FileName,
        int? CurriculumPaperId, int? CurriculumResourceTypeId, int? CurriculumDocumentTypeId);

    public sealed record DownloadReportQueryDto(DateTimeOffset From, DateTimeOffset ToExclusive, int? ClassificationId,
        string? FileType, bool? Paid, int Page, int PageSize, int? BoardId = null);

    public sealed record DownloadReportOptionDto<T>(T Value, string Title);

    public sealed record DownloadReportClassificationOptionDto(int Value, string Title, IReadOnlyList<int> BoardIds);

    public sealed record DownloadReportFiltersDto(string TodayUtc, IReadOnlyList<DownloadReportOptionDto<int>> Boards,
        IReadOnlyList<DownloadReportClassificationOptionDto> Classifications, IReadOnlyList<DownloadReportOptionDto<string>> FileTypes);

    public sealed record DownloadReportDto(long Total, long Paid, long TotalGemsPaid,
        IReadOnlyList<DownloadFileTypeTotalsDto> FileTypes, IReadOnlyList<DownloadReportRowDto> Items);

    public sealed record DownloadPaperReportDto(long Total, long Paid, long TotalGemsPaid, long TotalPapers,
        IReadOnlyList<DownloadFileTypeTotalsDto> FileTypes, IReadOnlyList<DownloadPaperReportRowDto> Items);

    public sealed record DownloadPaperReportRowDto(long PaperId, string PaperTitle, long TotalDownloads, long TotalGemsPaid,
        IReadOnlyList<DownloadPaperFileTypeCountDto> FileTypes);

    public sealed record DownloadPaperFileTypeCountDto(string FileType, string Name, long Total);

    public sealed record DownloadPaperEventsDto(long Total, IReadOnlyList<DownloadReportRowDto> Items);

    public sealed record DownloadFileTypeTotalsDto(string FileType, string Name, long Total, long Paid, long GemsPaid);

    public sealed record DownloadReportRowDto(long Id, long PaperId, long FileId, string PaperTitle, int? ClassificationId,
        string? Classification, string FileType, string FileTypeName, string FileName, long GemsPaid, DateTimeOffset DownloadedAt)
    {
        public bool Paid => GemsPaid > 0;
    }
}
