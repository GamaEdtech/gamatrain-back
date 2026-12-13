namespace GamaEdtech.Test.Application
{
    using GamaEdtech.Application.Interface;
    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.Provider.Ai;
    using GamaEdtech.Data.Dto.Transaction;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    using CdnFake = GamaEdtech.Test.Application.NativePastPaperSourceTests.CdnFake;
    using Fake = GamaEdtech.Test.ExamImport.McpSignOutTests.Fake;
    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    // Exam reviews: only a participant reviews, every review is public at once, an admin hides a bad one.
    public sealed class ExamReviewServiceTests : IDisposable
    {
        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;
        private readonly ExamReviewService service;
        private readonly List<(long UserId, long Points)> pointMoves = [];
        private long? reviewPoints;
        private readonly List<(long UserId, string? Code)> codeChecks = [];
        private int aiCalls;

        public ExamReviewServiceTests()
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

            var now = DateTimeOffset.UtcNow;
            context.Set<ApplicationUser>().AddRange(
                new ApplicationUser { Id = 1, UserName = "ana", NormalizedUserName = "ANA", FirstName = "Ana", LastName = "lee", ProfileVisibility = ProfileVisibility.Private, Enabled = true },
                new ApplicationUser { Id = 2, UserName = "ben", NormalizedUserName = "BEN", FirstName = "Ben", LastName = "Ray", ProfileVisibility = ProfileVisibility.Private, Enabled = true },
                new ApplicationUser { Id = 3, UserName = "cy", NormalizedUserName = "CY", FirstName = "Cy", ProfileVisibility = ProfileVisibility.Private, Enabled = true });
            context.Set<Exam>().AddRange(
                new Exam { Id = 10, Title = "Biology", Status = 1, CreationDate = now, SyncDate = now },
                new Exam { Id = 11, Title = "Draft", Status = 6, CreationDate = now, SyncDate = now });
            context.Set<ExamAttempt>().AddRange(
                new ExamAttempt { Id = 100, UserId = 1, ExamId = 10, Status = 1, CreationDate = now, SyncDate = now },
                new ExamAttempt { Id = 101, UserId = 2, ExamId = 10, Status = 1, CreationDate = now, SyncDate = now },
                new ExamAttempt { Id = 102, UserId = 3, ExamId = 10, Status = 0, CreationDate = now, SyncDate = now });
            _ = context.SaveChanges();

            ResultData<long> Moved(object?[] args, int sign)
            {
                var request = (CreateTransactionRequestDto)args[0]!;
                pointMoves.Add((request.UserId, sign * request.Points));
                return new(OperationResult.Succeeded) { Data = 1 };
            }

            var transactions = Fake.Create<ITransactionService>(new()
            {
                ["IncreaseBalanceAsync"] = args => Task.FromResult(Moved(args, 1)),
                ["DecreaseBalanceAsync"] = args => Task.FromResult(Moved(args, -1)),
            });
            var settings = Fake.Create<IApplicationSettingsService>(new()
            {
                ["GetSettingAsync"] = _ => Task.FromResult(new ResultData<long?>(OperationResult.Succeeded) { Data = reviewPoints }),
            });
            var twoFactor = Fake.Create<ITwoFactorService>(new()
            {
                ["VerifyCodeAsync"] = args =>
                {
                    codeChecks.Add(((long)args[0]!, (string?)args[1]));
                    return Task.FromResult((string?)args[1] == "123456"
                        ? new ResultData<bool>(OperationResult.Succeeded) { Data = true }
                        : new ResultData<bool>(OperationResult.NotValid) { Errors = [new() { Message = "Invalid code." }] });
                },
            });
            var ai = Fake.Create<IAiService>(new()
            {
                ["CompleteAsync"] = args =>
                {
                    var prompt = ((ChatCompletionRequestDto)args[0]!).UserPrompt;
                    aiCalls++;
                    if (prompt.Contains("AI down", StringComparison.Ordinal))
                    {
                        return Task.FromResult(new ResultData<ChatCompletionResponseDto>(OperationResult.Failed));
                    }

                    var verdict = prompt.Contains("idiot", StringComparison.Ordinal) ? "ABUSIVE" : "OK";
                    return Task.FromResult(new ResultData<ChatCompletionResponseDto>(OperationResult.Succeeded) { Data = new() { Content = verdict } });
                },
            });
            service = new(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>), new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => NullLogger<ExamReviewService>.Instance), new(CdnFake.Create), new(() => transactions), new(() => settings), new(() => twoFactor), new(() => ai));
        }

        [Fact]
        public async Task OnlyAParticipantReviewsAndAnAdminHidesABadOne()
        {
            // 3 only started the exam; 11 isn't public.
            Assert.Equal("notParticipated", (await service.SaveReviewAsync(new() { UserId = 3, ExamId = 10, Rating = 5 })).Errors!.Single().Reference);
            Assert.Equal("noResult", (await service.SaveReviewAsync(new() { UserId = 1, ExamId = 11, Rating = 5 })).Errors!.Single().Reference);
            Assert.Equal("rating", (await service.SaveReviewAsync(new() { UserId = 1, ExamId = 10, Rating = 6 })).Errors!.Single().Reference);

            var rating = (await service.SaveReviewAsync(new() { UserId = 1, ExamId = 10, Rating = 4 })).Data!;
            var comment = (await service.SaveReviewAsync(new() { UserId = 2, ExamId = 10, Rating = 2, Comment = "  Too hard  " })).Data!;
            Assert.Equal(Status.Confirmed, rating.Status);
            Assert.Equal((Status.Confirmed, "Too hard"), (comment.Status, comment.Comment));

            // Both are public at once, like a school's comments.
            var page = (await service.GetReviewsAsync(10, 1, 1, 10)).Data!;
            Assert.Equal((2, 3.0m, 1), (page.Count, page.Average!.Value, page.CommentCount));
            Assert.Equal([0, 1, 0, 1, 0], page.Distribution);
            Assert.Equal("Ben R.", page.Items.Single().Name);
            Assert.True(page.CanReview);
            Assert.Equal((byte)4, page.Mine!.Rating);

            // An admin hides a bad one; its author editing it doesn't bring it back.
            Assert.True((await service.ModerateAsync(comment.Id, confirm: false, "Not about the exam")).Data);
            var edited = (await service.SaveReviewAsync(new() { UserId = 2, ExamId = 10, Rating = 5, Comment = "Great" })).Data!;
            Assert.Equal((Status.Rejected, "Not about the exam"), (edited.Status, edited.RejectionComment));
            Assert.Equal((1, 0), ((await service.GetReviewsAsync(10, null, 1, 10)).Data!.Count, (await service.GetReviewsAsync(10, null, 1, 10)).Data!.CommentCount));
            Assert.Equal(1, (await service.GetAdminReviewsAsync(new() { Status = Status.Rejected })).Data!.Total);

            // A review is changed for 30 minutes after posting, then it stands (there is no delete).
            Assert.True(rating.EditableUntil > DateTimeOffset.UtcNow);
            context.ChangeTracker.Clear();
            var stored = await context.Set<ExamReview>().SingleAsync(t => t.UserId == 1);
            stored.CreationDate = DateTimeOffset.UtcNow.AddMinutes(-31);
            _ = await context.SaveChangesAsync();
            Assert.Equal("editWindowClosed", (await service.SaveReviewAsync(new() { UserId = 1, ExamId = 10, Rating = 1 })).Errors!.Single().Reference);
        }

        [Fact]
        public async Task AReviewWithACommentEarnsThePointsOnceAndLosesThemWhenHidden()
        {
            // A rating alone earns nothing; adding a comment pays the default 2, once, however often it is edited.
            var review = (await service.SaveReviewAsync(new() { UserId = 1, ExamId = 10, Rating = 4 })).Data!;
            Assert.Empty(pointMoves);
            _ = await service.SaveReviewAsync(new() { UserId = 1, ExamId = 10, Rating = 4, Comment = "Clear questions" });
            _ = await service.SaveReviewAsync(new() { UserId = 1, ExamId = 10, Rating = 5, Comment = "Clear questions, fair timing" });
            Assert.Equal([(1L, 2L)], pointMoves);

            // Hidden by an admin: the points paid go back; shown again: paid again, at the setting of the day.
            _ = await service.ModerateAsync(review.Id, confirm: false, "Spam");
            reviewPoints = 5;
            _ = await service.ModerateAsync(review.Id, confirm: true, null);
            Assert.Equal([(1L, 2L), (1L, -2L), (1L, 5L)], pointMoves);

            // Removing the comment (within the edit window) takes back what was paid.
            _ = await service.SaveReviewAsync(new() { UserId = 1, ExamId = 10, Rating = 5 });
            Assert.Equal((1L, -5L), pointMoves[^1]);
        }

        [Fact]
        public async Task AJunkOrAbusiveCommentIsDroppedButItsRatingIsKept()
        {
            // A keyboard mash is caught without asking the AI.
            var review = (await service.SaveReviewAsync(new() { UserId = 1, ExamId = 10, Rating = 5, Comment = "Hgfdghc" })).Data!;
            Assert.Equal(((byte)5, "notReal"), (review.Rating, review.CommentRemovedReason));
            Assert.Null(review.Comment);
            Assert.NotNull(review.CommentHint);
            Assert.Equal(0, aiCalls);
            Assert.Empty(pointMoves);

            // An abusive one, as the AI judges it.
            review = (await service.SaveReviewAsync(new() { UserId = 1, ExamId = 10, Rating = 4, Comment = "The author is an idiot" })).Data!;
            Assert.Equal(((byte)4, "notAllowed"), (review.Rating, review.CommentRemovedReason));
            Assert.Null(review.Comment);
            Assert.Null((await context.Set<ExamReview>().AsNoTracking().SingleAsync(t => t.Id == review.Id)).Comment);

            // The AI being down never blocks a review.
            Assert.Equal("Fine, AI down though", (await service.SaveReviewAsync(new() { UserId = 1, ExamId = 10, Rating = 4, Comment = "Fine, AI down though" })).Data!.Comment);

            var page = (await service.GetReviewsAsync(10, null, 1, 10)).Data!;
            Assert.Equal((1, 1), (page.Count, page.CommentCount));

            // A short real comment stays.
            var good = (await service.SaveReviewAsync(new() { UserId = 2, ExamId = 10, Rating = 5, Comment = "Good" })).Data!;
            Assert.Equal("Good", good.Comment);
            Assert.Null(good.CommentRemovedReason);
        }

        [Fact]
        public async Task AnAdminEditsACommentOnlyWithTheirAuthenticatorCode()
        {
            var review = (await service.SaveReviewAsync(new() { UserId = 1, ExamId = 10, Rating = 3, Comment = "Clear questions" })).Data!;

            Assert.NotEqual(OperationResult.Succeeded, (await service.EditCommentAsync(review.Id, "Clear", 99, "000000")).OperationResult);
            Assert.NotEqual(OperationResult.Succeeded, (await service.EditCommentAsync(review.Id, "Clear", 99, null)).OperationResult);
            Assert.Equal("Clear questions", (await context.Set<ExamReview>().AsNoTracking().SingleAsync(t => t.Id == review.Id)).Comment);

            Assert.True((await service.EditCommentAsync(review.Id, "  Clear  ", 99, "123456")).Data);
            var stored = await context.Set<ExamReview>().AsNoTracking().SingleAsync(t => t.Id == review.Id);
            Assert.Equal(("Clear", (byte)3, Status.Confirmed), (stored.Comment, stored.Rating, stored.Status));
            Assert.All(codeChecks, t => Assert.Equal(99, t.UserId));

            // Clearing it removes the comment and takes back its points.
            Assert.True((await service.EditCommentAsync(review.Id, " ", 99, "123456")).Data);
            Assert.Null((await context.Set<ExamReview>().AsNoTracking().SingleAsync(t => t.Id == review.Id)).Comment);
            Assert.Equal([(1L, 2L), (1L, -2L)], pointMoves);
            Assert.Equal("notFound", (await service.EditCommentAsync(404, "x", 99, "123456")).Errors!.Single().Reference);
        }

        [Fact]
        public async Task TheReviewStepIsAskedOncePerExamAndPausesForSomeoneWhoKeepsSkipping()
        {
            var now = DateTimeOffset.UtcNow;
            await context.Set<Exam>().AddRangeAsync(
                new Exam { Id = 12, Title = "Chemistry", Status = 1, CreationDate = now, SyncDate = now },
                new Exam { Id = 13, Title = "Physics", Status = 1, CreationDate = now, SyncDate = now },
                new Exam { Id = 14, Title = "Maths", Status = 1, CreationDate = now, SyncDate = now });
            await context.Set<ExamAttempt>().AddRangeAsync(
                new ExamAttempt { Id = 103, UserId = 1, ExamId = 12, Status = 1, CreationDate = now, SyncDate = now },
                new ExamAttempt { Id = 104, UserId = 1, ExamId = 13, Status = 1, CreationDate = now, SyncDate = now },
                new ExamAttempt { Id = 105, UserId = 1, ExamId = 14, Status = 1, CreationDate = now, SyncDate = now });
            _ = await context.SaveChangesAsync();

            // Only someone who finished it is asked, and only about a public exam.
            Assert.Equal("notParticipated", (await service.GetPromptAsync(10, 3)).Data!.Reason);
            Assert.Equal("noResult", (await service.GetPromptAsync(11, 1)).Data!.Reason);
            Assert.Equal("notParticipated", (await service.SkipPromptAsync(10, 3)).Errors!.Single().Reference);

            // Skipped: that exam isn't asked about again, but the next one is.
            Assert.True((await service.GetPromptAsync(10, 1)).Data!.Show);
            Assert.True((await service.SkipPromptAsync(10, 1)).Data);
            Assert.True((await service.SkipPromptAsync(10, 1)).Data);
            Assert.Equal("skipped", (await service.GetPromptAsync(10, 1)).Data!.Reason);
            Assert.True((await service.GetPromptAsync(12, 1)).Data!.Show);

            // A review counts too: reviewed, and with the skip that makes two answers today, so a third exam waits for tomorrow.
            _ = await service.SaveReviewAsync(new() { UserId = 1, ExamId = 12, Rating = 4 });
            Assert.Equal("reviewed", (await service.GetPromptAsync(12, 1)).Data!.Reason);
            Assert.Equal("dailyLimit", (await service.GetPromptAsync(13, 1)).Data!.Reason);

            // Three skips in a row since the last review pause the step for a week from the latest skip.
            context.ChangeTracker.Clear();
            (await context.Set<ExamReview>().SingleAsync(t => t.ExamId == 12)).CreationDate = now.AddDays(-20);
            (await context.Set<ExamReviewPromptSkip>().SingleAsync(t => t.ExamId == 10)).CreationDate = now.AddDays(-30);
            await context.Set<ExamReviewPromptSkip>().AddRangeAsync(
                new ExamReviewPromptSkip { UserId = 1, ExamId = 20, CreationDate = now.AddDays(-12) },
                new ExamReviewPromptSkip { UserId = 1, ExamId = 21, CreationDate = now.AddDays(-10) },
                new ExamReviewPromptSkip { UserId = 1, ExamId = 22, CreationDate = now.AddDays(-3) });
            _ = await context.SaveChangesAsync();
            Assert.Equal("paused", (await service.GetPromptAsync(13, 1)).Data!.Reason);

            // A week after that skip it asks again; a skip before the last review doesn't count.
            (await context.Set<ExamReviewPromptSkip>().SingleAsync(t => t.ExamId == 22)).CreationDate = now.AddDays(-8);
            _ = await context.SaveChangesAsync();
            Assert.True((await service.GetPromptAsync(13, 1)).Data!.Show);
        }

        [Theory]
        [InlineData(true, false, false, 0, null, 0, null)]
        [InlineData(false, false, false, 0, null, 0, "notParticipated")]
        [InlineData(true, true, false, 0, null, 0, "reviewed")]
        [InlineData(true, false, true, 0, null, 0, "skipped")]
        [InlineData(true, false, false, 2, 1, 0, null)]
        [InlineData(true, false, false, 3, 1, 0, "paused")]
        [InlineData(true, false, false, 3, 8, 0, null)]
        [InlineData(true, false, false, 0, null, 2, "dailyLimit")]
        public void TheReviewStepRules(bool finished, bool reviewed, bool skipped, int skipsInARow, int? lastSkipDaysAgo, int answeredToday, string? expected)
        {
            var now = DateTimeOffset.UtcNow;
            DateTimeOffset? lastSkip = lastSkipDaysAgo is int days ? now.AddDays(-days) : null;
            Assert.Equal(expected, ExamReviewPromptRules.WhyNot(finished, reviewed, skipped, skipsInARow, lastSkip, answeredToday, now));
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }
    }
}
