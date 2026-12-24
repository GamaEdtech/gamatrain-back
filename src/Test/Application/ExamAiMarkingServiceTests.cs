namespace GamaEdtech.Test.Application
{
    using GamaEdtech.Application.Interface;
    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.ApplicationSettings;
    using GamaEdtech.Data.Dto.Provider.Ai;
    using GamaEdtech.Data.Dto.Subscription;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;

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

    /// <summary>
    /// AI marking of written answers (docs/business/exams-and-content.md, "AI marking"): only a subscriber's answers to questions
    /// with mark points go to the AI, once per result; the marks follow from the points the AI says were met, never a number it
    /// gives; each answer it marks costs one unit, a trusted cached mark none, and a failure goes back to self-marking with its
    /// unit refunded. The ids and texts here are made up.
    /// </summary>
    public sealed class ExamAiMarkingServiceTests : IDisposable
    {
        private const long Student = 57;
        private const long Attempt = 1900;
        private const long Explain = 77462;
        private const long Blank = 77464;
        private const long Subscription = 900;
        private const long PlanWithAiMarking = 12;

        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;
        private readonly List<string> aiPrompts = [];
        private readonly List<string> quotaCalls = [];
        private readonly List<int> quotaAmounts = [];
        private int? gemsPerAnswer;
        private int scheduled;
        private bool enabled = true;
        private bool subscribed = true;
        private int? quotaLeft = 10;
        private string aiReply = """{"results":[{"n":1,"pointsMet":[1,3],"feedback":"Right formula and answer, but the substitution isn't shown."}]}""";

        public ExamAiMarkingServiceTests()
        {
            Environment.SetEnvironmentVariable("Test", "True");
            ServiceCollection services = new();
            _ = services.AddLogging();
            _ = services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["EnableAudit"] = bool.FalseString }).Build());
            _ = services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
            _ = services.AddSingleton<TestApplicationDBContext>();
            _ = services.AddSingleton<IEntityContext>(provider => provider.GetRequiredService<TestApplicationDBContext>());
            _ = services.AddTransient(typeof(IRepository<,>), typeof(GenericEntityRepository<,>));
            _ = services.AddSingleton<IUnitOfWorkProvider, UnitOfWorkProvider>();
            serviceProvider = services.BuildServiceProvider();
            context = serviceProvider.GetRequiredService<TestApplicationDBContext>();
            Seed(DateTimeOffset.UtcNow.AddHours(-1));
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        [Fact]
        public async Task NothingIsSentWhileItIsSwitchedOff()
        {
            enabled = false;

            var result = await Service().RequestAsync(Student, Attempt);

            Assert.Equal("disabled", result.Errors!.Single().Reference);
            Assert.Equal(0, scheduled);
        }

        [Fact]
        public async Task AFreeUsersAnswersWaitForSelfMarking()
        {
            subscribed = false;

            var result = await Service().RequestAsync(Student, Attempt);

            Assert.Equal("noSubscription", result.Errors!.Single().Reference);
            Assert.Equal(ExamMarking.Self, (await SheetAsync()).Written[Explain].By);
            Assert.Equal(QuotaFailureReason.NoActiveSubscription, result.Data!.Offer!.Reason);
            Assert.Equal(PlanWithAiMarking, result.Data.Offer.UpgradeSuggestions!.Single().Id);
        }

        [Fact]
        public async Task ASubscriberWithNoneLeftIsTold()
        {
            quotaLeft = 0;

            var result = await Service().RequestAsync(Student, Attempt);

            Assert.Equal("noQuota", result.Errors!.Single().Reference);
            Assert.Equal(QuotaFailureReason.QuotaExhausted, result.Data!.Offer!.Reason);
            Assert.Equal(Subscription, result.Data.Offer.CurrentSubscriptionId);
            Assert.DoesNotContain("consume", quotaCalls);
        }

        [Fact]
        public async Task OnlyTheOwnerCanAskAndOnlyWithin30Days()
        {
            Assert.Equal("accessDenied", (await Service().RequestAsync(58, Attempt)).Errors!.Single().Reference);

            await SetSubmittedAsync(DateTimeOffset.UtcNow.AddDays(-31));
            Assert.Equal("tooLate", (await Service().RequestAsync(Student, Attempt)).Errors!.Single().Reference);
        }

        [Fact]
        public async Task OnlyAnswersWithMarkPointsAreSentAndOnlyOnce()
        {
            var first = await Service().RequestAsync(Student, Attempt);
            var second = await Service().RequestAsync(Student, Attempt);

            Assert.Equal((1, false), (first.Data!.Queued, first.Data.AlreadyRequested));
            Assert.True(second.Data!.AlreadyRequested);
            Assert.Equal(1, scheduled);
            var sheet = await SheetAsync();
            Assert.Equal((ExamMarking.Ai, 1), (sheet.Written[Explain].By, sheet.Written[Explain].SelfAwarded));
            Assert.Null(sheet.Written[Explain].Awarded);
            Assert.Equal(ExamMarking.Self, sheet.Written[Blank].By);
            Assert.Equal(ExamMarking.MarkOutcome.Marking, ExamMarking.MarkOf(await QuestionAsync(Explain), sheet, negative: false).Outcome);
        }

        [Fact]
        public async Task TheMarksFollowFromThePointsMetAndOneUnitIsUsed()
        {
            _ = await Service().RequestAsync(Student, Attempt);
            await Service().MarkAsync(Attempt);

            var written = (await SheetAsync()).Written[Explain];
            Assert.Equal((ExamMarking.Ai, 2), (written.By, written.Awarded!.Value));
            Assert.Equal([1, 3], written.PointsMet!);
            Assert.StartsWith("Right formula", written.Feedback, StringComparison.Ordinal);
            Assert.Equal(["consume"], quotaCalls);
            _ = Assert.Single(aiPrompts);
            Assert.Contains("F = ma = 12 N", aiPrompts[0], StringComparison.Ordinal);
            var cached = await context.Set<ExamAnswerMarkCache>().AsNoTracking().SingleAsync();
            Assert.Equal(("1,3", 1), (cached.PointsMet, cached.Confirmations));
        }

        [Fact]
        public async Task TheAiCanNeverGiveMoreThanTheQuestionsOwnPoints()
        {
            aiReply = """{"results":[{"n":1,"pointsMet":[1,2,3,9],"awarded":99,"feedback":"Full marks."}]}""";
            _ = await Service().RequestAsync(Student, Attempt);
            await Service().MarkAsync(Attempt);

            var written = (await SheetAsync()).Written[Explain];
            Assert.Equal(3, written.Awarded);
            Assert.Equal([1, 2, 3], written.PointsMet!);
        }

        [Fact]
        public async Task AReplyThatDoesntReadGoesBackToSelfMarkingAndIsRefunded()
        {
            aiReply = "Sorry, I can't help with that.";
            _ = await Service().RequestAsync(Student, Attempt);
            await Service().MarkAsync(Attempt);

            var written = (await SheetAsync()).Written[Explain];
            Assert.Equal((ExamMarking.Self, 1), (written.By, written.Awarded!.Value));
            Assert.Null(written.AiCharge);
            Assert.Equal(["consume", "refund"], quotaCalls);
        }

        [Fact]
        public async Task AnAnswerCostsThePriceInGemsAndAFailureGivesThemAllBack()
        {
            gemsPerAnswer = 4;
            aiReply = "Sorry, I can't help with that.";
            _ = await Service().RequestAsync(Student, Attempt);
            await Service().MarkAsync(Attempt);

            Assert.Equal(["consume", "refund"], quotaCalls);
            Assert.Equal([4, 4], quotaAmounts);
            Assert.Null((await SheetAsync()).Written[Explain].AiGems);
        }

        [Fact]
        public async Task TheDefaultPriceIsFiveGemsAndTheResultTotalsThem()
        {
            _ = await Service().RequestAsync(Student, Attempt);
            await Service().MarkAsync(Attempt);

            Assert.Equal([ApplicationSettingsDto.DefaultAiMarkingGemsPerAnswer], quotaAmounts);
            Assert.Equal((1, 0, 5), ExamMarking.AiTotals(await SheetAsync()));
        }

        [Fact]
        public async Task FewerGemsLeftThanOneAnswerCostsIsNoQuota()
        {
            quotaLeft = 3;

            var result = await Service().RequestAsync(Student, Attempt);

            Assert.Equal("noQuota", result.Errors!.Single().Reference);
            Assert.Equal((false, 3, 5), ((await Service().GetStatusAsync(Student)).Data!.Available, quotaLeft, (await Service().GetStatusAsync(Student)).Data!.GemsPerAnswer));
        }

        [Fact]
        public async Task AFreePriceMarksWithoutCharging()
        {
            gemsPerAnswer = 0;
            _ = await Service().RequestAsync(Student, Attempt);
            await Service().MarkAsync(Attempt);

            Assert.Empty(quotaCalls);
            Assert.Equal(ExamMarking.Ai, (await SheetAsync()).Written[Explain].By);
        }

        [Fact]
        public async Task OnlyQuestionsWithMarkPointsAreMarkable()
        {
            _ = context.Set<Exam>().Add(new Exam { Id = 2600, Title = "Forces", QuestionIds = $"{Blank},{Explain}", Status = 1, CreationDate = DateTimeOffset.UtcNow, SyncDate = DateTimeOffset.UtcNow });
            _ = await context.SaveChangesAsync();

            Assert.Equal([Explain], (await Service().GetMarkableQuestionIdsAsync(2600)).Data!);
        }

        [Fact]
        public async Task WhenTheQuotaRunsOutTheAnswerIsSelfMarkedWithoutAnAiCall()
        {
            _ = await Service().RequestAsync(Student, Attempt);
            quotaLeft = 0;
            await Service().MarkAsync(Attempt);

            Assert.Equal(ExamMarking.Self, (await SheetAsync()).Written[Explain].By);
            Assert.Empty(aiPrompts);
        }

        [Fact]
        public async Task ATrustedCachedMarkIsFreeAndSkipsTheAi()
        {
            var question = await QuestionAsync(Explain);
            _ = context.Set<ExamAnswerMarkCache>().Add(new()
            {
                QuestionId = Explain,
                QuestionHash = ExamAiMarkingService.QuestionHash(question),
                AnswerHash = ExamAiMarkingService.AnswerHash("F = ma so 12 N"),
                Awarded = 3,
                Max = 3,
                PointsMet = "1,2,3",
                Feedback = "All three points.",
                Confirmations = ExamAiMarkingService.TrustedConfirmations,
                CreationDate = DateTimeOffset.UtcNow,
            });
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            _ = await Service().RequestAsync(Student, Attempt);
            await Service().MarkAsync(Attempt);

            Assert.Equal(3, (await SheetAsync()).Written[Explain].Awarded);
            Assert.Empty(aiPrompts);
            Assert.Empty(quotaCalls);
            Assert.Equal(1, (await context.Set<ExamAnswerMarkCache>().AsNoTracking().SingleAsync()).Uses);
        }

        [Fact]
        public async Task AnUnconfirmedCachedMarkIsCheckedByTheAiAgainAndThenTrusted()
        {
            var question = await QuestionAsync(Explain);
            _ = context.Set<ExamAnswerMarkCache>().Add(new()
            {
                QuestionId = Explain,
                QuestionHash = ExamAiMarkingService.QuestionHash(question),
                AnswerHash = ExamAiMarkingService.AnswerHash("f = MA  so 12 n"),
                Awarded = 2,
                Max = 3,
                PointsMet = "1,3",
                Confirmations = 1,
                CreationDate = DateTimeOffset.UtcNow,
            });
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            _ = await Service().RequestAsync(Student, Attempt);
            await Service().MarkAsync(Attempt);

            _ = Assert.Single(aiPrompts);
            Assert.Equal(2, (await context.Set<ExamAnswerMarkCache>().AsNoTracking().SingleAsync()).Confirmations);
        }

        [Fact]
        public void EditingTheQuestionMakesANewCacheKey()
        {
            ExamQuestion question = new() { Id = Explain, Question = "<p>Find F.</p>", AnswerFull = "<p>12 N</p>", Marks = 3 };
            var before = ExamAiMarkingService.QuestionHash(question);
            question.AnswerFull = "<p>12.0 N</p>";

            Assert.NotEqual(before, ExamAiMarkingService.QuestionHash(question));
        }

        [Theory]
        [InlineData("```json\n{\"results\":[{\"n\":1,\"pointsMet\":[2],\"feedback\":\"ok\"}]}\n```", 1)]
        [InlineData("{\"results\":[{\"n\":5,\"pointsMet\":[2]},{\"n\":1,\"pointsMet\":\"all\"}]}", 0)]
        public void OnlyResultsThatReadAreUsed(string reply, int read) =>
            Assert.Equal(read, ExamAiMarkingService.ReadReply(reply, 2)!.Count);

        private ExamAiMarkingService Service() => new(
            new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
            new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
            new(() => Fake.Create<IStringLocalizer<ExamAiMarkingService>>([])),
            new(() => NullLogger<ExamAiMarkingService>.Instance),
            new(() => Fake.Create<IAiService>(new()
            {
                ["CompleteAsync"] = args =>
                {
                    aiPrompts.Add(((ChatCompletionRequestDto)args[0]!).UserPrompt);
                    return Task.FromResult(new ResultData<ChatCompletionResponseDto>(OperationResult.Succeeded) { Data = new() { Content = aiReply } });
                },
            })),
            new(() => Fake.Create<ISubscriptionQuotaService>(new()
            {
                ["GetCurrentSubscriptionAsync"] = _ => Task.FromResult(new ResultData<UserSubscriptionDto>(OperationResult.Succeeded)
                {
                    Data = subscribed
                        ? new() { Id = Subscription, FeatureGroups = [new() { Features = [new() { FeatureCode = FeatureCodes.AiMarking }], PlanLimits = [], Remaining = quotaLeft }] }
                        : null,
                }),
                ["ConsumeQuotaAsync"] = args =>
                {
                    quotaCalls.Add("consume");
                    quotaAmounts.Add(((ConsumeQuotaRequestDto)args[0]!).Amount);
                    return Task.FromResult(new ResultData<ConsumeQuotaResponseDto>(OperationResult.Succeeded)
                    {
                        Data = quotaLeft is 0 ? new() { Consumed = false } : new() { Consumed = true, CurrentSubscriptionId = Subscription },
                    });
                },
                ["GetRefusalAsync"] = _ => Task.FromResult(new ResultData<ConsumeQuotaResponseDto>(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        Reason = subscribed ? QuotaFailureReason.QuotaExhausted : QuotaFailureReason.NoActiveSubscription,
                        CurrentSubscriptionId = subscribed ? Subscription : null,
                        UpgradeSuggestions = [new() { Id = PlanWithAiMarking }],
                    },
                }),
                ["RefundQuotaAsync"] = args =>
                {
                    quotaCalls.Add("refund");
                    quotaAmounts.Add(((RefundQuotaRequestDto)args[0]!).Amount);
                    return Task.FromResult(new ResultData<int>(OperationResult.Succeeded) { Data = 1 });
                },
            })),
            new(() => Fake.Create<IJobScheduler>(new()
            {
                ["Schedule"] = _ =>
                {
                    scheduled++;
                    return null;
                },
            })),
            new(() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AiMarking:Enabled"] = enabled.ToString(),
                ["Ai:OpenAi:Model"] = "test-model",
            }).Build()),
            new(() => Fake.Create<IApplicationSettingsService>(new()
            {
                ["GetApplicationSettingsAsync"] = _ => Task.FromResult(new ResultData<ApplicationSettingsDto>(OperationResult.Succeeded)
                {
                    Data = new() { AiMarkingGemsPerAnswer = gemsPerAnswer },
                }),
            })));

        private async Task<ExamMarking.Sheet> SheetAsync() =>
            ExamMarking.ReadSheet(await context.Set<ExamAnswerSheet>().AsNoTracking().Where(t => t.AttemptId == Attempt).Select(t => t.Answers).SingleAsync());

        private Task<ExamQuestion> QuestionAsync(long id) => context.Set<ExamQuestion>().AsNoTracking().SingleAsync(t => t.Id == id);

        private async Task SetSubmittedAsync(DateTimeOffset when)
        {
            var row = await context.Set<ExamAnswerSheet>().SingleAsync(t => t.AttemptId == Attempt);
            row.CreationDate = when;
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
        }

        private void Seed(DateTimeOffset submitted)
        {
            context.Set<ApplicationUser>().AddRange(
                new ApplicationUser { Id = Student, UserName = "u57", NormalizedUserName = "U57", FirstName = "Ada", ProfileVisibility = ProfileVisibility.Private, Enabled = true },
                new ApplicationUser { Id = 58, UserName = "u58", NormalizedUserName = "U58", FirstName = "Ben", ProfileVisibility = ProfileVisibility.Private, Enabled = true });
            static ExamQuestion Question(long id, byte type, byte marks) => new()
            {
                Id = id,
                Code = $"q{id}",
                Type = type,
                Marks = marks,
                Question = $"<p>Question {id}: a 3 kg mass accelerates at 4 m/s². Find the force.</p>",
                Status = 1,
                CreationDate = DateTimeOffset.UtcNow,
                SyncDate = DateTimeOffset.UtcNow,
            };
            var explain = Question(Explain, 2, 3);
            explain.AnswerFull = "<p>F = ma = 12 N</p>";
            explain.MarkPoints = ExamMarking.PointsJson([("uses F = ma", 1), ("substitutes 3 and 4", 1), ("12 N", 1)]);
            var blank = Question(Blank, 16, 1);
            blank.AnswerFull = "<p>photosynthesis</p>";
            context.Set<ExamQuestion>().AddRange(explain, blank);
            _ = context.Set<ExamAttempt>().Add(new() { Id = Attempt, CoreUserId = 0, UserId = Student, ExamId = 2600, Status = 1, ResultScore = "0", CreationDate = submitted, SyncDate = submitted });
            ExamMarking.Sheet sheet = new();
            sheet.Written[Explain] = new() { Text = "F = ma so 12 N", By = ExamMarking.Self, Awarded = 1, PointsMet = [1] };
            sheet.Written[Blank] = new() { Text = "respiration", By = ExamMarking.Self };
            _ = context.Set<ExamAnswerSheet>().Add(new()
            {
                Id = 5000,
                CoreUserId = 0,
                UserId = Student,
                ExamId = 2600,
                AttemptId = Attempt,
                Answers = ExamMarking.WriteSheet(sheet),
                CreationDate = submitted,
                SyncDate = submitted,
            });
            _ = context.SaveChanges();
            context.ChangeTracker.Clear();
        }
    }
}
