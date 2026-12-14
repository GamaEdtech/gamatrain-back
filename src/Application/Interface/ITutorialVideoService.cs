namespace GamaEdtech.Application.Interface
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.Tutorial;

    using Microsoft.AspNetCore.Http;

    /// <summary>
    /// Tutorial videos: the bot's upload into private storage, the admin's review of the video and its YouTube fields, the
    /// upload to YouTube and later edits there. See docs/business/tutorials.md, "Videos".
    /// </summary>
    [Injectable]
    public interface ITutorialVideoService
    {
        Task<ResultData<TutorialVideoListDto>> GetListAsync([NotNull] TutorialVideoListRequestDto requestDto);

        /// <summary>One video with a short signed link to watch it.</summary>
        Task<ResultData<TutorialVideoDto>> GetAsync(long id);

        /// <summary>Stores the bot's video, waiting for review; answers its id.</summary>
        Task<ResultData<long>> CreateAsync(long userId, [NotNull] TutorialVideoCreateDto requestDto);

        /// <summary>Changes the YouTube fields; on a published video they are changed on YouTube first.</summary>
        Task<ResultData<bool>> UpdateAsync(long id, [NotNull] TutorialVideoEditDto requestDto);

        /// <summary>Saves the fields and approves the video for the upload job.</summary>
        Task<ResultData<bool>> ApproveAsync(long id, long reviewerUserId, [NotNull] TutorialVideoEditDto requestDto);

        Task<ResultData<bool>> RejectAsync(long id, long reviewerUserId, string? note);

        /// <summary>Queues a failed upload again (or one that stayed <c>Uploading</c> for hours).</summary>
        Task<ResultData<bool>> RetryAsync(long id);

        /// <summary>Replaces the cover; a published video's YouTube thumbnail is replaced first (nothing saved if YouTube refuses).</summary>
        Task<ResultData<bool>> SetThumbnailAsync(long id, [NotNull] IFormFile file);

        /// <summary>Deletes a video that isn't on YouTube, with its file.</summary>
        Task<ResultData<bool>> DeleteAsync(long id);

        /// <summary>The job: uploads approved videos to YouTube, within the daily limit. Does nothing until YouTube is set up.</summary>
        Task PublishApprovedAsync();
    }
}
