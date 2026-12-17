namespace GamaEdtech.Test.Application
{
    using GamaEdtech.Application.Service;

    using Xunit;

    public class BadgeRulesTests
    {
        private static readonly BadgeCounters None = new(0, 0, 0, 0, 0, 0, 0);

        [Fact]
        public void EveryFamilyHasThreeTiersWithUniqueCodes()
        {
            Assert.Equal(18, BadgeRules.Catalog.Count);
            Assert.Equal(BadgeRules.Catalog.Count, BadgeRules.Catalog.Select(t => t.Code).Distinct().Count());
            Assert.All(BadgeRules.Catalog.GroupBy(t => t.Family), family => Assert.Equal([1, 2, 3], family.Select(t => t.Tier)));
            Assert.All(BadgeRules.Catalog, t => Assert.True(t.Code.Length <= 40));
        }

        [Fact]
        public void TiersAreEarnedAtTheirGoals()
        {
            var earned = BadgeRules.Evaluate(None with { Exams = 10 }).Where(t => t.Earned).Select(t => t.Badge.Code).ToList();
            Assert.Equal(["exam-geek-1", "exam-geek-2"], earned);
        }

        [Fact]
        public void TopScorerCountsWinsForSilver()
        {
            var progress = BadgeRules.Evaluate(None with { TopZoneWeeks = 4, GroupWins = 1 }).Where(t => t.Badge.Family == BadgeRules.TopScorer).ToList();
            Assert.Equal([true, true, false], progress.Select(t => t.Earned));
            Assert.Equal(4, progress[2].Value);
        }

        [Fact]
        public void TheNextBadgeIsTheClosestUnearnedOne()
        {
            var progress = BadgeRules.Evaluate(None with { Exams = 9, Helps = 1 });
            var next = BadgeRules.Next(progress, new HashSet<string> { "exam-geek-1" });
            Assert.Equal("exam-geek-2", next!.Badge.Code);
        }

        [Fact]
        public void ALabelNamesTheFamilyAndTier()
        {
            Assert.Equal("Exam Geek · Silver", BadgeRules.Label(BadgeRules.Find("exam-geek-2")!));
            Assert.Null(BadgeRules.Find("nope"));
        }
    }
}
