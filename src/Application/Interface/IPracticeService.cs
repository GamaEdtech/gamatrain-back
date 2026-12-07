namespace GamaEdtech.Application.Interface
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.Practice;
    using GamaEdtech.Domain.Enumeration;

    /// <summary>
    /// The practice game: rounds of published four-choice questions from the question bank, answers checked here, XP,
    /// levels, a daily goal with a streak, badges, themes, a weekly leaderboard, an opt-in reminder email and the admin's
    /// numbers. See docs/business/practice-game.md.
    /// </summary>
    [Injectable]
    public interface IPracticeService
    {
        /// <summary>The player's profile; a user who never played gets an empty one (nothing is saved).</summary>
        Task<ResultData<PracticeProfileDto>> GetProfileAsync(long userId);

        /// <summary>
        /// What can be played, always on the GAMA board (the master board): its grades without an argument, a grade's
        /// subjects with <paramref name="qualificationId"/>. Only items with playable questions, with their count.
        /// </summary>
        Task<ResultData<IReadOnlyList<PracticeCatalogItemDto>>> GetCatalogAsync(int? qualificationId);

        /// <summary>Starts a round: up to <c>PracticeRules.RoundSize</c> questions, some from the player's earlier mistakes,
        /// without their answers. Makes the player's profile on their first round.</summary>
        Task<ResultData<PracticeRoundDto>> StartRoundAsync([NotNull] PracticeRoundRequestDto requestDto);

        /// <summary>Checks one answer of a round (once per question), and books its XP, goal time and streak.</summary>
        Task<ResultData<PracticeAnswerResultDto>> AnswerAsync([NotNull] PracticeAnswerRequestDto requestDto);

        /// <summary>Ends a round: the perfect-round bonus and any badge it earned. Finishing twice changes nothing.</summary>
        Task<ResultData<PracticeRoundSummaryDto>> FinishRoundAsync(long userId, long roundId);

        Task<ResultData<IReadOnlyList<PracticeThemeDto>>> GetThemesAsync(long userId);

        /// <summary>Buys a premium theme once (plan quota first, then points), through the pay-once purchases.</summary>
        Task<ResultData<PracticeThemeDto>> PurchaseThemeAsync(long userId, [NotNull] string code);

        /// <summary>Wears a theme the player has unlocked.</summary>
        Task<ResultData<bool>> EquipThemeAsync(long userId, [NotNull] string code);

        /// <summary>The reminder email, the daily goal and the time zone. Unset values are left as they are.</summary>
        Task<ResultData<PracticeProfileDto>> UpdateSettingsAsync([NotNull] PracticeSettingsRequestDto requestDto);

        /// <summary>This week's top players by XP (UTC week), first name and last initial only.</summary>
        Task<ResultData<PracticeLeaderboardDto>> GetLeaderboardAsync(long userId);

        /// <summary>The one-click link in every reminder: turns the reminder off. The token is the credential.</summary>
        Task<ResultData<bool>> UnsubscribeAsync(long userId, [NotNull] string token);

        /// <summary>
        /// The hourly job: emails each player who asked for it, at 18:00 their time, when a reminder is due. Does nothing
        /// unless <c>PracticeReminders:Enabled</c> is true and an admin hasn't paused it; one email per player and day.
        /// </summary>
        Task<ResultData<PracticeReminderRunDto>> SendRemindersAsync();

        /// <summary>The reminder a player would get today, built as the job would; sends nothing.</summary>
        Task<ResultData<PracticeReminderEmailDto>> PreviewReminderAsync(long userId);

        Task<ResultData<PracticeReminderStatusDto>> GetReminderStatusAsync();

        Task<ResultData<bool>> SetRemindersPausedAsync(bool paused);

        /// <summary>The admin's numbers for the last <paramref name="days"/> days (7 to 90).</summary>
        Task<ResultData<PracticeStatsDto>> GetStatsAsync(int days);

        /// <summary>Scenarios for review, newest first, optionally by status and subject; with <paramref name="feedback"/>, the
        /// rewrite queue (commented ones, highest priority first).</summary>
        Task<ResultData<PracticeScenarioListDto>> GetScenariosAsync(Status? status, int? syllabusId, bool feedback, int page, int size);

        /// <summary>GAMA-board questions that could get a scenario and have none (never a boss), for a writer.</summary>
        Task<ResultData<IReadOnlyList<PracticeScenarioCandidateDto>>> GetScenarioCandidatesAsync(int? syllabusId, long? afterId, int take);

        /// <summary>Creates or rewrites a question's scenario; it waits for review unless <c>Confirm</c> is set.</summary>
        Task<ResultData<bool>> SaveScenarioAsync(PracticeScenarioSaveRequestDto requestDto);

        /// <summary>Confirms (played from the next round) or rejects a scenario.</summary>
        Task<ResultData<bool>> ReviewScenarioAsync(long questionId, bool approve, long userId);

        /// <summary>Sets (or, with an empty comment, clears) a rewrite comment; the scenario keeps its status.</summary>
        Task<ResultData<bool>> CommentScenarioAsync(long questionId, string? comment, PracticeScenarioPriority priority, long userId);

        Task<ResultData<bool>> DeleteScenarioAsync(long questionId);
    }
}
