namespace GamaEdtech.Data.Dto.Practice
{
    /// <summary>
    /// <c>GET admin/practice/stats</c>: who plays the practice game and how. Days are the players' own days (as stored),
    /// the period is the last <see cref="Days"/> of them. See docs/business/practice-game.md, "Admin statistics".
    /// </summary>
    public sealed class PracticeStatsDto
    {
        public int Days { get; set; }

        public PracticeStatsTotalsDto Totals { get; set; } = new();

        /// <summary>One row per day of the period, oldest first.</summary>
        public IReadOnlyList<PracticeStatsDayDto> Daily { get; set; } = [];

        /// <summary>Players by their live streak.</summary>
        public IReadOnlyList<PracticeStatsBucketDto> Streaks { get; set; } = [];

        public PracticeStatsRetentionDto Retention { get; set; } = new();

        public IReadOnlyList<PracticeStatsThemeDto> Themes { get; set; } = [];

        /// <summary>The most played subjects in the period.</summary>
        public IReadOnlyList<PracticeStatsSyllabusDto> Subjects { get; set; } = [];

        /// <summary>Questions most often answered wrong in the period (at least 5 answers): for the content team.</summary>
        public IReadOnlyList<PracticeStatsQuestionDto> HardestQuestions { get; set; } = [];

        public PracticeReminderStatusDto Reminders { get; set; } = new();
    }

    public sealed class PracticeStatsTotalsDto
    {
        /// <summary>Everyone who ever played a round.</summary>
        public int Players { get; set; }

        public int NewPlayers { get; set; }

        public int ActiveToday { get; set; }

        public int Active7Days { get; set; }

        public int Active30Days { get; set; }

        public int Rounds { get; set; }

        public int Answers { get; set; }

        /// <summary>Right answers, percent of answers in the period.</summary>
        public int Accuracy { get; set; }

        /// <summary>Active days that reached the daily goal, percent.</summary>
        public int GoalRate { get; set; }

        /// <summary>Average minutes played per active player-day.</summary>
        public double MinutesPerDay { get; set; }

        /// <summary>Players with the reminder email on.</summary>
        public int RemindersOn { get; set; }

        public int RemindersSent { get; set; }

        /// <summary>Reminders followed by play on the same day, percent of reminders sent.</summary>
        public int ReminderReturnRate { get; set; }

        public int ThemePurchases { get; set; }
    }

    public sealed class PracticeStatsDayDto
    {
        public DateOnly Day { get; set; }

        public int Active { get; set; }

        public int NewPlayers { get; set; }

        public int Answers { get; set; }

        public int Correct { get; set; }

        public int GoalMet { get; set; }

        public int Minutes { get; set; }

        public int Reminders { get; set; }
    }

    public sealed class PracticeStatsBucketDto
    {
        public string Label { get; set; } = string.Empty;

        public int Players { get; set; }
    }

    /// <summary>Of the players whose first day falls in the period (and is old enough), how many came back.</summary>
    public sealed class PracticeStatsRetentionDto
    {
        public int Cohort1Day { get; set; }

        /// <summary>Percent who played again the next day.</summary>
        public int Day1 { get; set; }

        public int Cohort7Day { get; set; }

        /// <summary>Percent who played on day 7 after their first.</summary>
        public int Day7 { get; set; }
    }

    public sealed class PracticeStatsThemeDto
    {
        public string Code { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public int Purchases { get; set; }

        public int Equipped { get; set; }
    }

    public sealed class PracticeStatsSyllabusDto
    {
        public int SyllabusId { get; set; }

        public string? Title { get; set; }

        public int Answers { get; set; }

        public int Players { get; set; }

        public int Accuracy { get; set; }
    }

    public sealed class PracticeStatsQuestionDto
    {
        public long QuestionId { get; set; }

        public string? Code { get; set; }

        public string? SyllabusTitle { get; set; }

        /// <summary>The question's start as plain text.</summary>
        public string? Text { get; set; }

        public int Answers { get; set; }

        public int Accuracy { get; set; }
    }
}
