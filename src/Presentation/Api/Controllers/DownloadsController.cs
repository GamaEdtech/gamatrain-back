namespace GamaEdtech.Presentation.Api.Controllers
{
    using System.Diagnostics.CodeAnalysis;

    using Asp.Versioning;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Identity;
    using GamaEdtech.Data.Dto.Content;
    using GamaEdtech.Presentation.ViewModel.Content;

    using Microsoft.AspNetCore.Authorization;
    using Microsoft.AspNetCore.Mvc;
    using Microsoft.Extensions.Logging;

    /// <summary>
    /// Resolves downloadable content (past paper files; exam files and the removed multimedia are
    /// refused). Combines the source lookup, the downloader's charge
    /// (quota-then-points, only when the source reports a price), and the content owner's
    /// commission accrual (only when the source reports an owner) into a single call - see
    /// docs/business/content-delivery.md.
    /// </summary>
    [Route("api/v{version:apiVersion}/[controller]")]
    [ApiController]
    [ApiVersion("1.0")]
    public class DownloadsController(Lazy<ILogger<DownloadsController>> logger, Lazy<IContentDeliveryService> contentDeliveryService)
        : ApiControllerBase<DownloadsController>(logger)
    {
        [HttpPost, Produces(typeof(ApiResponse<DownloadContentResponseViewModel>))]
        [Permission(policy: null)]
        public async Task<IActionResult<DownloadContentResponseViewModel>> Download([NotNull][FromBody] DownloadContentRequestViewModel request)
        {
            try
            {
                var result = await contentDeliveryService.Value.DownloadContentAsync(new DownloadContentRequestDto
                {
                    UserId = User.UserId(),
                    Id = request.Id.GetValueOrDefault(),
                    ContentType = request.ContentType!,
                    FileId = request.FileId,
                });

                return Ok<DownloadContentResponseViewModel>(new(result.Errors)
                {
                    Data = result.Data is null ? null : new()
                    {
                        Url = result.Data.Url,
                        Name = result.Data.Name,
                        Spent = result.Data.Spent,
                        PaidBy = result.Data.PaidBy,
                        Reason = result.Data.Reason,
                        CurrentSubscriptionId = result.Data.CurrentSubscriptionId,
                        CurrentPlanId = result.Data.CurrentPlanId,
                        CurrentPlanTitle = result.Data.CurrentPlanTitle,
                        UpgradeSuggestions = UpgradeSuggestionMapper.Map(result.Data.UpgradeSuggestions),
                        AvailableBillingIntervals = result.Data.AvailableBillingIntervals,
                    },
                });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return Ok<DownloadContentResponseViewModel>(new(new Error { Message = exc.Message }));
            }
        }

        /// <summary>Issues a short-lived link for a free file of a published past paper.</summary>
        [HttpPost("papers/{id:long}/files/{fileId:long}/free"), Produces(typeof(ApiResponse<DownloadContentResponseViewModel>))]
        [AllowAnonymous]
        public async Task<IActionResult<DownloadContentResponseViewModel>> DownloadFreePaperFile([FromRoute] long id, [FromRoute] long fileId)
        {
            Response.Headers.CacheControl = "private,no-store";
            try
            {
                var result = await contentDeliveryService.Value.DownloadFreePaperFileAsync(id, fileId);
                return Ok<DownloadContentResponseViewModel>(new(result.Errors)
                {
                    Data = result.Data is null ? null : new() { Url = result.Data.Url, Name = result.Data.Name, Spent = result.Data.Spent },
                });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return Ok<DownloadContentResponseViewModel>(new(new Error { Message = exc.Message }));
            }
        }

        /// <summary>Which of a past paper's files the caller already owns, so the paper page can mark them owned before a click. Per user, so never cached; the paper's public data comes from the cached
        /// <c>Search/papers/{id}</c> instead.</summary>
        [HttpGet("papers/{id:long}/owned"), Produces(typeof(ApiResponse<PaperOwnershipResponseViewModel>))]
        [Permission(policy: null)]
        public async Task<IActionResult<PaperOwnershipResponseViewModel>> GetPaperOwnership([FromRoute] long id)
        {
            try
            {
                Response.Headers.CacheControl = "private,no-store";
                var result = await contentDeliveryService.Value.GetPaperOwnershipAsync(User.UserId(), id);

                return Ok<PaperOwnershipResponseViewModel>(new(result.Errors)
                {
                    Data = result.Data is null ? null : new()
                    {
                        FileIds = result.Data.FileIds,
                    },
                });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return Ok<PaperOwnershipResponseViewModel>(new(new Error { Message = exc.Message }));
            }
        }
    }
}
