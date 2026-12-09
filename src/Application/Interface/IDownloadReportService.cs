namespace GamaEdtech.Application.Interface
{
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.DownloadReport;
    using GamaEdtech.Domain.Enumeration;

    [Injectable]
    public interface IDownloadReportService
    {
        Task<ResultData<DownloadReportFiltersDto>> GetFiltersAsync(CancellationToken cancellationToken);
        Task<ResultData<DownloadReportDto>> GetAsync(DownloadReportQueryDto query, CancellationToken cancellationToken);
        Task<ResultData<DownloadPaperReportDto>> GetPapersAsync(DownloadReportQueryDto query, CancellationToken cancellationToken);
        Task<ResultData<DownloadPaperEventsDto>> GetPaperEventsAsync(long paperId, DownloadReportQueryDto query, CancellationToken cancellationToken);
        Task<ResultData<DownloadSalesReportDto>> GetSalesAsync(DownloadReportQueryDto query, CancellationToken cancellationToken, PurchasableContentType? contentType = null);
    }
}
