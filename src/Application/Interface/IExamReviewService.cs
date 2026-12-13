namespace GamaEdtech.Application.Interface
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.ExamReview;

    /// <summary>
    /// Reviews of exams by the people who took them: a 1-5 rating and an optional comment, one per user and exam, public at once;
    /// an admin hides a bad one. See docs/business/exams-and-content.md, "Exam reviews".
    /// </summary>
    [Injectable]
    public interface IExamReviewService
    {
        /// <summary>The exam's rating summary and confirmed comments (newest first); with <paramref name="userId"/>, also their own
        /// review and whether they may write one.</summary>
        Task<ResultData<ExamReviewsDto>> GetReviewsAsync(long examId, long? userId, int page, int pageSize);

        /// <summary>Creates or changes the caller's review, public at once. Only for someone who finished the (public) exam:
        /// <c>notParticipated</c> otherwise. It can be changed for 30 minutes after it was posted (<c>editWindowClosed</c>
        /// after that); there is no delete. One an admin hid stays hidden. A fake or abusive comment (a keyboard
        /// mash by <see cref="Common.Security.JunkText"/>, else the AI's verdict) is dropped: the rating is saved as if no comment
        /// was given, and the answer says why (<c>CommentRemovedReason</c>, <c>CommentHint</c>).</summary>
        Task<ResultData<ExamReviewItemDto>> SaveReviewAsync([NotNull] SaveExamReviewRequestDto requestDto);

        /// <summary>Whether to ask <paramref name="userId"/> to review the exam they just finished, on the step between finishing
        /// it and its result: not when they can't review it, already did, already skipped this exam, skipped the step several
        /// times in a row lately, or were asked enough today (<see cref="ExamReviewPromptDto.Reason"/>).</summary>
        Task<ResultData<ExamReviewPromptDto>> GetPromptAsync(long examId, long userId);

        /// <summary>Records that <paramref name="userId"/> passed over the review step for this exam, so it isn't asked again
        /// for it and their run of skips counts. Only for someone who finished the exam (<c>notParticipated</c>); a second
        /// skip, or a skip after reviewing, changes nothing.</summary>
        Task<ResultData<bool>> SkipPromptAsync(long examId, long userId);

        Task<ResultData<ExamReviewAdminListDto>> GetAdminReviewsAsync([NotNull] ExamReviewAdminListRequestDto requestDto);

        /// <summary>Shows (confirm) or hides a review (an admin's moderation); hiding keeps its note for the author.</summary>
        Task<ResultData<bool>> ModerateAsync(long id, bool confirm, string? rejectionComment);

        /// <summary>An admin's change to a review's comment (empty removes it; the rating and status stay), behind the caller's
        /// step-up authenticator code. Points follow the comment, as for its author's own edit.</summary>
        Task<ResultData<bool>> EditCommentAsync(long id, string? comment, long adminUserId, string? twoFactorCode);
    }
}
