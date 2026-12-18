namespace GamaEdtech.Test.Application
{
    using GamaEdtech.Application.Interface;
    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.Caching;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.Email;
    using GamaEdtech.Data.Dto.Practice;
    using GamaEdtech.Data.Dto.File;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.DataProtection;
    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    using Fake = GamaEdtech.Test.ExamImport.McpSignOutTests.Fake;
    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    // The practice game against a database: rounds serve only playable questions, answers are checked and booked once,
    // the daily goal starts a streak, a perfect round earns its bonus once, the catalog, themes and the reminder job.
    public sealed class PracticeServiceTests : IDisposable
    {
        private const long Ana = 1;
        private const long Ben = 2;
        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;
        private readonly List<SendEmailRequestDto> sent = [];
        private readonly List<(long UserId, XpSource Source, int Amount)> xpAwards = [];
        private readonly Dictionary<string, string?> settings = new()
        {
            ["EnableAudit"] = bool.FalseString,
            ["Notifications:UnsubscribeBaseUrl"] = "https://site.test/unsubscribe",
            ["PracticeReminders:SiteUrl"] = "https://site.test",
        };

        public PracticeServiceTests()
        {
            Environment.SetEnvironmentVariable("Test", "True");
            ServiceCollection services = new();
            _ = services.AddLogging();
            _ = services.AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
            _ = services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
            _ = services.AddSingleton<TestApplicationDBContext>();
            _ = services.AddSingleton<IEntityContext>(provider => provider.GetRequiredService<TestApplicationDBContext>());
            _ = services.AddTransient(typeof(IRepository<,>), typeof(GenericEntityRepository<,>));
            _ = services.AddSingleton<IUnitOfWorkProvider, UnitOfWorkProvider>();
            serviceProvider = services.BuildServiceProvider();
            context = serviceProvider.GetRequiredService<TestApplicationDBContext>();

            var now = DateTimeOffset.UtcNow;
            context.Set<ApplicationUser>().AddRange(
                new ApplicationUser { Id = Ana, UserName = "ana", NormalizedUserName = "ANA", FirstName = "Ana", LastName = "Rossi", Email = "ana@example.test", ProfileVisibility = ProfileVisibility.Private, Enabled = true },
                new ApplicationUser { Id = Ben, UserName = "ben", NormalizedUserName = "BEN", FirstName = "Ben", Email = "ben@example.test", ProfileVisibility = ProfileVisibility.Private, Enabled = true });
            _ = context.Set<CurriculumBoard>().Add(new() { Id = 1, Slug = "gama", Name = "GAMA", ShortName = "GAMA", IsMaster = true, IsEnabled = true, CreationDate = now });
            _ = context.Set<CurriculumQualification>().Add(new() { Id = 10, BoardId = 1, Slug = "igcse", Name = "IGCSE", CreationDate = now });

            // Another board: the game never plays it.
            _ = context.Set<CurriculumBoard>().Add(new() { Id = 2, Slug = "cambridge", Name = "Cambridge", ShortName = "CIE", IsEnabled = true, CreationDate = now });
            _ = context.Set<CurriculumQualification>().Add(new() { Id = 20, BoardId = 2, Slug = "a-level", Name = "A Level", CreationDate = now });
            _ = context.Set<CurriculumSyllabus>().Add(new() { Id = 200, QualificationId = 20, Slug = "chemistry", Name = "Chemistry", Code = "9701", CreationDate = now });
            _ = context.Set<CurriculumSyllabus>().Add(new() { Id = 100, QualificationId = 10, Slug = "biology", Name = "Biology", Code = "0610", CreationDate = now });
            for (var i = 1; i <= 12; i++)
            {
                _ = context.Set<ExamQuestion>().Add(Question(i, status: 1, type: 1, now));
            }

            _ = context.Set<ExamQuestion>().Add(Question(50, status: 0, type: 1, now));
            _ = context.Set<ExamQuestion>().Add(Question(51, status: 1, type: 2, now));
            var otherBoard = Question(60, status: 1, type: 1, now);
            otherBoard.CurriculumBoardId = 2;
            otherBoard.CurriculumQualificationId = 20;
            otherBoard.CurriculumSyllabusId = 200;
            _ = context.Set<ExamQuestion>().Add(otherBoard);
            _ = context.SaveChanges();
            context.ChangeTracker.Clear();
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        [Fact]
        public async Task ARoundServesTenPlayableQuestionsWithoutAnswers()
        {
            var round = await Service().StartRoundAsync(new() { UserId = Ana, SyllabusId = 100, TimeZone = "Europe/Rome" });

            Assert.Equal(OperationResult.Succeeded, round.OperationResult);
            Assert.Equal(PracticeRules.RoundSize, round.Data!.Questions.Count);
            Assert.DoesNotContain(round.Data.Questions, t => t.Id is 50 or 51);
            Assert.All(round.Data.Questions, t => Assert.Equal("Biology (0610)", t.SyllabusTitle));
            Assert.All(round.Data.Questions, t => Assert.Equal(4, t.Options.Count));
            var player = await context.Set<PracticePlayer>().SingleAsync();
            Assert.Equal("Europe/Rome", player.TimeZone);
            Assert.Equal(100, player.SyllabusId);
        }

        [Fact]
        public async Task AnAnswerIsCheckedAndBookedOnce()
        {
            var service = Service();
            var round = (await service.StartRoundAsync(new() { UserId = Ana, SyllabusId = 100 })).Data!;
            var question = round.Questions[0];

            var right = await service.AnswerAsync(new() { UserId = Ana, RoundId = round.RoundId, QuestionId = question.Id, Choice = TrueAnswer(question.Id), Seconds = 20 });
            Assert.True(right.Data!.IsCorrect);
            Assert.Equal(TrueAnswer(question.Id), right.Data.CorrectChoice);
            Assert.Equal("Because.", right.Data.Explanation);
            Assert.True(right.Data.Xp >= 10);
            Assert.Equal(right.Data.Xp, right.Data.TotalXp);

            // Sent again, even with another choice: the first answer is shown again and nothing is earned twice.
            var wrongChoice = (byte)((TrueAnswer(question.Id) % 4) + 1);
            var again = await service.AnswerAsync(new() { UserId = Ana, RoundId = round.RoundId, QuestionId = question.Id, Choice = wrongChoice, Seconds = 20 });
            Assert.Equal(OperationResult.Succeeded, again.OperationResult);
            Assert.True(again.Data!.Repeated);
            Assert.True(again.Data.IsCorrect);
            Assert.Equal(right.Data.Xp, again.Data.TotalXp);
            Assert.Equal(1, await context.Set<PracticeAnswer>().CountAsync());

            var foreign = await service.AnswerAsync(new() { UserId = Ana, RoundId = round.RoundId, QuestionId = 51, Choice = 1, Seconds = 5 });
            Assert.Equal(OperationResult.NotValid, foreign.OperationResult);

            var notMine = await service.AnswerAsync(new() { UserId = Ben, RoundId = round.RoundId, QuestionId = round.Questions[1].Id, Choice = 1, Seconds = 5 });
            Assert.Equal(OperationResult.NotValid, notMine.OperationResult);

            var badChoice = await service.AnswerAsync(new() { UserId = Ana, RoundId = round.RoundId, QuestionId = round.Questions[1].Id, Choice = 5, Seconds = 5 });
            Assert.Equal(OperationResult.NotValid, badChoice.OperationResult);

            Assert.Equal(1, await context.Set<PracticeAnswer>().CountAsync());

            // The answer's XP reached the shared leaderboard once, and the refused answers added nothing.
            var award = Assert.Single(xpAwards);
            Assert.Equal((Ana, XpSource.Practice, right.Data.Xp), award);
        }

        [Fact]
        public async Task FiveMinutesOfPlayMeetsTheGoalAndStartsAStreak()
        {
            var service = Service();
            var round = (await service.StartRoundAsync(new() { UserId = Ana, SyllabusId = 100 })).Data!;
            Data.Dto.Practice.PracticeAnswerResultDto? last = null;
            for (var i = 0; i < 5; i++)
            {
                var question = round.Questions[i];
                last = (await service.AnswerAsync(new() { UserId = Ana, RoundId = round.RoundId, QuestionId = question.Id, Choice = TrueAnswer(question.Id), Seconds = 60 })).Data!;
                Assert.Equal(i == 4, last.GoalJustMet);
            }

            Assert.Equal(PracticeRules.GoalBonusXp, last!.BonusXp);
            Assert.Equal(1, last.Streak);
            Assert.True(last.Today.GoalMet);
            Assert.Equal(300, last.Today.Seconds);

            var profile = (await service.GetProfileAsync(Ana)).Data!;
            Assert.Equal(1, profile.Streak);
            Assert.True(profile.Week[^1].GoalMet);
        }

        [Fact]
        public async Task APerfectRoundEarnsItsBonusAndBadgesOnce()
        {
            var service = Service();
            var round = (await service.StartRoundAsync(new() { UserId = Ana, SyllabusId = 100 })).Data!;
            foreach (var question in round.Questions.Take(5))
            {
                _ = await service.AnswerAsync(new() { UserId = Ana, RoundId = round.RoundId, QuestionId = question.Id, Choice = TrueAnswer(question.Id), Seconds = 5 });
            }

            var summary = (await service.FinishRoundAsync(Ana, round.RoundId)).Data!;
            Assert.True(summary.Perfect);
            Assert.Equal(PracticeRules.PerfectRoundBonusXp, summary.PerfectBonus);
            Assert.Contains(summary.NewBadges, t => t.Code == "first-round");
            Assert.Contains(summary.NewBadges, t => t.Code == "flawless");

            var again = (await service.FinishRoundAsync(Ana, round.RoundId)).Data!;
            Assert.Empty(again.NewBadges);
            Assert.Equal(summary.TotalXp, again.TotalXp);

            var late = await service.AnswerAsync(new() { UserId = Ana, RoundId = round.RoundId, QuestionId = round.Questions[6].Id, Choice = 1, Seconds = 5 });
            Assert.Equal(OperationResult.NotValid, late.OperationResult);
        }

        [Fact]
        public async Task AWrongAnswerComesBackForReview()
        {
            var service = Service();
            var round = (await service.StartRoundAsync(new() { UserId = Ana, SyllabusId = 100 })).Data!;
            var missed = round.Questions[0];
            _ = await service.AnswerAsync(new() { UserId = Ana, RoundId = round.RoundId, QuestionId = missed.Id, Choice = (TrueAnswer(missed.Id) % 4) + 1, Seconds = 5 });
            context.ChangeTracker.Clear();
            var answer = await context.Set<PracticeAnswer>().SingleAsync();
            answer.CreationDate = DateTimeOffset.UtcNow.AddDays(-1);
            _ = await context.SaveChangesAsync();

            var next = (await service.StartRoundAsync(new() { UserId = Ana, SyllabusId = 100 })).Data!;
            Assert.Contains(next.Questions, t => t.Id == missed.Id && t.IsReview);

            // Getting it right now earns the fix-a-mistake bonus on top; a wrong answer itself never cost XP.
            var plain = (await service.AnswerAsync(new() { UserId = Ana, RoundId = next.RoundId, QuestionId = next.Questions.First(t => t.Id != missed.Id).Id, Choice = 1, Seconds = 5 })).Data!;
            Assert.False(plain.FixedMistake);
            var fixedIt = (await service.AnswerAsync(new() { UserId = Ana, RoundId = next.RoundId, QuestionId = missed.Id, Choice = TrueAnswer(missed.Id), Seconds = 5 })).Data!;
            Assert.True(fixedIt.FixedMistake);
            Assert.Contains(xpAwards, t => t.Amount >= XpRules.FixMistakeBonus + 10);
            Assert.DoesNotContain(xpAwards, t => t.Amount < 0);
        }

        [Fact]
        public async Task TheCatalogIsTheGamaBoardOnly()
        {
            var service = Service();
            var levels = (await service.GetCatalogAsync(null)).Data!;
            Assert.Equal("IGCSE", Assert.Single(levels).Title);
            Assert.Equal(12, levels[0].Questions);

            var subjects = (await service.GetCatalogAsync(10)).Data!;
            Assert.Equal("Biology (0610)", Assert.Single(subjects).Title);

            Assert.Empty((await service.GetCatalogAsync(20)).Data!);
        }

        [Fact]
        public async Task ARoundNeverPlaysAnotherBoard()
        {
            var service = Service();
            Assert.Equal(OperationResult.NotFound, (await service.StartRoundAsync(new() { UserId = Ana, SyllabusId = 200 })).OperationResult);

            var round = (await service.StartRoundAsync(new() { UserId = Ana })).Data!;
            Assert.DoesNotContain(round.Questions, t => t.Id == 60);
        }

        [Fact]
        public async Task LockedThemesCantBeWorn()
        {
            var service = Service();
            var themes = (await service.GetThemesAsync(Ana)).Data!;
            Assert.True(themes.Single(t => t.Code == "meadow").Unlocked);
            Assert.False(themes.Single(t => t.Code == "space").Unlocked);
            Assert.False(themes.Single(t => t.Code == "ocean").Unlocked);

            Assert.Equal(OperationResult.NotValid, (await service.EquipThemeAsync(Ana, "space")).OperationResult);
            Assert.Equal(OperationResult.Succeeded, (await service.EquipThemeAsync(Ana, "meadow")).OperationResult);
            Assert.Equal(OperationResult.NotValid, (await service.PurchaseThemeAsync(Ana, "ocean")).OperationResult);
        }

        [Fact]
        public async Task AnActivePlanOpensThePremiumThemes()
        {
            _ = context.Set<UserSubscription>().Add(new() { UserId = Ana, SubscriptionPlanId = 1, Status = UserSubscriptionStatus.Active, CreationDate = DateTimeOffset.UtcNow.AddDays(-1), ExpirationDate = DateTimeOffset.UtcNow.AddDays(20), Currency = Currency.USD, BillingInterval = BillingInterval.Monthly });
            _ = await context.SaveChangesAsync();

            var service = Service();
            var space = (await service.GetThemesAsync(Ana)).Data!.Single(t => t.Code == "space");
            Assert.True(space.Unlocked);
            Assert.True(space.IncludedInPlan);
            Assert.Equal(OperationResult.Succeeded, (await service.EquipThemeAsync(Ana, "space")).OperationResult);
        }

        [Fact]
        public async Task TheLeaderboardRanksThisWeeksXp()
        {
            var service = Service();
            var round = (await service.StartRoundAsync(new() { UserId = Ana, SyllabusId = 100 })).Data!;
            _ = await service.AnswerAsync(new() { UserId = Ana, RoundId = round.RoundId, QuestionId = round.Questions[0].Id, Choice = TrueAnswer(round.Questions[0].Id), Seconds = 5 });

            var board = (await service.GetLeaderboardAsync(Ben)).Data!;
            var first = Assert.Single(board.Entries);
            // Ana's profile is private: the board shows her alias, never her real name.
            Assert.Equal(XpRules.Alias(Ana), first.Name);
            Assert.False(first.IsMe);
            Assert.Null(board.MyRank);
            Assert.Equal(1, (await service.GetLeaderboardAsync(Ana)).Data!.MyRank);
        }

        [Fact]
        public async Task ATeacherWhoPlaysKeepsTheirXpButTakesNoPlace()
        {
            var service = Service();
            var round = (await service.StartRoundAsync(new() { UserId = Ana, SyllabusId = 100 })).Data!;
            _ = await service.AnswerAsync(new() { UserId = Ana, RoundId = round.RoundId, QuestionId = round.Questions[0].Id, Choice = TrueAnswer(round.Questions[0].Id), Seconds = 5 });
            _ = context.Set<ApplicationUserRole>().Add(new() { UserId = Ana, Role = new() { Name = nameof(Role.Teacher), NormalizedName = "TEACHER", ConcurrencyStamp = "1" } });
            _ = await context.SaveChangesAsync();

            var board = (await service.GetLeaderboardAsync(Ana)).Data!;
            Assert.Empty(board.Entries);
            Assert.Null(board.MyRank);
            Assert.True(board.MyXp > 0);
        }

        [Fact]
        public async Task SomeoneWhoNeverPlayedGetsAnEmptyProfileAndNoRow()
        {
            var profile = (await Service().GetProfileAsync(Ben)).Data!;
            Assert.Equal(1, profile.Level);
            Assert.Equal(0, profile.Xp);
            Assert.Equal(7, profile.Week.Count);
            Assert.Equal(5, profile.GoalMinutes);
            Assert.False(profile.Reminders);
            Assert.Empty(context.Set<PracticePlayer>());
        }

        [Fact]
        public async Task SettingsChangeOnlyWhatIsSent()
        {
            var profile = (await Service().UpdateSettingsAsync(new() { UserId = Ana, Reminders = true, GoalMinutes = 10 })).Data!;
            Assert.True(profile.Reminders);
            Assert.Equal(10, profile.GoalMinutes);

            profile = (await Service().UpdateSettingsAsync(new() { UserId = Ana, GoalMinutes = 7 })).Data!;
            Assert.True(profile.Reminders);
            Assert.Equal(5, profile.GoalMinutes);
        }

        [Fact]
        public async Task RemindersStayOffUnlessTheServerAllowsThem()
        {
            await PlayerDueForReminderAsync(reminders: true);
            var run = (await Service().SendRemindersAsync()).Data!;
            Assert.Equal(0, run.Sent);
            Assert.Empty(sent);
        }

        [Fact]
        public async Task AStreakAtRiskGetsOneReminderADay()
        {
            settings["PracticeReminders:Enabled"] = bool.TrueString;
            await PlayerDueForReminderAsync(reminders: true);

            var first = (await Service().SendRemindersAsync()).Data!;
            Assert.Equal(1, first.Sent);
            var email = Assert.Single(sent);
            Assert.Equal(["ana@example.test"], email.EmailAddresses);
            Assert.Contains("streak", email.Subject, StringComparison.Ordinal);
            Assert.Contains("type=practice-reminder", email.Body, StringComparison.Ordinal);

            var second = (await Service().SendRemindersAsync()).Data!;
            Assert.Equal(0, second.Sent);
            _ = Assert.Single(sent);
        }

        [Fact]
        public async Task NoReminderForPlayersWhoDidntAskForIt()
        {
            settings["PracticeReminders:Enabled"] = bool.TrueString;
            await PlayerDueForReminderAsync(reminders: false);
            Assert.Equal(0, (await Service().SendRemindersAsync()).Data!.Sent);
        }

        private static byte TrueAnswer(long id) => (byte)((id % 4) + 1);

        private static ExamQuestion Question(long id, byte status, byte type, DateTimeOffset now) => new()
        {
            Id = id,
            Code = $"Q{id}",
            Status = status,
            Type = type,
            Question = $"<p>Question {id}?</p>",
            AnswerA = "Alpha",
            AnswerB = "Beta",
            AnswerC = "Gamma",
            AnswerD = "Delta",
            AnswerFull = "Because.",
            TrueAnswer = TrueAnswer(id),
            CurriculumBoardId = 1,
            CurriculumQualificationId = 10,
            CurriculumSyllabusId = 100,
            CreationDate = now,
            SyncDate = now,
        };

        /// <summary>Ana with a live streak from yesterday, in a time zone where it is 18:00 now.</summary>
        private async Task PlayerDueForReminderAsync(bool reminders)
        {
            var now = DateTimeOffset.UtcNow;
            var zone = TimeZoneInfo.GetSystemTimeZones().First(t => TimeZoneInfo.ConvertTime(now, t).Hour == PracticeRules.ReminderHour).Id;
            var today = PracticeRules.Today(now, zone);
            _ = context.Set<PracticePlayer>().Add(new()
            {
                UserId = Ana,
                TimeZone = zone,
                Reminders = reminders,
                Streak = 3,
                LongestStreak = 3,
                LastGoalDay = today.AddDays(-1),
                LastPlayedAt = now.AddDays(-1),
                SyllabusId = 100,
                CreationDate = now.AddDays(-5),
            });
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
        }

        [Fact]
        public async Task AScenarioPlaysOnlyOnceConfirmed()
        {
            var service = Service();
            var save = new PracticeScenarioSaveRequestDto { UserId = Ben, QuestionId = 1, Mission = "The reactor overheats! Which coolant?", Target = "reactor", Item = "canister", Success = "Stable.", Confirm = false };
            Assert.True((await service.SaveScenarioAsync(save)).Data);
            context.ChangeTracker.Clear(); // a request of its own, as on the server

            // Waiting for review: the question still plays as blocks.
            var round = (await service.StartRoundAsync(new() { UserId = Ana, SyllabusId = 100 })).Data!;
            Assert.All(round.Questions, t => Assert.Null(t.Scenario));

            var reviewed = await service.ReviewScenarioAsync(1, approve: true, Ben);
            Assert.True(reviewed.Data, string.Join(";", reviewed.Errors?.Select(e => e.Message) ?? []));
            var next = (await service.StartRoundAsync(new() { UserId = Ben, SyllabusId = 100 })).Data!;
            var played = Assert.Single(next.Questions, t => t.Scenario is not null);
            Assert.Equal(1, played.Id);
            Assert.Equal("reactor", played.Scenario!.Target);
            Assert.Equal("canister", played.Scenario.Item);
        }

        [Fact]
        public async Task AScenarioNeedsAKnownTargetAndItem()
        {
            var service = Service();
            var bad = await service.SaveScenarioAsync(new() { UserId = Ben, QuestionId = 1, Mission = "Go!", Target = "spaceship", Item = "canister" });
            Assert.Equal(OperationResult.NotValid, bad.OperationResult);

            var missing = await service.SaveScenarioAsync(new() { UserId = Ben, QuestionId = 999, Mission = "Go!", Target = "door", Item = "key" });
            Assert.Equal(OperationResult.NotFound, missing.OperationResult);
        }

        [Fact]
        public async Task CandidatesAreGamaQuestionsWithoutAScenario()
        {
            var service = Service();
            _ = await service.SaveScenarioAsync(new() { UserId = Ben, QuestionId = 1, Mission = "Open the door.", Target = "door", Item = "key", Confirm = false });
            var candidates = (await service.GetScenarioCandidatesAsync(null, null, 50)).Data!;
            Assert.Equal(11, candidates.Count);
            var after = (await service.GetScenarioCandidatesAsync(null, candidates[4].QuestionId, 50)).Data!;
            Assert.Equal(candidates.Skip(5).Select(t => t.QuestionId), after.Select(t => t.QuestionId));
            Assert.DoesNotContain(candidates, t => t.QuestionId is 1 or 60);
            Assert.Equal(4, candidates[0].Options.Count);

            var review = (await service.GetScenariosAsync(Status.Review, null, false, 1, 20)).Data!;
            Assert.Equal(1, review.Total);
            Assert.Equal("Review", review.Items[0].Status);
        }

        [Fact]
        public async Task ACommentKeepsTheScenarioPlayingAndQueuesItByPriority()
        {
            var service = Service();
            foreach (var id in new long[] { 1, 2, 3 })
            {
                _ = await service.SaveScenarioAsync(new() { UserId = Ben, QuestionId = id, Mission = "Open the door.", Target = "door", Item = "key" });
            }

            context.ChangeTracker.Clear();
            Assert.True((await service.CommentScenarioAsync(2, "Too long.", PracticeScenarioPriority.Low, Ben)).Data);
            context.ChangeTracker.Clear();
            Assert.True((await service.CommentScenarioAsync(3, "The story gives the answer away.", PracticeScenarioPriority.High, Ben)).Data);
            context.ChangeTracker.Clear();

            // Still confirmed: the comment doesn't take it off the game.
            var live = (await service.GetScenariosAsync(Status.Confirmed, null, false, 1, 20)).Data!;
            Assert.Equal(3, live.Total);

            var queue = (await service.GetScenariosAsync(null, null, true, 1, 20)).Data!;
            Assert.Equal([3L, 2L], queue.Items.Select(t => t.QuestionId));
            Assert.Equal("High", queue.Items[0].FeedbackPriority);

            // A rewrite answers the comment.
            var rewrite = await service.SaveScenarioAsync(new() { UserId = Ben, QuestionId = 3, Mission = "Fix the reactor.", Target = "reactor", Item = "canister" });
            Assert.True(rewrite.Data, string.Join(";", rewrite.Errors?.Select(e => e.Message) ?? []));
            context.ChangeTracker.Clear();
            queue = (await service.GetScenariosAsync(null, null, true, 1, 20)).Data!;
            Assert.Equal(2, Assert.Single(queue.Items).QuestionId);

            Assert.Equal(OperationResult.NotFound, (await service.CommentScenarioAsync(99, "x", PracticeScenarioPriority.Normal, Ben)).OperationResult);
        }

        [Fact]
        public async Task CandidatesLookPastARunOfBossQuestions()
        {
            // A formula-heavy subject: a long run of boss questions before one that can get a scenario.
            var now = DateTimeOffset.UtcNow;
            for (var id = 1000; id < 1080; id++)
            {
                var boss = Question(id, status: 1, type: 1, now);
                boss.Question = $"<p>Solve $x^2 = {id}$.</p>";
                _ = context.Set<ExamQuestion>().Add(boss);
            }

            _ = context.Set<ExamQuestion>().Add(Question(2000, status: 1, type: 1, now));
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            var page = (await Service().GetScenarioCandidatesAsync(null, 12, 1)).Data!;
            Assert.Equal(2000, Assert.Single(page).QuestionId);
        }

        private PracticeService Service()
        {
            var files = Fake.Create<IFileService>(new()
            {
                ["GetStaticFileUrl"] = args => $"https://cdn.test/{((FileUriRequestDto)args[0]!).FileId}",
            });
            var cache = Fake.Create<ICacheProvider>(new()
            {
                ["GetAsync"] = args => ((Delegate)args[1]!).DynamicInvoke(),
            });
            var email = Fake.Create<IEmailService>(new()
            {
                ["GetNoReplyEmail"] = _ => "noreply@site.test",
                ["SendEmailAsync"] = args =>
                {
                    sent.Add((SendEmailRequestDto)args[0]!);
                    return Task.FromResult(new ResultData<GamaEdtech.Common.Data.Void>(OperationResult.Succeeded));
                },
            });
            // XP is written with raw SQL, which the in-memory database can't run: record the awards instead.
            var xp = Fake.Create<IXpService>(new()
            {
                ["AddAsync"] = args =>
                {
                    xpAwards.Add(((long)args[1]!, (XpSource)args[2]!, (int)args[3]!));
                    return Task.FromResult(new ResultData<bool>(OperationResult.Succeeded) { Data = true });
                },
            });
            return new(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>), new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => new KeyLocalizer()), new(() => NullLogger<PracticeService>.Instance), new(() => files), new(() => cache), new(() => null!),
                new(() => email), new(() => new EphemeralDataProtectionProvider()), new(() => new ConfigurationBuilder().AddInMemoryCollection(settings).Build()),
                new(() => null!), new(() => xp));
        }

        private sealed class KeyLocalizer : IStringLocalizer<PracticeService>
        {
            public LocalizedString this[string name] => new(name, name);
            public LocalizedString this[string name, params object[] arguments] => new(name, name);
            public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
        }
    }
}
