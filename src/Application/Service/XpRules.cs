namespace GamaEdtech.Application.Service
{
    using System;

    using GamaEdtech.Domain.Enumeration;

    /// <summary>
    /// The pure rules of XP and the leaderboard: the week, which transactions earn XP, levels, weekly groups, the badge zone and
    /// the names shown for people who keep their profile private. Tested in <c>XpRulesTests</c>. See
    /// docs/business/leaderboard.md.
    /// </summary>
    public static class XpRules
    {
        /// <summary>Seats in a weekly group.</summary>
        public const int GroupSize = 30;

        /// <summary>The most places in a group's badge zone.</summary>
        public const int MaxZone = 5;

        /// <summary>Ranks listed by number on the Everyone board; further down, a percentile.</summary>
        public const int TopListSize = 100;

        /// <summary>People shown above and below the caller when they are past the top of the list.</summary>
        public const int Neighbours = 5;

        /// <summary>Weeks in the "you vs you" history.</summary>
        public const int HistoryWeeks = 8;

        /// <summary>Extra XP for an online exam that beats the student's best score on that exam so far.</summary>
        public const int BeatYourBestBonus = 15;

        /// <summary>Extra XP for getting a practice question right that the player had got wrong before.</summary>
        public const int FixMistakeBonus = 5;

        /// <summary>Active members a school needs to be ranked on the Schools board (an average of one or two says little).</summary>
        public const int MinActiveSchoolMembers = 3;

        private static readonly string[] Adjectives = ["Curious", "Brave", "Clever", "Swift", "Bright", "Calm", "Bold", "Witty", "Keen", "Lucky", "Sunny", "Mighty"];

        // The frontend draws each animal; a new one needs its drawing there first.
        private static readonly string[] Animals = ["panda", "fox", "owl", "tiger", "koala", "octopus", "dolphin", "unicorn", "penguin", "lion", "rabbit", "turtle"];

        private static readonly string[] GroupNames = ["Comet", "Nova", "Orbit", "Nebula", "Quasar", "Pulsar", "Galaxy", "Meteor", "Aurora", "Zenith", "Eclipse", "Photon"];

        private static readonly string[] LevelTitles = ["Newcomer", "Newcomer", "Explorer", "Explorer", "Achiever", "Achiever", "Achiever", "Scholar", "Scholar", "Scholar", "Scholar", "Mentor", "Mentor", "Mentor", "Mentor", "Expert", "Expert", "Expert", "Expert", "Expert"];

        /// <summary>The Monday (UTC) of the week <paramref name="now"/> falls in.</summary>
        public static DateOnly WeekStart(DateTimeOffset now)
        {
            var day = DateOnly.FromDateTime(now.UtcDateTime);
            return day.AddDays(-(((int)day.DayOfWeek + 6) % 7));
        }

        /// <summary>When the week starting <paramref name="weekStart"/> ends (the next Monday 00:00 UTC).</summary>
        public static DateTimeOffset WeekEnd(DateOnly weekStart) => new(weekStart.AddDays(7).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

        /// <summary>
        /// The XP a points transaction carries: earned points count as XP of their source, a reversed contribution takes its XP
        /// back. Spending, refunds, top-ups and admin adjustments carry none (XP is only ever earned). Null = no XP.
        /// </summary>
        public static (XpSource Source, int Sign)? ForTransaction(TransactionType type, bool isDebit) => type switch
        {
            _ when type == TransactionType.DeleteContribution => isDebit ? (XpSource.Contributions, -1) : null,
            _ when isDebit => null,
            _ when type == TransactionType.SuccessfulContribution => (XpSource.Contributions, 1),
            _ when type == TransactionType.CorrectExamSubmission => (XpSource.Exams, 1),
            _ when type == TransactionType.CorrectTestTimeSubmission => (XpSource.Exams, 1),
            _ when type == TransactionType.EasterEgg => (XpSource.Other, 1),
            _ => null,
        };

        /// <summary>Level n starts at 50·n·(n−1) XP: 0, 100, 300, 600, 1,000, ... (the same curve as the practice game).</summary>
        public static int LevelOf(long xp)
        {
            if (xp <= 0)
            {
                return 1;
            }

            var level = (int)Math.Floor((1 + Math.Sqrt(1 + (xp / 12.5))) / 2);

            // Guard the floating point at the exact boundaries.
            while (LevelStart(level + 1) <= xp)
            {
                level++;
            }

            while (level > 1 && LevelStart(level) > xp)
            {
                level--;
            }

            return level;
        }

        public static long LevelStart(int level) => 50L * level * (level - 1);

        public static string LevelTitle(int level) => level <= LevelTitles.Length ? LevelTitles[Math.Max(level, 1) - 1] : "Legend";

        /// <summary>
        /// The activity band a student joins a group in, from last week's XP: like plays like, when there are enough players
        /// for more than one group.
        /// </summary>
        public static byte Band(int lastWeekXp) => lastWeekXp switch
        {
            <= 0 => 0,
            < 200 => 1,
            < 600 => 2,
            < 1500 => 3,
            _ => 4,
        };

        /// <summary>Places that earn the badge: up to 5, never more than half the group, none for a group of one.</summary>
        public static int ZoneSize(int members) => members < 2 ? 0 : Math.Min(MaxZone, members / 2);

        /// <summary>"Top x%" for a rank among <paramref name="total"/>: at least 1, null without anyone ranked.</summary>
        public static int? Percentile(int rank, int total) => total <= 0 || rank <= 0 ? null : Math.Clamp((int)Math.Ceiling(rank * 100.0 / total), 1, 100);

        public static string GroupName(long groupId) => GroupNames[(int)(groupId % GroupNames.Length)];

        /// <summary>
        /// The name shown for someone whose profile is private: an adjective, an animal and a number, stable for the user but
        /// not their id (so it can't be used to look them up).
        /// </summary>
        public static string Alias(long userId)
        {
            var hash = Mix(userId);
            var animal = Animals[(int)((hash >> 8) % (ulong)Animals.Length)];
            return $"{Adjectives[(int)(hash % (ulong)Adjectives.Length)]} {char.ToUpperInvariant(animal[0])}{animal[1..]} {((hash >> 16) % 900) + 100}";
        }

        /// <summary>Shown in place of someone who hid themselves from the boards (to everyone but themselves).</summary>
        public const string HiddenName = "Hidden learner";

        /// <summary>
        /// The name on a board: <see cref="HiddenName"/> for someone hidden (except to themselves), the @handle of a public
        /// profile, else the <see cref="Alias"/>. Never a real name.
        /// </summary>
        public static string ShownName(long userId, string? handle, bool isPublic, bool hidden, bool isMe) => (hidden && !isMe, isPublic && !string.IsNullOrWhiteSpace(handle)) switch
        {
            (true, _) => HiddenName,
            (false, true) => $"@{handle}",
            _ => Alias(userId),
        };

        /// <summary>The animal drawn for someone who shows no photo; matches the one in <see cref="Alias"/>.</summary>
        public static string Animal(long userId) => Animals[(int)((Mix(userId) >> 8) % (ulong)Animals.Length)];

        // A fixed integer mix (splitmix64): the same user always gets the same alias, and neighbouring ids look unrelated.
        private static ulong Mix(long value)
        {
            unchecked
            {
                var z = (ulong)value + 0x9E3779B97F4A7C15UL;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }
    }
}
