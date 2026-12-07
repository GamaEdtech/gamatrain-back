namespace GamaEdtech.Application.Service
{
    using System.Globalization;
    using System.Text.RegularExpressions;

    using GamaEdtech.Data.Dto.Practice;
    using GamaEdtech.Domain.Enumeration;

    /// <summary>
    /// The practice game's pure rules: XP, levels, the daily goal and streak, badges, themes and when a reminder is due.
    /// No database; tested in <c>PracticeRulesTests</c>. See docs/business/practice-game.md.
    /// </summary>
    public static partial class PracticeRules
    {
        /// <summary>Questions in one round.</summary>
        public const int RoundSize = 10;

        /// <summary>Answers a round may hold from earlier mistakes.</summary>
        public const int MaxReviewPerRound = 3;

        /// <summary>The thinking time one answer can add to the daily goal: a student who left the tab open doesn't fill it.</summary>
        public const int MaxAnswerSeconds = 60;

        /// <summary>A question answered right is left out of new rounds for this long.</summary>
        public static readonly TimeSpan RecentCorrectWindow = TimeSpan.FromDays(14);

        /// <summary>A round can be answered for this long after it starts.</summary>
        public static readonly TimeSpan RoundLifetime = TimeSpan.FromHours(6);

        public const int GoalBonusXp = 50;

        public const int PerfectRoundBonusXp = 30;

        /// <summary>A perfect round needs at least this many answers.</summary>
        public const int PerfectRoundMinAnswers = 5;

        public const int MaxFreezes = 2;

        /// <summary>Local hour (player's time zone) the reminder goes out.</summary>
        public const int ReminderHour = 18;

        public static IReadOnlyList<int> GoalOptions { get; } = [5, 10, 15];

        /// <summary>XP for one answer: 10 for a right one, more for a combo, a harder or a fast answer; double for a boss
        /// question. A wrong answer earns 1 for trying.</summary>
        public static int AnswerXp(bool correct, int comboBefore, byte? level, bool boss, int seconds)
        {
            if (!correct)
            {
                return 1;
            }

            var xp = 10 + (Math.Min(Math.Max(comboBefore, 0), 5) * 2) + (Math.Clamp((level ?? 1) - 1, 0, 3) * 2) + (seconds is > 0 and <= 10 ? 3 : 0);
            return boss ? xp * 2 : xp;
        }

        /// <summary>Level n starts at 50·n·(n−1) XP: 0, 100, 300, 600, 1000, 1500…</summary>
        public static long LevelStart(int level) => 50L * level * (level - 1);

        public static int LevelOf(long xp)
        {
            var level = 1;
            while (LevelStart(level + 1) <= xp)
            {
                level++;
            }

            return level;
        }

        public static int ClampSeconds(int seconds) => Math.Clamp(seconds, 1, MaxAnswerSeconds);

        public static int NormalizeGoal(int? minutes) => minutes is { } m && GoalOptions.Contains(m) ? m : GoalOptions[0];

        /// <summary>The zone when the id is a known IANA (or Windows) zone; else null, meaning UTC.</summary>
        public static string? NormalizeTimeZone(string? id)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 64)
            {
                return null;
            }

            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id.Trim()).Id;
            }
            catch (Exception exc) when (exc is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                return null;
            }
        }

        public static DateTimeOffset LocalTime(DateTimeOffset utcNow, string? timeZone)
        {
            if (timeZone is null)
            {
                return utcNow.ToUniversalTime();
            }

            try
            {
                return TimeZoneInfo.ConvertTime(utcNow, TimeZoneInfo.FindSystemTimeZoneById(timeZone));
            }
            catch (Exception exc) when (exc is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                return utcNow.ToUniversalTime();
            }
        }

        public static DateOnly Today(DateTimeOffset utcNow, string? timeZone) => DateOnly.FromDateTime(LocalTime(utcNow, timeZone).DateTime);

        /// <summary>
        /// The streak as it stands on <paramref name="today"/>: alive while today or yesterday met the goal, or while the
        /// missed days since can still be covered by freezes; otherwise 0.
        /// </summary>
        public static int CurrentStreak(int streak, DateOnly? lastGoalDay, int freezes, DateOnly today)
        {
            if (streak <= 0 || lastGoalDay is not { } last)
            {
                return 0;
            }

            var missed = today.DayNumber - last.DayNumber - 1;
            return missed <= 0 || missed <= freezes ? streak : 0;
        }

        /// <summary>The streak after today's goal is met.</summary>
        public static StreakChange MeetGoal(int streak, DateOnly? lastGoalDay, int freezes, DateOnly today)
        {
            if (lastGoalDay == today)
            {
                return new(streak, freezes, 0, false);
            }

            var missed = lastGoalDay is { } last ? today.DayNumber - last.DayNumber - 1 : int.MaxValue;
            int next;
            var used = 0;
            if (streak > 0 && missed >= 0 && missed <= freezes)
            {
                used = missed;
                next = streak + 1;
            }
            else
            {
                next = 1;
            }

            var left = freezes - used;
            var earned = next % 7 == 0 && left < MaxFreezes;
            return new(next, earned ? left + 1 : left, used, earned);
        }

        /// <summary>A question too big for an answer block: a picture, a formula, long text or long options. Shown as a boss
        /// card and worth double. Must match the game's own rule.</summary>
        public static bool IsBoss(string? text, bool hasImage, IEnumerable<string?> options)
        {
            if (hasImage || HasFormula(text))
            {
                return true;
            }

            var plain = PlainText(text);
            return plain.Length > 140 || options.Any(t => HasFormula(t) || PlainText(t).Length > 40);
        }

        public static bool HasFormula(string? html) => !string.IsNullOrEmpty(html)
            && (html.Contains('$', StringComparison.Ordinal) || html.Contains("\\(", StringComparison.Ordinal) || html.Contains("<math", StringComparison.OrdinalIgnoreCase));

        /// <summary>HTML reduced to its text, spaces collapsed.</summary>
        public static string PlainText(string? html) => string.IsNullOrEmpty(html)
            ? string.Empty
            : Spaces().Replace(System.Net.WebUtility.HtmlDecode(Tags().Replace(html, " ")), " ").Trim();

        public static IReadOnlyList<Badge> Badges { get; } =
        [
            new("first-round", "First steps", "Finish your first round", t => t.Rounds >= 1),
            new("streak-3", "On fire", "Reach a 3-day streak", t => t.LongestStreak >= 3),
            new("streak-7", "Week warrior", "Reach a 7-day streak", t => t.LongestStreak >= 7),
            new("streak-30", "Unstoppable", "Reach a 30-day streak", t => t.LongestStreak >= 30),
            new("flawless", "Flawless", "Finish a round with every answer right", t => t.PerfectRounds >= 1),
            new("combo-10", "Combo master", "Get 10 answers right in a row", t => t.BestCombo >= 10),
            new("correct-100", "Sharp mind", "Answer 100 questions right", t => t.Correct >= 100),
            new("correct-1000", "Brainiac", "Answer 1,000 questions right", t => t.Correct >= 1000),
            new("level-5", "Rising star", "Reach level 5", t => t.Level >= 5),
            new("level-10", "Legend", "Reach level 10", t => t.Level >= 10),
        ];

        public static IReadOnlyList<PracticeBadgeDto> BadgesFor(PlayerStats stats) =>
            [.. Badges.Select(t => new PracticeBadgeDto { Code = t.Code, Name = t.Name, Description = t.Description, Earned = t.Earned(stats) })];

        /// <summary>Badges earned by <paramref name="after"/> that <paramref name="before"/> didn't have.</summary>
        public static IReadOnlyList<PracticeBadgeDto> NewBadges(PlayerStats before, PlayerStats after) =>
            [.. BadgesFor(after).Where(t => t.Earned && !Badges.First(b => b.Code == t.Code).Earned(before))];

        /// <summary>
        /// The themes. Ids are what a purchase records (<c>ContentPurchases.ContentId</c>): never reuse or renumber one.
        /// Free and earned themes cost nothing; premium ones are bought once, or come with any active plan.
        /// </summary>
        public static IReadOnlyList<Theme> Themes { get; } =
        [
            new(1, "meadow", "Meadow", ThemeKind.Free, null, null, 0),
            new(2, "ocean", "Ocean", ThemeKind.Level, 3, null, 0),
            new(3, "sunset", "Sunset Desert", ThemeKind.Streak, null, 7, 0),
            new(4, "snow", "Snow Peaks", ThemeKind.Level, 8, null, 0),
            new(5, "space", "Deep Space", ThemeKind.Premium, null, null, 300),
            new(6, "neon", "Neon City", ThemeKind.Premium, null, null, 300),
            new(7, "candy", "Candy Land", ThemeKind.Premium, null, null, 200),
        ];

        public static Theme? FindTheme(string? code) => Themes.FirstOrDefault(t => string.Equals(t.Code, code, StringComparison.OrdinalIgnoreCase));

        public static bool IsUnlocked([System.Diagnostics.CodeAnalysis.NotNull] Theme theme, int level, int longestStreak, bool owned, bool subscribed) => theme.Kind switch
        {
            ThemeKind.Free => true,
            ThemeKind.Level => level >= theme.RequiredLevel,
            ThemeKind.Streak => longestStreak >= theme.RequiredStreak,
            _ => owned || subscribed,
        };

        /// <summary>
        /// Which reminder is due today, if any: never once today's goal is met; a live streak gets "streak at risk"; a player
        /// seen in the last 3 days gets the daily goal; exactly 7 days away, one last "come back"; otherwise nothing.
        /// </summary>
        public static PracticeReminderKind? ReminderDue(DateOnly today, DateOnly? lastGoalDay, DateOnly? lastPlayedDay, int currentStreak)
        {
            if (lastPlayedDay is not { } played || lastGoalDay == today)
            {
                return null;
            }

            if (currentStreak > 0)
            {
                return PracticeReminderKind.StreakAtRisk;
            }

            var away = today.DayNumber - played.DayNumber;
            return away switch
            {
                >= 0 and <= 3 => PracticeReminderKind.DailyGoal,
                7 => PracticeReminderKind.ComeBack,
                _ => null,
            };
        }

        /// <summary>"Ana R." from a first and last name; "Player" when neither is set.</summary>
        public static string DisplayName(string? firstName, string? lastName)
        {
            var first = firstName?.Trim();
            var initial = string.IsNullOrEmpty(lastName?.Trim()) ? null : $"{char.ToUpper(lastName.Trim()[0], CultureInfo.InvariantCulture)}.";
            return string.IsNullOrEmpty(first) ? initial ?? "Player" : $"{first} {initial}".TrimEnd();
        }

        /// <summary>Monday of the week holding <paramref name="day"/>.</summary>
        public static DateOnly WeekStart(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

        public static int Percent(int part, int whole) => whole <= 0 ? 0 : (int)Math.Round(part * 100.0 / whole);

        [GeneratedRegex("<[^>]*>")]
        private static partial Regex Tags();

        [GeneratedRegex(@"\s+")]
        private static partial Regex Spaces();

        public sealed record StreakChange(int Streak, int Freezes, int FreezesUsed, bool FreezeEarned);

        public sealed record PlayerStats(int Rounds, int PerfectRounds, int Correct, int BestCombo, int LongestStreak, int Level);

        public sealed record Badge(string Code, string Name, string Description, Func<PlayerStats, bool> Earned);

        public sealed record Theme(int Id, string Code, string Name, ThemeKind Kind, int? RequiredLevel, int? RequiredStreak, long Price);

        public enum ThemeKind
        {
            Free,
            Level,
            Streak,
            Premium,
        }
    }
}
