namespace GamaEdtech.Test.Application
{
    using System.Globalization;

    using GamaEdtech.Application.Service;
    using GamaEdtech.Domain.Enumeration;

    using Xunit;

    public class XpRulesTests
    {
        [Theory]
        [InlineData("2026-12-14T00:00:00Z", "2026-12-14")] // Monday 00:00 starts the week
        [InlineData("2026-12-20T23:59:59Z", "2026-12-14")] // Sunday night still belongs to it
        [InlineData("2026-12-21T00:00:00Z", "2026-12-21")]
        [InlineData("2026-12-21T02:00:00+04:00", "2026-12-14")] // the week is UTC, not the caller's zone
        public void TheWeekStartsMondayUtc(string now, string monday) =>
            Assert.Equal(DateOnly.Parse(monday, CultureInfo.InvariantCulture), XpRules.WeekStart(DateTimeOffset.Parse(now, CultureInfo.InvariantCulture)));

        [Fact]
        public void TheWeekEndsTheNextMonday() =>
            Assert.Equal(new DateTimeOffset(2026, 12, 21, 0, 0, 0, TimeSpan.Zero), XpRules.WeekEnd(new DateOnly(2026, 12, 14)));

        [Theory]
        [InlineData(-5, 1)]
        [InlineData(0, 1)]
        [InlineData(99, 1)]
        [InlineData(100, 2)]
        [InlineData(299, 2)]
        [InlineData(300, 3)]
        [InlineData(600, 4)]
        [InlineData(1000, 5)]
        [InlineData(1_000_000, 141)]
        public void LevelsFollowTheCurve(long xp, int level)
        {
            Assert.Equal(level, XpRules.LevelOf(xp));
            Assert.True(XpRules.LevelStart(level) <= Math.Max(xp, 0));
            Assert.True(XpRules.LevelStart(level + 1) > xp);
        }

        [Theory]
        [InlineData(1, "Newcomer")]
        [InlineData(3, "Explorer")]
        [InlineData(8, "Scholar")]
        [InlineData(20, "Expert")]
        [InlineData(21, "Legend")]
        public void LevelsHaveTitles(int level, string title) => Assert.Equal(title, XpRules.LevelTitle(level));

        [Fact]
        public void OnlyEarnedPointsAreXp()
        {
            Assert.Equal((XpSource.Contributions, 1), XpRules.ForTransaction(TransactionType.SuccessfulContribution, false));
            Assert.Equal((XpSource.Exams, 1), XpRules.ForTransaction(TransactionType.CorrectExamSubmission, false));
            Assert.Equal((XpSource.Exams, 1), XpRules.ForTransaction(TransactionType.CorrectTestTimeSubmission, false));

            // A removed contribution takes its XP back; spending, top-ups and refunds never move XP.
            Assert.Equal((XpSource.Contributions, -1), XpRules.ForTransaction(TransactionType.DeleteContribution, true));
            Assert.Null(XpRules.ForTransaction(TransactionType.Payment, false));
            Assert.Null(XpRules.ForTransaction(TransactionType.SuccessfulContribution, true));
        }

        [Theory]
        [InlineData(0, 0)]
        [InlineData(1, 0)]
        [InlineData(2, 1)]
        [InlineData(7, 3)]
        [InlineData(30, 5)]
        public void TheBadgeZoneScalesWithTheGroup(int members, int zone) => Assert.Equal(zone, XpRules.ZoneSize(members));

        [Theory]
        [InlineData(1, 1000, 1)]
        [InlineData(180, 1000, 18)]
        [InlineData(1000, 1000, 100)]
        public void PlacesFarDownShowAPercentile(int rank, int total, int percent) => Assert.Equal(percent, XpRules.Percentile(rank, total));

        [Fact]
        public void NoPercentileWithoutAnyoneRanked() => Assert.Null(XpRules.Percentile(1, 0));

        [Fact]
        public void AnAliasIsStableAndHidesTheId()
        {
            Assert.Equal(XpRules.Alias(4242), XpRules.Alias(4242));
            Assert.NotEqual(XpRules.Alias(4242), XpRules.Alias(4243));
            Assert.DoesNotContain("4242", XpRules.Alias(4242), StringComparison.Ordinal);
            Assert.Contains(XpRules.Animal(4242), XpRules.Alias(4242), StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void BoardsShowAHandleOnlyForAPublicProfile()
        {
            Assert.Equal("@ana", XpRules.ShownName(5, "ana", isPublic: true, hidden: false, isMe: false));
            Assert.Equal(XpRules.Alias(5), XpRules.ShownName(5, "ana", isPublic: false, hidden: false, isMe: false));
            Assert.Equal(XpRules.Alias(5), XpRules.ShownName(5, null, isPublic: true, hidden: false, isMe: false));
            Assert.Equal(XpRules.HiddenName, XpRules.ShownName(5, "ana", isPublic: true, hidden: true, isMe: false));
            Assert.Equal("@ana", XpRules.ShownName(5, "ana", isPublic: true, hidden: true, isMe: true));
        }
    }
}
