namespace GamaEdtech.Data.Dto.DownloadReport
{
    using System.Text.Json.Serialization;

    using GamaEdtech.Common.Converter;
    using GamaEdtech.Domain.Enumeration;

    public sealed record DownloadReportQueryDto(DateTimeOffset From, DateTimeOffset ToExclusive, int? ClassificationId,
        string? FileType, bool? Paid, int Page, int PageSize, int? BoardId = null, DownloadChannel? Channel = null);

    public sealed record DownloadReportOptionDto<T>(T Value, string Title);

    public sealed record DownloadReportClassificationOptionDto(int Value, string Title, IReadOnlyList<int> BoardIds);

    public sealed record DownloadReportFiltersDto(string TodayUtc, IReadOnlyList<DownloadReportOptionDto<int>> Boards,
        IReadOnlyList<DownloadReportClassificationOptionDto> Classifications, IReadOnlyList<DownloadReportOptionDto<string>> FileTypes,
        IReadOnlyList<DownloadReportOptionDto<string>> Channels);

    public sealed record DownloadReportDto(long Total, long Paid, long TotalGemsPaid,
        IReadOnlyList<DownloadFileTypeTotalsDto> FileTypes, IReadOnlyList<DownloadReportRowDto> Items, long TotalPurchases, long QuotaPurchases);

    public sealed record DownloadPaperReportDto(long Total, long Paid, long TotalGemsPaid, long TotalPapers,
        IReadOnlyList<DownloadFileTypeTotalsDto> FileTypes, IReadOnlyList<DownloadPaperReportRowDto> Items, long TotalPurchases, long QuotaPurchases);

    public sealed record DownloadPaperReportRowDto(long PaperId, string PaperTitle, long TotalDownloads, long TotalGemsPaid,
        IReadOnlyList<DownloadPaperFileTypeCountDto> FileTypes);

    public sealed record DownloadPaperFileTypeCountDto(string FileType, string Name, long Total);

    public sealed record DownloadPaperEventsDto(long Total, IReadOnlyList<DownloadReportRowDto> Items);

    public sealed record DownloadFileTypeTotalsDto(string FileType, string Name, long Total, long Paid, long GemsPaid);

    public sealed record DownloadReportRowDto(long Id, long PaperId, string Variant, string PaperTitle, int? ClassificationId,
        string? Classification, string FileType, string FileTypeName, string FileName, long GemsPaid, DateTimeOffset DownloadedAt,
        [property: JsonConverter(typeof(EnumerationConverter<DownloadPaymentSource, byte>))] DownloadPaymentSource PaymentSource,
        [property: JsonConverter(typeof(EnumerationConverter<DownloadChannel, byte>))] DownloadChannel Channel)
    {
        public bool Paid => PaymentSource == DownloadPaymentSource.Points || PaymentSource == DownloadPaymentSource.SubscriptionQuota;
    }

    public sealed record DownloadSalesReportDto(long Total, IReadOnlyList<DownloadSalesRowDto> Items);

    public sealed record DownloadSalesRowDto(DateOnly Day,
        [property: JsonConverter(typeof(EnumerationConverter<PurchasableContentType, byte>))] PurchasableContentType ContentType,
        long ContentId, string Variant,
        [property: JsonConverter(typeof(EnumerationConverter<SpendSource, byte>))] SpendSource PaidBy, long Purchases, long GemsPaid);
}
