namespace GamaEdtech.Test.Application
{
    using System.Globalization;
    using System.Text.Json.Nodes;

    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.Exam;
    using GamaEdtech.Data.Dto.Provider.Core;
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
    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    /// <summary>
    /// An exam with written questions (docs/business/exams-and-content.md, "Written questions"): a short answer equal to its worked
    /// answer is marked by code, other written answers wait for the student's own marks, a drawing question isn't marked, and the
    /// stored score, XP and the leaderboard only ever see what code marked. The ids and names here are made up.
    /// </summary>
    public sealed class NativeExamWrittenTests : IDisposable
    {
        private const int Physics = 6347;
        private const long Choice = 77460;
        private const long Short = 77461;
        private const long Explain = 77462;
        private const long Draw = 77463;
        private const long Blank = 77464;

        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;
        private readonly NativeExamSource source;

        public NativeExamWrittenTests()
        {
            Environment.SetEnvironmentVariable("Test", "True");

            ServiceCollection services = new();
            _ = services.AddLogging();
            _ = services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["EnableAudit"] = bool.FalseString,
            }).Build());
            _ = services.AddSingleton<IHttpContextAccessor, HttpContextAccessor>();
            _ = services.AddSingleton<TestApplicationDBContext>();
            _ = services.AddSingleton<IEntityContext>(provider => provider.GetRequiredService<TestApplicationDBContext>());
            _ = services.AddTransient(typeof(IRepository<,>), typeof(GenericEntityRepository<,>));
            _ = services.AddSingleton<IUnitOfWorkProvider, UnitOfWorkProvider>();
            serviceProvider = services.BuildServiceProvider();
            context = serviceProvider.GetRequiredService<TestApplicationDBContext>();

            source = new(
                new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
                new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => NullLogger<NativeExamSource>.Instance),
                new(CdnFake.Create),
                new(() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Migration:PastPapers:FallbackOwnerUserId"] = "56" }).Build()));
            Seed();
        }

        [Fact]
        public async Task AStartSaysHowEachQuestionIsMarked()
        {
            var tests = (await source.StartExamAsync(new() { ExamId = 2600, SecretKey = null, UserId = 57 })).Data!["tests"]!.AsArray();

            Assert.Equal(["auto", "self", "self", "none", "self"], tests.Select(t => (string?)t!["marked_by"]));
            Assert.Equal([1, 2, 3, 2, 1], tests.Select(t => (int)t!["marks"]!));
            Assert.All(tests, t => Assert.False(t!.AsObject().ContainsKey("mark_points") || t.AsObject().ContainsKey("answer_full")));
        }

        [Fact]
        public async Task CodeMarksWhatItCanAndTheStudentMarksTheRest()
        {
            var startId = await StartAsync();

            // The choice is right (1), the short answer equals the worked answer "5 m/s" (2), the explanation and the blank wait
            // for the student, and the drawing isn't answered online: 3 of 7 marks.
            var ended = await source.EndExamAsync(new()
            {
                ExamId = 2600,
                SecretKey = "t",
                UserId = 57,
                Body = new()
                {
                    ["startID"] = startId,
                    ["answers"] = new JsonObject
                    {
                        [$"{Choice}"] = 2,
                        [$"{Short}"] = 5,
                        [$"{Explain}"] = new JsonObject { ["text"] = "F = ma so 3 x 4 = 12" },
                        [$"{Blank}"] = "respiration",
                        [$"{Draw}"] = "ignored",
                    },
                },
            });
            Assert.Equal(OperationResult.Succeeded, ended.OperationResult);
            context.ChangeTracker.Clear();
            Assert.Equal("42.9", (await context.Set<ExamAttempt>().SingleAsync(t => t.Id == startId)).ResultScore);
            var sheet = ExamMarking.ReadSheet((await context.Set<ExamAnswerSheet>().SingleAsync(t => t.AttemptId == startId)).Answers);
            Assert.Equal((2, ExamMarking.Auto, 2), (sheet.Choices[Choice], sheet.Written[Short].By, sheet.Written[Short].Awarded!.Value));
            Assert.False(sheet.Written.ContainsKey(Draw));

            var page = await ResultAsync(startId);
            var total = page["answerStats"]!["total"]!;
            Assert.Equal((5, 2, 0, 0, 2, 1, 42.9m), ((int)total["num"]!, (int)total["true"]!, (int)total["false"]!, (int)total["noAnswer"]!,
                (int)total["toMark"]!, (int)total["notMarked"]!, (decimal)total["percent"]!));
            var explain = Question(page, Explain);
            Assert.Equal(("self", null, "F = ma so 3 x 4 = 12", 3), ((string?)explain["marked_by"], (decimal?)explain["awarded"], (string?)explain["user_text"], explain["mark_points"]!.AsArray().Count));
            Assert.Equal(("auto", 2m, "right"), ((string?)Question(page, Short)["marked_by"], (decimal?)Question(page, Short)["awarded"], (string?)Question(page, Short)["outcome"]));
            Assert.Equal("none", (string?)Question(page, Draw)["marked_by"]);

            // The student ticks two of the explanation's three points (an unknown id doesn't count) and gives the blank its mark.
            var marked = await source.SelfMarkAsync(new()
            {
                ResultId = startId,
                UserId = 57,
                Questions = [new() { QuestionId = Explain, Points = [1, 3, 99] }, new() { QuestionId = Blank, Awarded = 1 }],
            });
            Assert.Equal(OperationResult.Succeeded, marked.OperationResult);
            total = marked.Data!["answerStats"]!["total"]!;
            Assert.Equal((3m, 6m, 85.7m, 2), ((decimal)total["marks"]!["self"]!, (decimal)total["marks"]!["earned"]!, (decimal)total["markedPercent"]!, (int)total["selfMarked"]!));
            Assert.Equal((2m, "[1,3]"), ((decimal?)Question(marked.Data, Explain)["awarded"], Question(marked.Data, Explain)["points_met"]!.ToJsonString()));

            // Self marks never reach the stored score or what XP is paid for (the right answers and the code-marked percent).
            Assert.Equal((2, 42.9m), ((int)total["true"]!, (decimal)total["percent"]!));
            context.ChangeTracker.Clear();
            Assert.Equal("42.9", (await context.Set<ExamAttempt>().SingleAsync(t => t.Id == startId)).ResultScore);
            var detail = ExamResultPageReader.Read(marked.Data)!;
            Assert.Equal((2, 42.9), (detail.Stats.Valid, detail.Stats.Percent));
        }

        [Fact]
        public async Task OnlyTheStudentMarksOnlyTheirWaitingAnswersWithinTheirMarks()
        {
            var startId = await StartAsync();
            _ = await source.EndExamAsync(new()
            {
                ExamId = 2600,
                SecretKey = "t",
                UserId = 57,
                Body = new() { ["startID"] = startId, ["answers"] = new JsonObject { [$"{Short}"] = "7", [$"{Explain}"] = "because", [$"{Blank}"] = "x" } },
            });

            async Task<string?> RefusalAsync(long userId, ExamSelfMarkRequestDto.QuestionMark mark) =>
                (await source.SelfMarkAsync(new() { ResultId = startId, UserId = userId, Questions = [mark] })).Errors?.Single().Reference;

            // The exam's owner sees the result but doesn't mark it.
            Assert.Equal("accessDenied", await RefusalAsync(56, new() { QuestionId = Blank, Awarded = 1 }));
            Assert.Equal("wrongRequest", await RefusalAsync(57, new() { QuestionId = Blank, Awarded = 2 }));
            Assert.Equal("wrongRequest", await RefusalAsync(57, new() { QuestionId = Choice, Awarded = 1 }));
            Assert.Equal("requiredField", await RefusalAsync(57, new() { QuestionId = Explain, Awarded = 3 }));

            // A wrong short answer ("7" for "5 m/s") is the student's to mark, and marks can be changed.
            Assert.Null(await RefusalAsync(57, new() { QuestionId = Short, Awarded = 2 }));
            Assert.Null(await RefusalAsync(57, new() { QuestionId = Short, Awarded = 0 }));
            Assert.Equal(0m, (decimal?)Question(await ResultAsync(startId), Short)["awarded"]);
            Assert.Equal("noResult", (await source.SelfMarkAsync(new() { ResultId = 999999, UserId = 57, Questions = [] })).Errors!.Single().Reference);
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        private static JsonObject Question(JsonObject page, long id) =>
            page["result"]!.AsArray().Single(t => (string?)t!["id"] == id.ToString(CultureInfo.InvariantCulture))!.AsObject();

        private async Task<long> StartAsync() =>
            long.Parse((string)(await source.StartExamAsync(new() { ExamId = 2600, SecretKey = null, UserId = 57 })).Data!["startID"]!, CultureInfo.InvariantCulture);

        private async Task<JsonObject> ResultAsync(long startId) =>
            (await source.GetExamResultPageAsync(new() { ExamId = startId, SecretKey = null, UserId = 57 })).Data!;

        private void Seed()
        {
            _ = new Curriculum.CurriculumFixture(context).Syllabus(Physics, "Physics", 0);
            context.Set<ApplicationUser>().AddRange(
                new ApplicationUser { Id = 56, UserName = "u56", NormalizedUserName = "U56", FirstName = "Marila", ProfileVisibility = ProfileVisibility.Private, Enabled = true },
                new ApplicationUser { Id = 57, UserName = "u57", NormalizedUserName = "U57", FirstName = "Ada", CoreId = 5138, ProfileVisibility = ProfileVisibility.Private, Enabled = true });
            _ = context.Set<Exam>().Add(new()
            {
                Id = 2600,
                CoreOwnerId = 1718,
                OwnerUserId = 56,
                PlaceInput = new(null, null, Physics),
                Type = 35,
                Title = "Forces, written",
                QuestionIds = $"{Choice},{Short},{Explain},{Draw},{Blank}",
                QuestionCount = 5,
                DurationMinutes = 45,
                ScoreType = 1,
                Code = "WrtnQs",
                Status = 1,
                CreationDate = DateTimeOffset.UtcNow,
                SyncDate = DateTimeOffset.UtcNow,
            });
            static ExamQuestion Question(long id, byte type, byte? marks = null) => new()
            {
                Id = id,
                Code = $"q{id}",
                PlaceInput = new(null, null, Physics),
                Type = type,
                Marks = marks,
                Question = $"<p>Question {id}</p>",
                Status = 1,
                CreationDate = DateTimeOffset.UtcNow,
                SyncDate = DateTimeOffset.UtcNow,
            };
            var choice = Question(Choice, 1);
            (choice.AnswerA, choice.AnswerB, choice.AnswerC, choice.AnswerD, choice.TrueAnswer) = ("A", "B", "C", "D", 2);
            var shortAnswer = Question(Short, 32, 2);
            shortAnswer.AnswerFull = "<p>5 m/s</p>";
            var explain = Question(Explain, 2, 3);
            explain.AnswerFull = "<p>F = ma = 12 N</p>";
            explain.MarkPoints = ExamMarking.PointsJson([("uses F = ma", 1), ("substitutes 3 and 4", 1), ("12 N", 1)]);
            var draw = Question(Draw, 2, 2);
            draw.NotMarkedOnline = true;
            var blank = Question(Blank, 16);
            blank.AnswerFull = "<p>photosynthesis</p>";
            context.Set<ExamQuestion>().AddRange(choice, shortAnswer, explain, draw, blank);

            // A copied attempt of another exam: new ones continue above its id.
            _ = context.Set<ExamAttempt>().Add(new() { Id = 1830, CoreUserId = 5138, UserId = 57, ExamId = 1906, Status = 1, ResultScore = "70", CreationDate = DateTimeOffset.UtcNow.AddDays(-1), SyncDate = DateTimeOffset.UtcNow });
            _ = context.SaveChanges();
            context.ChangeTracker.Clear();
        }
    }
}
