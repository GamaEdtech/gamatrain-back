namespace GamaEdtech.Presentation.Api.Areas.Admin.Controllers
{
    using Asp.Versioning;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.Identity;
    using GamaEdtech.Data.Dto.DownloadReport;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Presentation.ViewModel.DownloadReport;

    using Microsoft.AspNetCore.Mvc;

    [Common.DataAnnotation.Area(nameof(Admin), "Admin")]
    [Route("api/v{version:apiVersion}/[area]/download-reports")]
    [ApiController]
    [ApiVersion("1.0")]
    [Permission(Roles = [nameof(Role.Admin)])]
    public sealed class DownloadReportsController(Lazy<ILogger<DownloadReportsController>> logger, Lazy<IDownloadReportService> reports)
        : ApiControllerBase<DownloadReportsController>(logger)
    {
        /// <summary>Report filter choices and the current UTC calendar date (YYYY-MM-DD) for the date picker.</summary>
        [HttpGet("filters"), Produces<ApiResponse<DownloadReportFiltersDto>>]
        public async Task<IActionResult<DownloadReportFiltersDto>> GetFilters(CancellationToken cancellationToken)
        {
            Response.Headers.CacheControl = "private,no-store";
            var result = await reports.Value.GetFiltersAsync(cancellationToken);
            return Ok<DownloadReportFiltersDto>(new(result.Errors) { Data = result.Data });
        }

        /// <summary>Report from the start of <c>from</c> through the end of <c>to</c>, both in UTC.
        /// A single supplied date selects one day. With neither supplied, the report uses today in UTC.</summary>
        [HttpGet, Produces<ApiResponse<DownloadReportDto>>]
        public Task<IActionResult<DownloadReportDto>> GetReport([FromQuery] DownloadReportRequestViewModel request, CancellationToken cancellationToken) =>
            RunReportAsync(request, query => reports.Value.GetAsync(query, cancellationToken));

        [HttpGet("papers"), Produces<ApiResponse<DownloadPaperReportDto>>]
        public Task<IActionResult<DownloadPaperReportDto>> GetPapers([FromQuery] DownloadReportRequestViewModel request, CancellationToken cancellationToken) =>
            RunReportAsync(request, query => reports.Value.GetPapersAsync(query, cancellationToken));

        [HttpGet("sales"), Produces<ApiResponse<DownloadSalesReportDto>>]
        public async Task<IActionResult<DownloadSalesReportDto>> GetSales([FromQuery] DownloadReportRequestViewModel request,
            [FromQuery] string? contentType, CancellationToken cancellationToken)
        {
            PurchasableContentType? type = null;
            return contentType is not null && !contentType.TryGetFromNameOrValue<PurchasableContentType, byte>(out type)
                ? Ok<DownloadSalesReportDto>(new(new Error { Message = "Choose a valid purchase content type." }))
                : await RunReportAsync(request, query => reports.Value.GetSalesAsync(query, cancellationToken, type));
        }

        [HttpGet("papers/{paperId:long:min(1)}/events"), Produces<ApiResponse<DownloadPaperEventsDto>>]
        public Task<IActionResult<DownloadPaperEventsDto>> GetPaperEvents([FromRoute] long paperId, [FromQuery] DownloadReportRequestViewModel request,
            CancellationToken cancellationToken) =>
            RunReportAsync(request, query => reports.Value.GetPaperEventsAsync(paperId, query, cancellationToken));

        private async Task<IActionResult<T>> RunReportAsync<T>(DownloadReportRequestViewModel request, Func<DownloadReportQueryDto, Task<ResultData<T>>> loadReport)
        {
            ArgumentNullException.ThrowIfNull(request);
            Response.Headers.CacheControl = "private,no-store";
            var start = request.From ?? request.To ?? DateOnly.FromDateTime(DateTime.UtcNow);
            var end = request.To ?? start;
            if (end < start)
            {
                return Ok<T>(new(new Error { Message = "The end date must be on or after the start date." }));
            }
            if (end == DateOnly.MaxValue)
            {
                return Ok<T>(new(new Error { Message = "The end date is out of range." }));
            }
            if (end.DayNumber - start.DayNumber >= 366)
            {
                return Ok<T>(new(new Error { Message = "Choose a range of 366 days or fewer." }));
            }
            if (request.PageSize is not (10 or 20 or 50))
            {
                return Ok<T>(new(new Error { Message = "Choose 10, 20, or 50 rows per page." }));
            }

            DownloadChannel? channel = null;
            if (request.Channel is not null && !request.Channel.TryGetFromNameOrValue<DownloadChannel, byte>(out channel))
            {
                return Ok<T>(new(new Error { Message = "Choose Website or Exam import." }));
            }

            var query = new DownloadReportQueryDto(new(start, TimeOnly.MinValue, TimeSpan.Zero),
                new(end.AddDays(1), TimeOnly.MinValue, TimeSpan.Zero), request.ClassificationId, request.FileType, request.Paid,
                request.Page, request.PageSize, request.BoardId, channel);
            var report = await loadReport(query);
            return Ok<T>(new(report.Errors) { Data = report.Data });
        }
    }
}
