namespace GamaEdtech.Application.Service
{
    using System;

    /// <summary>
    /// When the "how was this exam?" step is shown between finishing an exam and its result. Skipping it is "not now", not
    /// "never": the next exam asks again, but someone who keeps skipping is asked less often. See
    /// docs/business/exams-and-content.md, "Review step before the result".
    /// </summary>
    internal static class ExamReviewPromptRules
    {
        /// <summary>This many skips in a row (since the user's last review) pause the step.</summary>
        public const int SkipsBeforePause = 3;

        /// <summary>How long the step stays paused after the latest of those skips; a skip after the pause starts a new one.</summary>
        public static readonly TimeSpan Pause = TimeSpan.FromDays(7);

        /// <summary>At most this many times a day (reviews and skips together, UTC day): several exams in a row aren't each interrupted.</summary>
        public const int MaxPerDay = 2;

        public const string NotParticipated = "notParticipated";
        public const string Reviewed = "reviewed";
        public const string Skipped = "skipped";
        public const string Paused = "paused";
        public const string DailyLimit = "dailyLimit";

        /// <summary>Why the step is not shown, or null to show it.</summary>
        /// <param name="finished">The user finished this exam (only a participant may review it).</param>
        /// <param name="reviewedThisExam">They already reviewed this exam.</param>
        /// <param name="skippedThisExam">They already skipped the step for this exam.</param>
        /// <param name="skipsInARow">Their skips since their last review (any exam).</param>
        /// <param name="lastSkip">Their latest skip (any exam), if any.</param>
        /// <param name="answeredToday">Reviews posted and skips made by them today (UTC).</param>
        /// <param name="now">The current time.</param>
        public static string? WhyNot(bool finished, bool reviewedThisExam, bool skippedThisExam, int skipsInARow, DateTimeOffset? lastSkip, int answeredToday, DateTimeOffset now)
        {
            var paused = skipsInARow >= SkipsBeforePause && lastSkip is { } last && now - last < Pause;
            return (finished, reviewedThisExam, skippedThisExam, paused, answeredToday >= MaxPerDay) switch
            {
                (false, _, _, _, _) => NotParticipated,
                (_, true, _, _, _) => Reviewed,
                (_, _, true, _, _) => Skipped,
                (_, _, _, true, _) => Paused,
                (_, _, _, _, true) => DailyLimit,
                _ => null,
            };
        }
    }
}
