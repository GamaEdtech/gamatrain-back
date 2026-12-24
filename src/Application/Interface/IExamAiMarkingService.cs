namespace GamaEdtech.Application.Interface
{
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.Exam;

    /// <summary>
    /// AI marking of written exam answers for subscribers (docs/business/exams-and-content.md, "AI marking"): a result's written
    /// answers that have mark points are sent to the AI once, off the request, and marked against those points. Each answer the
    /// AI marks costs <c>AiMarkingGemsPerAnswer</c> gems of the AiMarking quota; a mark reused from the answer cache costs none;
    /// a failed one is refunded.
    /// Off unless <c>AiMarking:Enabled</c> is true.
    /// </summary>
    [Injectable]
    public interface IExamAiMarkingService
    {
        /// <summary>Whether <paramref name="userId"/> can have answers AI-marked now, and how many.</summary>
        Task<ResultData<ExamAiMarkingStatusDto>> GetStatusAsync(long userId);

        /// <summary>The questions of exam <paramref name="examId"/> the AI can mark (written, answered online, with mark points),
        /// for the submit box's price: their answered count x the price per answer.</summary>
        Task<ResultData<IReadOnlyList<long>>> GetMarkableQuestionIdsAsync(long examId);

        /// <summary>Sends the written answers of the caller's own result <paramref name="attemptId"/> for AI marking (they show as
        /// "marking" until the job ends). Once per attempt, within 30 days of the submit; the student's own marks are kept as
        /// history. Refusals: disabled, noResult, accessDenied, tooLate, nothingToMark, noSubscription, noQuota.</summary>
        Task<ResultData<ExamAiMarkRequestResultDto>> RequestAsync(long userId, long attemptId);

        /// <summary>The background job: marks the attempt's answers waiting for the AI. Never throws; an answer it can't mark
        /// goes back to self-marking and its gems are refunded.</summary>
        Task MarkAsync(long attemptId);
    }
}
