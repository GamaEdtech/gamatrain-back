namespace GamaEdtech.Test.Application
{
    using GamaEdtech.Application.Service;
    using GamaEdtech.Data.Dto.WeeklyReport;
    using GamaEdtech.Domain.Enumeration;

    using Xunit;

    /// <summary>The weekly report's rules and email. Pure, no database or email sent.</summary>
    public class WeeklyReportTests
    {
        private static readonly DateTimeOffset Monday = new(2026, 11, 2, 0, 0, 0, TimeSpan.Zero);
        private static readonly WeeklyReportEmailBuilder.Links Links = new("https://gamatrain.com", "https://gamatrain.com/unsubscribe?type=weekly-report&userId=7&token=abc%2Bdef");

        [Theory]
        [InlineData("2026-11-09T06:00:00Z", "2026-11-02")]
        [InlineData("2026-11-09T23:59:00Z", "2026-11-02")]
        [InlineData("2026-11-15T12:00:00Z", "2026-11-02")]
        [InlineData("2026-11-16T00:00:00Z", "2026-11-09")]
        [InlineData("2026-01-05T06:00:00+03:30", "2025-12-29")]
        public void LastFullWeekIsTheMondayBefore(string now, string expected) =>
            Assert.Equal(DateTimeOffset.Parse(expected + "T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
                WeeklyReportRules.LastFullWeek(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture)));

        [Theory]
        [InlineData("2026-11-02", "2026-11-02")]
        [InlineData("2026-11-08", "2026-11-02")]
        [InlineData("2026-11-05", "2026-11-02")]
        public void WeekOfIsItsMonday(string day, string monday) =>
            Assert.Equal(new DateTimeOffset(DateOnly.Parse(monday, System.Globalization.CultureInfo.InvariantCulture).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero),
                WeeklyReportRules.WeekOf(DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture)));

        [Fact]
        public void EmptyWeekHasNoActivity() => Assert.False(WeeklyReportRules.HasActivity(Report()));

        [Fact]
        public void PracticeUsageContributionsAndTeachingAreActivity()
        {
            Assert.True(WeeklyReportRules.HasActivity(Report(r => r.QuestionsAnswered = 1)));
            Assert.True(WeeklyReportRules.HasActivity(Report(r => r.UsageThisWeek = [new() { Name = "Exam downloads", Count = 1 }])));
            Assert.True(WeeklyReportRules.HasActivity(Report(r => r.Contributions = [new() { Category = CategoryType.SchoolImage, Status = Status.Review, Count = 1 }])));
            Assert.True(WeeklyReportRules.HasActivity(Report(r => r.Teacher = new() { JoinedByInvite = 1 })));
            Assert.True(WeeklyReportRules.HasActivity(Report(r => r.Teacher = new() { ExamTakers = 1 })));
            Assert.False(WeeklyReportRules.HasActivity(Report(r => r.Teacher = new())));
        }

        // A plan with something left, no reminder in the last 4 weeks.
        [Theory]
        [InlineData(null, true)]
        [InlineData("2026-10-05", true)]
        [InlineData("2026-10-12", false)]
        [InlineData("2026-10-26", false)]
        public void ReminderAtMostEveryFourWeeks(string? lastReminderWeek, bool expected) =>
            Assert.Equal(expected, WeeklyReportRules.ShouldRemind(Plan(used: 2, limit: 10),
                lastReminderWeek is null ? null : DateTimeOffset.Parse(lastReminderWeek + "T00:00:00Z", System.Globalization.CultureInfo.InvariantCulture), Monday));

        [Fact]
        public void NoReminderWithoutAPlanOrWithNothingLeft()
        {
            Assert.False(WeeklyReportRules.ShouldRemind(null, null, Monday));
            Assert.False(WeeklyReportRules.ShouldRemind(Plan(used: 10, limit: 10), null, Monday));
            Assert.True(WeeklyReportRules.ShouldRemind(Plan(used: 50, limit: null), null, Monday));
        }

        [Fact]
        public void SubjectLeadsWithTheStrongestNumber()
        {
            Assert.Equal("🎯 17 of 23 right this week. Can you beat it?", WeeklyReportRules.Subject(Report(r => { r.QuestionsAnswered = 23; r.QuestionsCorrect = 17; })));
            Assert.Equal("🔥 4-day streak! 23 questions this week", WeeklyReportRules.Subject(Report(r => { r.QuestionsAnswered = 23; r.QuestionsCorrect = 17; r.Streak = 4; })));
            Assert.Equal("📈 Your papers were downloaded once this week", WeeklyReportRules.Subject(Report(r => { r.QuestionsAnswered = 5; r.Teacher = new() { PaperDownloads = 1 }; })));
            Assert.Equal("⭐ You earned 1,250 XP this week", WeeklyReportRules.Subject(Report(r => r.XpEarned = 1250)));
            Assert.Equal("🏅 2 contributions approved this week", WeeklyReportRules.Subject(Report(r => r.Contributions = [new() { Category = CategoryType.School, Status = Status.Confirmed, Count = 2 }])));
            Assert.Equal("📬 Your week on GamaTrain", WeeklyReportRules.Subject(Report()));
        }

        [Fact]
        public void LeaderboardNewsLeadsTheSubject()
        {
            Assert.Equal("🥇 You won your Nova group this week!", WeeklyReportRules.Subject(Report(r =>
            {
                r.XpEarned = 400;
                r.Leaderboard = new() { GroupName = "Nova", Rank = 1, Members = 30, TopZone = true };
            })));
            Assert.Equal("🏅 Top 4 in your Nova group this week!", WeeklyReportRules.Subject(Report(r =>
            {
                r.XpEarned = 400;
                r.Leaderboard = new() { GroupName = "Nova", Rank = 4, Members = 30, TopZone = true };
            })));
            Assert.Equal("📈 Your best week ever: 1,250 XP", WeeklyReportRules.Subject(Report(r =>
            {
                r.XpEarned = 1250;
                r.Leaderboard = new() { GroupName = "Nova", Rank = 9, Members = 30, BestEarlierWeekXp = 900 };
            })));

            // A first week has nothing to beat, so it isn't a "best week ever".
            Assert.Equal("⭐ You earned 80 XP this week", WeeklyReportRules.Subject(Report(r =>
            {
                r.XpEarned = 80;
                r.Leaderboard = new() { Rank = 12, Members = 30 };
            })));
            Assert.Equal("🎖️ New badge: Exam Geek · Silver", WeeklyReportRules.Subject(Report(r => r.Leaderboard = new() { NewBadges = ["Exam Geek · Silver"] })));
        }

        [Fact]
        public void TheReportShowsTheUsersOwnPlaceOnly()
        {
            var email = WeeklyReportEmailBuilder.Report(Report(r =>
            {
                r.XpEarned = 300;
                r.Leaderboard = new() { GroupName = "Nova", Rank = 3, Members = 28, TopZone = true, PreviousWeekXp = 200, BestEarlierWeekXp = 500, Level = 6, NewBadges = ["Top Scorer · Bronze"] };
            }), Links);

            Assert.Contains("#3 of 28 in your Nova group", email.Html, StringComparison.Ordinal);
            Assert.Contains("You finished #3 in your Nova group and earned the Top Scorer badge.", email.Html, StringComparison.Ordinal);
            Assert.Contains("Top Scorer badge", email.Html, StringComparison.Ordinal);
            Assert.Contains("↑ 100 XP", email.Html, StringComparison.Ordinal);
            Assert.Contains("Top Scorer &#183; Bronze", email.Html, StringComparison.Ordinal);
            Assert.Contains("Level 6", email.Html, StringComparison.Ordinal);
            Assert.Contains("href=\"https://gamatrain.com/leader-board\"", email.Html, StringComparison.Ordinal);
            Assert.True(WeeklyReportRules.HasActivity(Report(r => r.Leaderboard = new() { NewBadges = ["Exam Geek · Bronze"] })));
        }

        [Fact]
        public void ReportEncodesEverythingFromData()
        {
            var email = WeeklyReportEmailBuilder.Report(Report(r =>
            {
                r.FirstName = "<script>alert(1)</script>";
                r.School = new() { Id = 5, Name = "A & B <School>", CityName = "\"Nai\"robi" };
                r.Plan = new() { Title = "Pro <b>", Quotas = [new() { Name = "Exam <downloads>", Used = 1, Limit = 3 }] };
            }), Links);

            Assert.DoesNotContain("<script>", email.Html, StringComparison.Ordinal);
            Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", email.Html, StringComparison.Ordinal);
            Assert.Contains("A &amp; B &lt;School&gt;", email.Html, StringComparison.Ordinal);
            Assert.Contains("Pro &lt;b&gt;", email.Html, StringComparison.Ordinal);
            Assert.Contains("Exam &lt;downloads&gt;", email.Html, StringComparison.Ordinal);
        }

        [Fact]
        public void ReportCarriesTheWeekTheNumbersAndTheLinks()
        {
            var email = WeeklyReportEmailBuilder.Report(Report(r =>
            {
                r.FirstName = "Sara";
                r.QuestionsAnswered = 23;
                r.QuestionsCorrect = 17;
                r.XpEarned = 1250;
                r.Plan = new() { Title = "Pro", PeriodEnd = new DateTimeOffset(2026, 11, 24, 0, 0, 0, TimeSpan.Zero), Renews = true, Quotas = [new() { Name = "Past paper downloads", Used = 12, Limit = 30 }, new() { Name = "Exam analyses", Used = 2, Limit = null }] };
                r.UsageThisWeek = [new() { Name = "Past paper downloads", Count = 3 }];
            }), Links);

            Assert.Equal(WeeklyReportKind.Report, email.Kind);
            Assert.Contains("Your week · 2–8 Nov", email.Html, StringComparison.Ordinal);
            Assert.Contains("Hi Sara,", email.Html, StringComparison.Ordinal);
            Assert.Contains("You answered 23 practice questions this week and got 17 right.", email.Html, StringComparison.Ordinal);
            Assert.Contains("1,250", email.Html, StringComparison.Ordinal);
            Assert.DoesNotContain("24 Nov", email.Html, StringComparison.Ordinal);
            Assert.Contains("12 of 30 used", email.Html, StringComparison.Ordinal);
            Assert.Contains("Unlimited · 2 used", email.Html, StringComparison.Ordinal);
            Assert.Contains("src=\"https://gamatrain.com/images/gamatrain-logo-email.png\"", email.Html, StringComparison.Ordinal);
            Assert.Contains("2–8 Nov: You answered 23", email.Html, StringComparison.Ordinal);
            Assert.Contains("Used this week: Past paper downloads (3).", email.Html, StringComparison.Ordinal);
            Assert.Contains("href=\"https://gamatrain.com/unsubscribe?type=weekly-report&amp;userId=7&amp;token=abc%2Bdef\"", email.Html, StringComparison.Ordinal);
            Assert.Contains("href=\"https://gamatrain.com/user/setting\"", email.Html, StringComparison.Ordinal);
        }

        [Fact]
        public void TeacherPartLinksToEarningsAndShowsNoAmount()
        {
            var email = WeeklyReportEmailBuilder.Report(Report(r => r.Teacher = new() { PaperDownloads = 14, JoinedByInvite = 2, PostsPublished = 1 }), Links);

            Assert.Contains("Students downloaded your past papers 14 times this week.", email.Html, StringComparison.Ordinal);
            Assert.Contains("/user/commission", email.Html, StringComparison.Ordinal);
            Assert.DoesNotContain("$", email.Html, StringComparison.Ordinal);
        }

        [Fact]
        public void SchoolComparesOnThePublicRating()
        {
            var rated = WeeklyReportEmailBuilder.Report(Report(r => r.School = new() { Id = 9, Name = "Greenfield", Rating = 4.2, Reviews = 38, CityName = "Nairobi", CityAverage = 3.8, NewReviews = 3 }), Links).Html;
            Assert.Contains("4.2 out of 5 · 38 reviews", rated, StringComparison.Ordinal);
            Assert.Contains("Average of rated schools in Nairobi", rated, StringComparison.Ordinal);
            Assert.Contains("This week: 3 new reviews.", rated, StringComparison.Ordinal);
            Assert.Contains("/school/9", rated, StringComparison.Ordinal);

            var unrated = WeeklyReportEmailBuilder.Report(Report(r => r.School = new() { Id = 9, Name = "Greenfield" }), Links).Html;
            Assert.Contains("No reviews yet. Be the first to review your school.", unrated, StringComparison.Ordinal);
        }

        [Fact]
        public void AddSchoolLineOnlyWhenAskedAndThereIsNoSchool()
        {
            Assert.Contains("Add your school in your profile", WeeklyReportEmailBuilder.Report(Report(r => r.ShowAddSchool = true), Links).Html, StringComparison.Ordinal);
            Assert.DoesNotContain("Add your school in your profile", WeeklyReportEmailBuilder.Report(Report(), Links).Html, StringComparison.Ordinal);
        }

        [Fact]
        public void ContributionsAreCountedByKindAndOutcome()
        {
            var html = WeeklyReportEmailBuilder.Report(Report(r => r.Contributions =
            [
                new() { Category = CategoryType.SchoolImage, Status = Status.Confirmed, Count = 2 },
                new() { Category = CategoryType.SchoolComment, Status = Status.Review, Count = 1 },
                new() { Category = CategoryType.School, Status = Status.Rejected, Count = 1 },
            ]), Links).Html;

            Assert.Contains("2 school photos", html, StringComparison.Ordinal);
            Assert.Contains("Approved", html, StringComparison.Ordinal);
            Assert.Contains("1 school review", html, StringComparison.Ordinal);
            Assert.Contains("Waiting for a check", html, StringComparison.Ordinal);
            Assert.Contains("Not accepted", html, StringComparison.Ordinal);
        }

        [Fact]
        public void ReminderIsAChallengeWithoutRawUnits()
        {
            var plan = new WeeklyReportPlanDto
            {
                Title = "Pro",
                PeriodEnd = new DateTimeOffset(2027, 8, 20, 0, 0, 0, TimeSpan.Zero),
                Renews = true,
                Quotas = [new() { Name = "Exam downloads, multimedia and past papers", Used = 360, Limit = 120000 }, new() { Name = "Exam analysis", Used = 0, Limit = null }],
            };
            var student = WeeklyReportEmailBuilder.Reminder(Report(r => r.Plan = plan), Links);

            Assert.Equal(WeeklyReportKind.Reminder, student.Kind);
            Assert.Equal("🎯 Ready for a comeback? Start a new streak today", student.Subject);
            Assert.Contains("Answer 10 practice questions", student.Html, StringComparison.Ordinal);
            Assert.Contains("119,640 of 120,000 left", student.Html, StringComparison.Ordinal);
            Assert.DoesNotContain("20 Aug", student.Html, StringComparison.Ordinal);
            Assert.DoesNotContain("Renews", student.Html, StringComparison.Ordinal);
            Assert.Contains("10 questions, about 10 minutes", student.Html, StringComparison.Ordinal);
            Assert.Contains("at most once every 4 weeks", student.Html, StringComparison.Ordinal);
            Assert.Contains("type=weekly-report", student.Html, StringComparison.Ordinal);

            var teacher = WeeklyReportEmailBuilder.Reminder(Report(r => { r.Plan = plan; r.IsTeacher = true; }), Links);
            Assert.Equal("📄 Students are looking for papers. Share one this week", teacher.Subject);
            Assert.Contains("Upload one past paper", teacher.Html, StringComparison.Ordinal);
        }

        [Fact]
        public void ReminderSubjectNeverNamesThePlanEnd()
        {
            var subject = WeeklyReportRules.ReminderSubject(Report(r => r.Plan = new() { Renews = false, PeriodEnd = Monday.AddDays(12), Quotas = [] }));
            Assert.Equal("🎯 Ready for a comeback? Start a new streak today", subject);
        }

        [Fact]
        public void FeatureNamesAreForPeople()
        {
            Assert.Equal("Exam downloads, multimedia and past papers", WeeklyReportRules.JoinLabels([
                WeeklyReportRules.FeatureLabel(FeatureCodes.ExamDownload, "ExamDownload"),
                WeeklyReportRules.FeatureLabel(FeatureCodes.MultimediaDownload, "MultimediaDownload"),
                WeeklyReportRules.FeatureLabel(FeatureCodes.PastpaperDownload, "Pastpaper")]));
            Assert.Equal("Custom thing", WeeklyReportRules.JoinLabels([WeeklyReportRules.FeatureLabel("Custom", "custom thing")]));
        }

        [Fact]
        public void SubjectsLeadWithExamsReadersAndInvites()
        {
            static WeeklyReportExamDto Exam(string title, decimal? percent) => new() { Title = title, Percent = percent, TimeTakenSeconds = 2040 };

            Assert.Equal("📝 You scored 85% on Algebra. Beat it next week?", WeeklyReportRules.Subject(Report(r => { r.QuestionsAnswered = 42; r.Streak = 5; r.Exams = [Exam("Biology", 72.5m), Exam("Algebra", 85m)]; })));
            Assert.Equal("📈 Your papers were downloaded 18 times, and 120 people read your posts", WeeklyReportRules.Subject(Report(r => r.Teacher = new() { PaperDownloads = 18, PostReaders = 120 })));
            Assert.Equal("📖 1 person read your posts this week", WeeklyReportRules.Subject(Report(r => r.Teacher = new() { PostReaders = 1 })));
            Assert.Equal("🎉 2 people you invited bought a plan", WeeklyReportRules.Subject(Report(r => r.Teacher = new() { InvitedBought = 2 })));
            Assert.Equal("📚 You read 3 articles this week", WeeklyReportRules.Subject(Report(r => r.PostsRead = 3)));
            Assert.Equal("📝 You scored 90% on an exam. Beat it next week?", WeeklyReportRules.Subject(Report(r => r.Exams = [Exam(" ", 90m)])));
            Assert.EndsWith("…. Beat it next week?", WeeklyReportRules.Subject(Report(r => r.Exams = [Exam(new string('x', 80), 50m)])), StringComparison.Ordinal);
        }

        [Fact]
        public void PreheaderSumsUpTheRestOfTheWeek()
        {
            Assert.Equal("2 exams, 3 articles and a 5-day streak this week.", WeeklyReportRules.Preheader(Report(r => { r.Exams = [new(), new()]; r.PostsRead = 3; r.Streak = 5; })));
            Assert.Equal("2 people you invited bought a plan 🎉", WeeklyReportRules.Preheader(Report(r => { r.PostsRead = 3; r.Teacher = new() { InvitedBought = 2 }; })));
            Assert.Null(WeeklyReportRules.Preheader(Report(r => r.QuestionsAnswered = 4)));
        }

        [Fact]
        public void ReadsListensExamsAndReadersCountAsActivity()
        {
            Assert.False(WeeklyReportRules.HasActivity(Report()));
            Assert.True(WeeklyReportRules.HasActivity(Report(r => r.Exams = [new()])));
            Assert.True(WeeklyReportRules.HasActivity(Report(r => r.PostsRead = 1)));
            Assert.True(WeeklyReportRules.HasActivity(Report(r => r.PodcastsPlayed = 1)));
            Assert.True(WeeklyReportRules.HasActivity(Report(r => r.Teacher = new() { PostReaders = 1 })));
            Assert.True(WeeklyReportRules.HasActivity(Report(r => r.Teacher = new() { InvitedBought = 1 })));
        }

        [Fact]
        public void ReportShowsExamsAndReadingAndHidesZeros()
        {
            var email = WeeklyReportEmailBuilder.Report(Report(r =>
            {
                r.Exams = [new() { Title = "Algebra <1>", Percent = 85m, TimeTakenSeconds = 2040 }, new() { Title = "Biology", Percent = 72.5m, TimeTakenSeconds = 30 }, new() { Title = "Old", Percent = null }];
                r.PostsRead = 3;
                r.PodcastsHeard = 1;
            }), Links);

            Assert.Contains("Your exams this week", email.Html, StringComparison.Ordinal);
            Assert.Contains("3 finished", email.Html, StringComparison.Ordinal);
            Assert.Contains("🏆 Best: 85% on Algebra &lt;1&gt;", email.Html, StringComparison.Ordinal);
            Assert.Contains("Algebra &lt;1&gt; · 34 min", email.Html, StringComparison.Ordinal);
            Assert.Contains("Biology · under 1 min", email.Html, StringComparison.Ordinal);
            Assert.Contains("72.5%", email.Html, StringComparison.Ordinal);
            Assert.Contains("Articles read", email.Html, StringComparison.Ordinal);
            Assert.Contains("Heard to the end", email.Html, StringComparison.Ordinal);
            Assert.DoesNotContain("Podcasts played", email.Html, StringComparison.Ordinal);
            Assert.DoesNotContain("Questions answered", email.Html, StringComparison.Ordinal);
            Assert.Contains("You scored 85% on Algebra &lt;1&gt; this week.", email.Html, StringComparison.Ordinal);
            Assert.Contains("3 exams and 3 articles this week.", email.Html, StringComparison.Ordinal);
        }

        [Fact]
        public void TeacherReportHidesZeroTilesAndAsksForAPost()
        {
            var email = WeeklyReportEmailBuilder.Report(Report(r => r.Teacher = new() { PaperDownloads = 18, PostReaders = 120, InvitedBought = 2 }), Links);

            Assert.Contains("Readers of your posts", email.Html, StringComparison.Ordinal);
            Assert.DoesNotContain("Joined by your invite", email.Html, StringComparison.Ordinal);
            Assert.DoesNotContain("Posts published", email.Html, StringComparison.Ordinal);
            Assert.Contains("🎉 2 people you invited bought a plan", email.Html, StringComparison.Ordinal);
            Assert.Contains("No post this week. 120 people read your posts: share another one.", email.Html, StringComparison.Ordinal);
            Assert.Contains("https://gamatrain.com/user/posts/create", email.Html, StringComparison.Ordinal);

            var posted = WeeklyReportEmailBuilder.Report(Report(r => r.Teacher = new() { PaperDownloads = 3, PostsPublished = 1 }), Links);
            Assert.Contains("Upload one more past paper", posted.Html, StringComparison.Ordinal);
        }

        private static WeeklyReportPlanDto Plan(int used, int? limit) => new() { Title = "Pro", Quotas = [new() { Name = "Past paper downloads", Used = used, Limit = limit }] };

        private static WeeklyReportDto Report(Action<WeeklyReportDto>? change = null)
        {
            var report = new WeeklyReportDto { UserId = 7, WeekStart = Monday, WeekEnd = Monday.AddDays(7) };
            change?.Invoke(report);
            return report;
        }
    }
}
