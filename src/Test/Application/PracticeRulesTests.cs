namespace GamaEdtech.Test.Application
{
    using GamaEdtech.Application.Service;
    using GamaEdtech.Domain.Enumeration;

    using Xunit;

    // The practice game's pure rules: XP, levels, the daily goal and streak, boss questions, reminders and the email.
    public class PracticeRulesTests
    {
        private static readonly DateOnly Day = new(2026, 12, 7);

        [Fact]
        public void WrongAnswerEarnsOnePointForTrying() => Assert.Equal(1, PracticeRules.AnswerXp(false, 9, 3, true, 2));

        [Theory]
        [InlineData(0, null, false, 30, 10)]
        [InlineData(3, null, false, 30, 16)]
        [InlineData(20, null, false, 30, 20)]
        [InlineData(0, (byte)3, false, 30, 14)]
        [InlineData(0, null, false, 8, 13)]
        [InlineData(0, null, true, 30, 20)]
        public void RightAnswerXpGrowsWithComboLevelSpeedAndBoss(int combo, byte? level, bool boss, int seconds, int expected) =>
            Assert.Equal(expected, PracticeRules.AnswerXp(true, combo, level, boss, seconds));

        [Theory]
        [InlineData(0, 1)]
        [InlineData(99, 1)]
        [InlineData(100, 2)]
        [InlineData(299, 2)]
        [InlineData(300, 3)]
        [InlineData(1000, 5)]
        public void LevelsStartAtFiftyTimesNTimesNMinusOne(long xp, int level) => Assert.Equal(level, PracticeRules.LevelOf(xp));

        [Fact]
        public void FirstGoalStartsAStreak()
        {
            var change = PracticeRules.MeetGoal(0, null, 0, Day);
            Assert.Equal(1, change.Streak);
            Assert.Equal(0, change.FreezesUsed);
        }

        [Fact]
        public void GoalTheNextDayGrowsTheStreak() => Assert.Equal(5, PracticeRules.MeetGoal(4, Day.AddDays(-1), 0, Day).Streak);

        [Fact]
        public void GoalTwiceTheSameDayChangesNothing() => Assert.Equal(4, PracticeRules.MeetGoal(4, Day, 1, Day).Streak);

        [Fact]
        public void AFreezeCoversOneMissedDay()
        {
            var change = PracticeRules.MeetGoal(4, Day.AddDays(-2), 1, Day);
            Assert.Equal(5, change.Streak);
            Assert.Equal(1, change.FreezesUsed);
            Assert.Equal(0, change.Freezes);
        }

        [Fact]
        public void AMissedDayWithoutFreezeStartsOver() => Assert.Equal(1, PracticeRules.MeetGoal(9, Day.AddDays(-2), 0, Day).Streak);

        [Fact]
        public void EverySeventhDayEarnsAFreezeUpToTwo()
        {
            var earned = PracticeRules.MeetGoal(6, Day.AddDays(-1), 0, Day);
            Assert.True(earned.FreezeEarned);
            Assert.Equal(1, earned.Freezes);

            var full = PracticeRules.MeetGoal(13, Day.AddDays(-1), 2, Day);
            Assert.False(full.FreezeEarned);
            Assert.Equal(2, full.Freezes);
        }

        [Theory]
        [InlineData(0, 0, 5)]
        [InlineData(1, 0, 5)]
        [InlineData(2, 0, 0)]
        [InlineData(2, 1, 5)]
        [InlineData(4, 2, 0)]
        public void StreakStaysAliveWhileFreezesCoverTheGap(int daysAgo, int freezes, int expected) =>
            Assert.Equal(expected, PracticeRules.CurrentStreak(5, Day.AddDays(-daysAgo), freezes, Day));

        [Fact]
        public void PicturesFormulasAndLongTextMakeABoss()
        {
            Assert.True(PracticeRules.IsBoss("<p>Which cell?</p>", true, ["a", "b"]));
            Assert.True(PracticeRules.IsBoss("<p>Solve $x^2=4$</p>", false, ["2", "4"]));
            Assert.True(PracticeRules.IsBoss("<p>Pick one</p>", false, ["a permanent increase in size and dry mass of the plant", "b"]));
            Assert.False(PracticeRules.IsBoss("<p>Water boils at sea level at…</p>", false, ["90 °C", "100 °C", "120 °C"]));
        }

        [Fact]
        public void ReminderNeverAfterTodaysGoal() => Assert.Null(PracticeRules.ReminderDue(Day, Day, Day, 3));

        [Fact]
        public void LiveStreakGetsStreakAtRisk() => Assert.Equal(PracticeReminderKind.StreakAtRisk, PracticeRules.ReminderDue(Day, Day.AddDays(-1), Day.AddDays(-1), 3));

        [Theory]
        [InlineData(1, "DailyGoal")]
        [InlineData(3, "DailyGoal")]
        [InlineData(5, null)]
        [InlineData(7, "ComeBack")]
        [InlineData(8, null)]
        public void WithoutAStreakTheReminderFollowsDaysAway(int away, string? kind) =>
            Assert.Equal(kind, PracticeRules.ReminderDue(Day, null, Day.AddDays(-away), 0)?.Name);

        [Fact]
        public void NoReminderBeforeTheFirstGame() => Assert.Null(PracticeRules.ReminderDue(Day, null, null, 0));

        [Theory]
        [InlineData("Ana", "Rossi", "Ana R.")]
        [InlineData(" Ana ", null, "Ana")]
        [InlineData(null, "rossi", "R.")]
        [InlineData(null, null, "Player")]
        public void LeaderboardShowsFirstNameAndInitial(string? first, string? last, string expected) => Assert.Equal(expected, PracticeRules.DisplayName(first, last));

        [Fact]
        public void DaysFollowThePlayersTimeZone()
        {
            var lateEveningUtc = new DateTimeOffset(2026, 12, 6, 22, 0, 0, TimeSpan.Zero);
            Assert.Equal(new DateOnly(2026, 12, 7), PracticeRules.Today(lateEveningUtc, "Asia/Tehran"));
            Assert.Equal(new DateOnly(2026, 12, 6), PracticeRules.Today(lateEveningUtc, null));
            Assert.Null(PracticeRules.NormalizeTimeZone("Not/AZone"));
        }

        [Fact]
        public void GoalIsFiveTenOrFifteen()
        {
            Assert.Equal(10, PracticeRules.NormalizeGoal(10));
            Assert.Equal(5, PracticeRules.NormalizeGoal(7));
            Assert.Equal(5, PracticeRules.NormalizeGoal(null));
        }

        [Fact]
        public void NewBadgesAreOnlyTheOnesJustEarned()
        {
            var before = new PracticeRules.PlayerStats(0, 0, 4, 4, 0, 1);
            var after = new PracticeRules.PlayerStats(1, 1, 9, 9, 1, 1);
            Assert.Equal(["first-round", "flawless"], PracticeRules.NewBadges(before, after).Select(t => t.Code));
        }

        [Fact]
        public void PremiumThemesOpenByPurchaseOrPlan()
        {
            var space = PracticeRules.FindTheme("space")!;
            Assert.False(PracticeRules.IsUnlocked(space, 50, 50, owned: false, subscribed: false));
            Assert.True(PracticeRules.IsUnlocked(space, 1, 0, owned: true, subscribed: false));
            Assert.True(PracticeRules.IsUnlocked(space, 1, 0, owned: false, subscribed: true));
            Assert.True(PracticeRules.IsUnlocked(PracticeRules.FindTheme("ocean")!, 3, 0, false, false));
            Assert.False(PracticeRules.IsUnlocked(PracticeRules.FindTheme("sunset")!, 9, 6, false, false));
        }

        [Fact]
        public void ThemeIdsNeverChange() =>
            Assert.Equal(["1:meadow", "2:ocean", "3:sunset", "4:snow", "5:space", "6:neon", "7:candy"], PracticeRules.Themes.Select(t => $"{t.Id}:{t.Code}"));

        [Fact]
        public void StreakEmailLeadsWithTheStreakAndCarriesTheStopLink()
        {
            var email = PracticeEmailBuilder.Reminder(new()
            {
                Kind = PracticeReminderKind.StreakAtRisk,
                FirstName = "<Ana>",
                Streak = 6,
                Freezes = 1,
                GoalMinutes = 5,
                SecondsToday = 90,
                Level = 4,
                XpToNextLevel = 120,
                SyllabusTitle = "Biology (0610)",
                Teaser = new("Which organelle makes energy?", ["Nucleus", "Mitochondrion", "Ribosome", "Vacuole"]),
                GameUrl = "https://site.test/game/alpha",
                UnsubscribeUrl = "https://site.test/unsubscribe?type=practice-reminder&userId=1&token=a&b",
                Site = "https://site.test",
            });

            Assert.Equal("🔥 Your 6-day streak ends at midnight", email.Subject);
            Assert.Contains("&lt;Ana&gt;", email.Html, StringComparison.Ordinal);
            Assert.DoesNotContain("<Ana>", email.Html, StringComparison.Ordinal);
            Assert.Contains("token=a&amp;b", email.Html, StringComparison.Ordinal);
            Assert.Contains("Mitochondrion", email.Html, StringComparison.Ordinal);
            Assert.Contains("4 more minutes", email.Html, StringComparison.Ordinal);
        }

        [Theory]
        [InlineData("Biology", "0610", "Biology (0610)")]
        [InlineData("Accounting (0985)", "0985", "Accounting (0985)")]
        [InlineData("Physics", null, "Physics")]
        public void SyllabusNamesCarryTheirCodeOnce(string name, string? code, string expected) => Assert.Equal(expected, PracticeService.SyllabusName(name, code));
    }
}
