namespace GamaEdtech.Application.Interface
{
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.DownloadReport;

    [Injectable]
    public interface IDownloadReportService
    {
        Task RecordAsync(PaperDownloadDetailsDto file, long gemsPaid);

        Task<DownloadReportFiltersDto> GetFiltersAsync(CancellationToken cancellationToken);

        Task<DownloadReportDto> GetAsync(DownloadReportQueryDto query, CancellationToken cancellationToken);

        Task<DownloadPaperReportDto> GetPapersAsync(DownloadReportQueryDto query, CancellationToken cancellationToken);

        Task<DownloadPaperEventsDto> GetPaperEventsAsync(long paperId, DownloadReportQueryDto query, CancellationToken cancellationToken);
    }
}
