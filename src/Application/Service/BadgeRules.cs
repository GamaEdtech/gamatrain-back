namespace GamaEdtech.Application.Service
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    /// <summary>What a user has done, as the badges count it. Built by <c>BadgeService</c> from stored data only.</summary>
    /// <param name="SchoolHelps">Approved school contributions: details, reviews, photos, issue reports.</param>
    /// <param name="Exams">Online exams finished.</param>
    /// <param name="Helps">Published post comments and exam question reviews.</param>
    /// <param name="Created">Published posts and past papers.</param>
    /// <param name="LongestStreak">The practice game's longest daily streak.</param>
    /// <param name="TopZoneWeeks">Weeks finished in a group's badge zone.</param>
    /// <param name="GroupWins">Weeks finished first of a group.</param>
    public sealed record BadgeCounters(int SchoolHelps, int Exams, int Helps, int Created, int LongestStreak, int TopZoneWeeks, int GroupWins);

    /// <summary>One badge: a family (the six on the dashboard) in one of three tiers, earned at <see cref="Goal"/>.</summary>
    public sealed record BadgeDefinition(string Code, string Family, string FamilyName, int Tier, int Goal, string Unit);

    /// <summary>A badge against the user's counters.</summary>
    public sealed record BadgeProgress(BadgeDefinition Badge, int Value, bool Earned);

    /// <summary>
    /// The badge catalog: six families of three tiers (bronze, silver, gold). A badge is earned once its counter reaches the
    /// goal and is then kept (<c>UserBadges</c>), even if the counter later drops. Codes are stored: never rename one. See
    /// docs/business/leaderboard.md, "Badges".
    /// </summary>
    public static class BadgeRules
    {
        public const string SchoolGuide = "school-guide";
        public const string ExamGeek = "exam-geek";
        public const string ForumHelper = "forum-helper";
        public const string ContentCreator = "content-creator";
        public const string QuizMaster = "quiz-master";
        public const string TopScorer = "top-scorer";

        public static IReadOnlyList<BadgeDefinition> Catalog { get; } =
        [
            .. Family(SchoolGuide, "School Guide", "reviews or photos", 1, 5, 20),
            .. Family(ExamGeek, "Exam Geek", "exams", 1, 10, 50),
            .. Family(ForumHelper, "Forum Helper", "comments or reviews", 5, 25, 100),
            .. Family(ContentCreator, "Content Creator", "posts or papers", 1, 10, 50),
            .. Family(QuizMaster, "Quiz Master", "day streak", 3, 7, 30),

            // Top Scorer counts different things per tier: a badge-zone finish, a group win, five badge-zone finishes.
            new($"{TopScorer}-1", TopScorer, "Top Scorer", 1, 1, "top-5 finish"),
            new($"{TopScorer}-2", TopScorer, "Top Scorer", 2, 1, "group win"),
            new($"{TopScorer}-3", TopScorer, "Top Scorer", 3, 5, "top-5 finishes"),
        ];

        public static string TierName(int tier) => tier switch
        {
            1 => "Bronze",
            2 => "Silver",
            _ => "Gold",
        };

        /// <summary>"Exam Geek · Silver".</summary>
        public static string Label(BadgeDefinition badge)
        {
            ArgumentNullException.ThrowIfNull(badge);
            return $"{badge.FamilyName} · {TierName(badge.Tier)}";
        }

        public static BadgeDefinition? Find(string code) => Catalog.FirstOrDefault(t => t.Code == code);

        public static int Value(BadgeDefinition badge, BadgeCounters counters)
        {
            ArgumentNullException.ThrowIfNull(badge);
            ArgumentNullException.ThrowIfNull(counters);
            return badge.Family switch
            {
                SchoolGuide => counters.SchoolHelps,
                ExamGeek => counters.Exams,
                ForumHelper => counters.Helps,
                ContentCreator => counters.Created,
                QuizMaster => counters.LongestStreak,
                TopScorer => badge.Tier == 2 ? counters.GroupWins : counters.TopZoneWeeks,
                _ => 0,
            };
        }

        public static IReadOnlyList<BadgeProgress> Evaluate(BadgeCounters counters) =>
            [.. Catalog.Select(t => { var value = Value(t, counters); return new BadgeProgress(t, value, value >= t.Goal); })];

        /// <summary>
        /// The badge to work on next: the unearned one closest to its goal (as a share of the goal), first in catalog order on
        /// a tie. Null when everything is earned.
        /// </summary>
        public static BadgeProgress? Next(IEnumerable<BadgeProgress> progress, ISet<string> earned) => progress
            .Where(t => !earned.Contains(t.Badge.Code))
            .OrderByDescending(t => (double)t.Value / t.Badge.Goal)
            .FirstOrDefault();

        private static IEnumerable<BadgeDefinition> Family(string family, string name, string unit, params int[] goals) =>
            goals.Select((goal, i) => new BadgeDefinition($"{family}-{i + 1}", family, name, i + 1, goal, unit));
    }
}
