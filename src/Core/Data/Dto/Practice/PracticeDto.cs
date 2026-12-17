namespace GamaEdtech.Data.Dto.Practice
{
    /// <summary>
    /// <c>GET practice/me</c>: the player's XP and level, streak, today's goal, the last 7 days, badges and settings.
    /// See docs/business/practice-game.md.
    /// </summary>
    public sealed class PracticeProfileDto
    {
        public long Xp { get; set; }

        public int Level { get; set; }

        /// <summary>XP where the current level starts.</summary>
        public long LevelXp { get; set; }

        /// <summary>XP where the next level starts.</summary>
        public long NextLevelXp { get; set; }

        /// <summary>The live streak in days: 0 once it is lost.</summary>
        public int Streak { get; set; }

        public int LongestStreak { get; set; }

        /// <summary>Streak freezes held (each covers one missed day).</summary>
        public int Freezes { get; set; }

        public PracticeTodayDto Today { get; set; } = new();

        /// <summary>The last 7 days, oldest first, today last.</summary>
        public IReadOnlyList<PracticeWeekDayDto> Week { get; set; } = [];

        public int Answered { get; set; }

        public int Correct { get; set; }

        public int Rounds { get; set; }

        public IReadOnlyList<PracticeBadgeDto> Badges { get; set; } = [];

        public string Theme { get; set; } = string.Empty;

        public int GoalMinutes { get; set; }

        public bool Reminders { get; set; }

        /// <summary>Whether the account has an email address the reminder could go to.</summary>
        public bool HasEmail { get; set; }

        public string? TimeZone { get; set; }

        /// <summary>The board, grade and subject last played; null before the first round.</summary>
        public PracticeSelectionDto? Selection { get; set; }
    }

    public sealed class PracticeTodayDto
    {
        /// <summary>Seconds played today toward the goal.</summary>
        public int Seconds { get; set; }

        public int GoalSeconds { get; set; }

        public bool GoalMet { get; set; }

        public int Answered { get; set; }

        public int Correct { get; set; }

        public int Xp { get; set; }
    }

    public sealed class PracticeWeekDayDto
    {
        public DateOnly Day { get; set; }

        public bool GoalMet { get; set; }

        public int Seconds { get; set; }
    }

    public sealed class PracticeBadgeDto
    {
        public string Code { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;

        public bool Earned { get; set; }
    }

    public sealed class PracticeSelectionDto
    {
        public int? BoardId { get; set; }

        public string? BoardTitle { get; set; }

        public int? QualificationId { get; set; }

        public string? QualificationTitle { get; set; }

        public int? SyllabusId { get; set; }

        public string? SyllabusTitle { get; set; }
    }

    /// <summary>One board, grade or subject the game can play, with how many questions it has.</summary>
    public sealed class PracticeCatalogItemDto
    {
        public int Id { get; set; }

        public string? Title { get; set; }

        public int Questions { get; set; }

        /// <summary>A board's logo or a syllabus's picture, when it has one.</summary>
        public string? Picture { get; set; }
    }

    public sealed class PracticeRoundRequestDto
    {
        public required long UserId { get; set; }

        public int? QualificationId { get; set; }

        public int? SyllabusId { get; set; }

        /// <summary>IANA time zone from the browser; ignored when not a known zone.</summary>
        public string? TimeZone { get; set; }
    }

    /// <summary><c>POST practice/rounds</c>: a new round's questions, without their answers.</summary>
    public sealed class PracticeRoundDto
    {
        public long RoundId { get; set; }

        public IReadOnlyList<PracticeQuestionDto> Questions { get; set; } = [];
    }

    public sealed class PracticeQuestionDto
    {
        public long Id { get; set; }

        public string? Title { get; set; }

        /// <summary>The question as stored (HTML, may hold $TeX$).</summary>
        public string? Text { get; set; }

        public string? Image { get; set; }

        public IReadOnlyList<PracticeOptionDto> Options { get; set; } = [];

        /// <summary>A long, pictured or formula question: shown as a boss card and worth double XP.</summary>
        public bool IsBoss { get; set; }

        /// <summary>One the player got wrong before, back for another try.</summary>
        public bool IsReview { get; set; }

        /// <summary>The question told as a mission, when it has a confirmed scenario and isn't a boss; otherwise null and
        /// the question plays as answer blocks.</summary>
        public PracticeScenarioDto? Scenario { get; set; }

        public string? SyllabusTitle { get; set; }
    }

    public sealed class PracticeOptionDto
    {
        /// <summary>1 to 4, the number sent back as the answer.</summary>
        public int Number { get; set; }

        public string? Text { get; set; }

        public string? Image { get; set; }
    }

    public sealed class PracticeAnswerRequestDto
    {
        public required long UserId { get; set; }

        public required long RoundId { get; set; }

        public required long QuestionId { get; set; }

        public required int Choice { get; set; }

        /// <summary>Thinking time the client measured; capped on the server.</summary>
        public int Seconds { get; set; }
    }

    /// <summary><c>POST practice/rounds/{id}/answers</c>: the verdict, the explanation and what the answer earned.</summary>
    public sealed class PracticeAnswerResultDto
    {
        public bool IsCorrect { get; set; }

        /// <summary>The question was already answered in this round: this is that first answer again, and its XP was
        /// counted then, not now.</summary>
        public bool Repeated { get; set; }

        public int CorrectChoice { get; set; }

        /// <summary>The worked answer (HTML), when the question has one.</summary>
        public string? Explanation { get; set; }

        public string? ExplanationImage { get; set; }

        /// <summary>XP for the answer itself.</summary>
        public int Xp { get; set; }

        /// <summary>Extra XP the answer unlocked: the daily goal bonus.</summary>
        public int BonusXp { get; set; }

        public int Combo { get; set; }

        /// <summary>Right this time after being wrong before: the XP includes the fixed-mistake bonus.</summary>
        public bool FixedMistake { get; set; }

        public long TotalXp { get; set; }

        public int Level { get; set; }

        public bool LeveledUp { get; set; }

        public PracticeTodayDto Today { get; set; } = new();

        /// <summary>This answer completed today's goal.</summary>
        public bool GoalJustMet { get; set; }

        public int Streak { get; set; }

        /// <summary>A streak freeze was earned (every 7 days of streak).</summary>
        public bool FreezeEarned { get; set; }

        /// <summary>Missed days a freeze covered when the goal was met.</summary>
        public int FreezesUsed { get; set; }
    }

    /// <summary><c>POST practice/rounds/{id}/finish</c>.</summary>
    public sealed class PracticeRoundSummaryDto
    {
        public int Questions { get; set; }

        public int Answered { get; set; }

        public int Correct { get; set; }

        public int Xp { get; set; }

        public int BestCombo { get; set; }

        public bool Perfect { get; set; }

        public int PerfectBonus { get; set; }

        public long TotalXp { get; set; }

        public int Level { get; set; }

        public IReadOnlyList<PracticeBadgeDto> NewBadges { get; set; } = [];
    }

    public sealed class PracticeThemeDto
    {
        public string Code { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        /// <summary>free, level, streak or premium.</summary>
        public string Kind { get; set; } = string.Empty;

        public int? RequiredLevel { get; set; }

        public int? RequiredStreak { get; set; }

        /// <summary>The price of a premium theme (plan quota first, then points).</summary>
        public long Price { get; set; }

        public bool Unlocked { get; set; }

        /// <summary>A premium theme bought by the player.</summary>
        public bool Owned { get; set; }

        /// <summary>A premium theme open to the player through their active plan.</summary>
        public bool IncludedInPlan { get; set; }

        public bool Equipped { get; set; }
    }

    public sealed class PracticeSettingsRequestDto
    {
        public required long UserId { get; set; }

        public bool? Reminders { get; set; }

        public int? GoalMinutes { get; set; }

        public string? TimeZone { get; set; }
    }

    public sealed class PracticeLeaderboardDto
    {
        /// <summary>Monday of the week ranked (UTC days).</summary>
        public DateOnly WeekStart { get; set; }

        public IReadOnlyList<PracticeLeaderboardEntryDto> Entries { get; set; } = [];

        /// <summary>The caller's rank this week; null before their first XP this week.</summary>
        public int? MyRank { get; set; }

        public int MyXp { get; set; }
    }

    public sealed class PracticeLeaderboardEntryDto
    {
        public int Rank { get; set; }

        /// <summary>The @handle of a public profile, else a stable alias; never a real name.</summary>
        public string Name { get; set; } = string.Empty;

        public int Xp { get; set; }

        public bool IsMe { get; set; }
    }

    /// <summary>What the reminder job did in one run.</summary>
    public sealed class PracticeReminderRunDto
    {
        public int Candidates { get; set; }

        public int Sent { get; set; }

        public int Failed { get; set; }
    }

    /// <summary>One reminder email as the job would build it (admin preview).</summary>
    public sealed class PracticeReminderEmailDto
    {
        public string? Kind { get; set; }

        public string Subject { get; set; } = string.Empty;

        public string Html { get; set; } = string.Empty;
    }

    public sealed class PracticeReminderStatusDto
    {
        /// <summary><c>PracticeReminders:Enabled</c>: whether this server may send at all.</summary>
        public bool EnabledOnServer { get; set; }

        public bool Paused { get; set; }
    }

    /// <summary>A question's mission, as the game plays it.</summary>
    public sealed class PracticeScenarioDto
    {
        public string Mission { get; set; } = string.Empty;

        public string Target { get; set; } = string.Empty;

        public string Item { get; set; } = string.Empty;

        public string? Success { get; set; }
    }

    /// <summary>A scenario as the review list shows it, with its question.</summary>
    public sealed class PracticeScenarioAdminDto
    {
        public long QuestionId { get; set; }

        public string? QuestionText { get; set; }

        public IReadOnlyList<string?> Options { get; set; } = [];

        public string? SyllabusTitle { get; set; }

        public string Status { get; set; } = string.Empty;

        public string Mission { get; set; } = string.Empty;

        public string Target { get; set; } = string.Empty;

        public string Item { get; set; } = string.Empty;

        /// <summary>A reviewer's rewrite comment, if any (the scenario still plays).</summary>
        public string? Feedback { get; set; }

        /// <summary>Low, Normal or High; set with <see cref="Feedback"/>.</summary>
        public string? FeedbackPriority { get; set; }

        public DateTimeOffset? FeedbackDate { get; set; }

        public string? Success { get; set; }

        public DateTimeOffset CreationDate { get; set; }
    }

    public sealed class PracticeScenarioListDto
    {
        public IReadOnlyList<PracticeScenarioAdminDto> Items { get; set; } = [];

        public int Total { get; set; }
    }

    /// <summary>A question that can get a scenario and has none: what a writer needs, never the answer.</summary>
    public sealed class PracticeScenarioCandidateDto
    {
        public long QuestionId { get; set; }

        public string? Text { get; set; }

        public IReadOnlyList<string?> Options { get; set; } = [];

        public string? SyllabusTitle { get; set; }
    }

    public sealed class PracticeScenarioSaveRequestDto
    {
        public required long UserId { get; set; }

        public required long QuestionId { get; set; }

        public string? Mission { get; set; }

        public string? Target { get; set; }

        public string? Item { get; set; }

        public string? Success { get; set; }

        /// <summary>Save as confirmed (played at once); false leaves it waiting for review.</summary>
        public bool Confirm { get; set; } = true;
    }
}
