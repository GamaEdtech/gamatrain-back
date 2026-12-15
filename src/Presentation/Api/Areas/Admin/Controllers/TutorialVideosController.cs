namespace GamaEdtech.Presentation.Api.Areas.Admin.Controllers
{
    using System.Diagnostics.CodeAnalysis;

    using Asp.Versioning;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Data.Enumeration;
    using GamaEdtech.Common.Identity;
    using GamaEdtech.Data.Dto.Tutorial;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Presentation.ViewModel.Tutorial;

    using Microsoft.AspNetCore.Mvc;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// Tutorial videos: the video bot uploads one (private storage), an admin watches it, reviews and edits its YouTube
    /// title, description, tags and settings, then approves or rejects it; the <c>PublishTutorialVideos</c> job uploads an
    /// approved one to YouTube and the tutorial page embeds it. See docs/business/tutorials.md, "Videos".
    /// </summary>
    [Common.DataAnnotation.Area(nameof(Admin), "Admin")]
    [Route("api/v{version:apiVersion}/[area]/[controller]")]
    [ApiVersion("1.0")]
    [Permission(Roles = [nameof(Role.Admin)])]
    [DelegablePermission]
    public class TutorialVideosController(Lazy<ILogger<TutorialVideosController>> logger, Lazy<ITutorialVideoService> tutorialVideoService)
        : ApiControllerBase<TutorialVideosController>(logger)
    {
        // The largest video and cover plus room for the form around them.
        private const long MaxUploadRequestBytes = TutorialVideoService.MaxFileBytes + TutorialVideoService.MaxThumbnailBytes + (1024L * 1024);

        /// <summary>Videos, newest first: <c>status</c>, <c>privacy</c> (names or values), <c>tutorialId</c>, <c>page</c>,
        /// <c>pageSize</c> (max 100).</summary>
        [HttpGet(""), Produces<ApiResponse<TutorialVideoListResponseViewModel>>()]
        public Task<IActionResult<TutorialVideoListResponseViewModel>> GetVideos([FromQuery] string? status, [FromQuery] string? privacy,
            [FromQuery] long? tutorialId, [FromQuery] int page = 1, [FromQuery] int pageSize = 20) =>
            AnswerAsync(async () =>
            {
                TutorialVideoStatus? statusFilter = null;
                if (!string.IsNullOrEmpty(status) && !status.TryGetFromNameOrValue<TutorialVideoStatus, byte>(out statusFilter))
                {
                    return new ResultData<TutorialVideoListResponseViewModel>(OperationResult.NotValid) { Errors = [new() { Message = "Unknown status.", Reference = "status" }] };
                }

                VideoPrivacy? privacyFilter = null;
                if (!string.IsNullOrEmpty(privacy) && !privacy.TryGetFromNameOrValue<VideoPrivacy, byte>(out privacyFilter))
                {
                    return new ResultData<TutorialVideoListResponseViewModel>(OperationResult.NotValid) { Errors = [new() { Message = "Unknown privacy.", Reference = "privacy" }] };
                }

                var result = await tutorialVideoService.Value.GetListAsync(new()
                {
                    Status = statusFilter,
                    Privacy = privacyFilter,
                    TutorialId = tutorialId,
                    Page = page,
                    PageSize = pageSize,
                });
                return new ResultData<TutorialVideoListResponseViewModel>(result.OperationResult)
                {
                    Errors = result.Errors,
                    Data = result.Data is null ? null : new() { Total = result.Data.Total, Items = [.. result.Data.Items.Select(ToViewModel)] },
                };
            });

        /// <summary>One video with a short signed <c>previewUrl</c> to watch it (while its file is stored).</summary>
        [HttpGet("{id:long}"), Produces<ApiResponse<TutorialVideoResponseViewModel>>()]
        public Task<IActionResult<TutorialVideoResponseViewModel>> GetVideo([FromRoute] long id) =>
            AnswerAsync(async () =>
            {
                var result = await tutorialVideoService.Value.GetAsync(id);
                return new ResultData<TutorialVideoResponseViewModel>(result.OperationResult)
                {
                    Errors = result.Errors,
                    Data = result.Data is null ? null : ToViewModel(result.Data),
                };
            });

        /// <summary>The video bot's upload (multipart form, MP4 up to 300 MB): waits for review; answers its id. A part of a
        /// series also sends <c>partNumber</c>, <c>partCount</c>, <c>partTitle</c> and <c>afterHeading</c>.</summary>
        [HttpPost(""), Produces<ApiResponse<long>>()]
        [RequestSizeLimit(MaxUploadRequestBytes)]
        [RequestFormLimits(MultipartBodyLengthLimit = MaxUploadRequestBytes)]
        public Task<IActionResult<long>> CreateVideo([NotNull, FromForm] TutorialVideoCreateRequestViewModel request) =>
            AnswerAsync(() => tutorialVideoService.Value.CreateAsync(User.UserId(), new()
            {
                TutorialId = request.TutorialId.GetValueOrDefault(),
                File = request.File!,
                Thumbnail = request.Thumbnail,
                DurationSeconds = request.DurationSeconds.GetValueOrDefault(),
                Part = request.PartNumber is null && request.PartCount is null && request.PartTitle is null ? null : new()
                {
                    Number = request.PartNumber.GetValueOrDefault(),
                    Count = request.PartCount.GetValueOrDefault(),
                    Title = request.PartTitle,
                    AfterHeading = request.AfterHeading,
                },
                Metadata = new()
                {
                    Title = request.Title,
                    Description = request.Description,
                    Tags = request.Tags?.Split(['\n', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                    Language = request.Language,
                },
            }));

        /// <summary>Changes the YouTube fields; a published video is changed on YouTube too (nothing is saved if YouTube refuses).</summary>
        [HttpPut("{id:long}"), Produces<ApiResponse<bool>>()]
        public Task<IActionResult<bool>> UpdateVideo([FromRoute] long id, [NotNull, FromBody] TutorialVideoEditRequestViewModel request) =>
            AnswerAsync(() => tutorialVideoService.Value.UpdateAsync(id, ToDto(request)));

        /// <summary>Replaces the cover (multipart form, JPEG or PNG up to 2 MB); a published video's YouTube thumbnail is
        /// replaced too (nothing is saved if YouTube refuses).</summary>
        [HttpPut("{id:long}/thumbnail"), Produces<ApiResponse<bool>>()]
        [RequestSizeLimit(TutorialVideoService.MaxThumbnailBytes + (64L * 1024))]
        public Task<IActionResult<bool>> UpdateThumbnail([FromRoute] long id, [NotNull, FromForm] TutorialVideoThumbnailRequestViewModel request) =>
            AnswerAsync(() => tutorialVideoService.Value.SetThumbnailAsync(id, request.File!));

        /// <summary>Saves the fields sent and approves the video; the job uploads it to YouTube within minutes.</summary>
        [HttpPut("{id:long}/approve"), Produces<ApiResponse<bool>>()]
        public Task<IActionResult<bool>> ApproveVideo([FromRoute] long id, [NotNull, FromBody] TutorialVideoEditRequestViewModel request) =>
            AnswerAsync(() => tutorialVideoService.Value.ApproveAsync(id, User.UserId(), ToDto(request)));

        [HttpPut("{id:long}/reject"), Produces<ApiResponse<bool>>()]
        public Task<IActionResult<bool>> RejectVideo([FromRoute] long id, [NotNull, FromBody] TutorialVideoRejectRequestViewModel request) =>
            AnswerAsync(() => tutorialVideoService.Value.RejectAsync(id, User.UserId(), request.Note));

        /// <summary>Queues a failed upload again.</summary>
        [HttpPut("{id:long}/retry"), Produces<ApiResponse<bool>>()]
        public Task<IActionResult<bool>> RetryVideo([FromRoute] long id) =>
            AnswerAsync(() => tutorialVideoService.Value.RetryAsync(id));

        /// <summary>Deletes a video that isn't on YouTube, with its file.</summary>
        [HttpDelete("{id:long}"), Produces<ApiResponse<bool>>()]
        public Task<IActionResult<bool>> DeleteVideo([FromRoute] long id) =>
            AnswerAsync(() => tutorialVideoService.Value.DeleteAsync(id));

        private static TutorialVideoEditDto ToDto(TutorialVideoEditRequestViewModel request) => new()
        {
            Title = request.Title,
            Description = request.Description,
            Tags = request.Tags,
            CategoryId = request.CategoryId,
            Privacy = request.Privacy,
            MadeForKids = request.MadeForKids,
            Language = request.Language,
        };

        private static TutorialVideoResponseViewModel ToViewModel(TutorialVideoDto t) => new()
        {
            Id = t.Id,
            TutorialId = t.TutorialId,
            TutorialTitle = t.TutorialTitle,
            TutorialUrl = t.TutorialUrl,
            TutorialStatus = t.TutorialStatus,
            Status = t.Status,
            Title = t.Title,
            Description = t.Description,
            Tags = t.Tags,
            CategoryId = t.CategoryId,
            Privacy = t.Privacy,
            MadeForKids = t.MadeForKids,
            Language = t.Language,
            DurationSeconds = t.DurationSeconds,
            Part = t.Part is null ? null : new()
            {
                Number = t.Part.Number,
                Count = t.Part.Count,
                Title = t.Part.Title,
                AfterHeading = t.Part.AfterHeading,
                PlaylistUrl = t.Part.PlaylistUrl,
                InPlaylist = t.Part.InPlaylist,
            },
            FileSize = t.FileSize,
            ReviewNote = t.ReviewNote,
            YouTubeVideoId = t.YouTubeVideoId,
            YouTubeUrl = t.YouTubeUrl,
            PublishError = t.PublishError,
            CreationDate = t.CreationDate,
            ReviewDate = t.ReviewDate,
            PublishDate = t.PublishDate,
            PreviewUrl = t.PreviewUrl,
            ThumbnailUrl = t.ThumbnailUrl,
            ThumbnailError = t.ThumbnailError,
            InPlaylist = t.InPlaylist,
            PlaylistError = t.PlaylistError,
        };

        private async Task<IActionResult<T>> AnswerAsync<T>(Func<Task<ResultData<T>>> call)
        {
            try
            {
                var result = await call();
                return Ok<T>(new(result.Errors) { Data = result.Data });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return Ok<T>(new(new Error { Message = exc.Message }));
            }
        }
    }
}
