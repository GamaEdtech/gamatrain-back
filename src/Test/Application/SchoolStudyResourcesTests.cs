namespace GamaEdtech.Test.Application
{
    using System.Text.Json.Nodes;

    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.Caching;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.Interface;

    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    using Fake = GamaEdtech.Test.ExamImport.McpSignOutTests.Fake;
    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    /// <summary>
    /// A school page's study resources: only published items of the school's enabled boards, a tab only with 5 or more of
    /// them, a stable pick per school, and no cache entry for a school with nothing to show.
    /// </summary>
    public sealed class SchoolStudyResourcesTests : IDisposable
    {
        private const long SchoolWithBoards = 5;
        private const long SchoolWithoutBoards = 6;
        private const long DeletedSchool = 7;

        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;
        private readonly Dictionary<string, object?> cache = [];
        private readonly List<string> rowCalls = [];

        public SchoolStudyResourcesTests()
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
            Seed();
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        [Fact]
        public void APickIsStableForASchoolAndSpreadAcrossSchools()
        {
            List<long> pool = [.. Enumerable.Range(1, 60).Select(t => (long)t)];

            var first = SchoolStudyResources.Pick(pool, 42);
            var again = SchoolStudyResources.Pick([.. pool.AsEnumerable().Reverse()], 42);

            Assert.Equal(5, first.Count);
            Assert.Equal(first, again);
            Assert.Equal(5, first.Distinct().Count());
            // Different schools get different picks from the same pool.
            var picks = Enumerable.Range(1, 20).Select(t => string.Join(',', SchoolStudyResources.Pick(pool, t))).ToHashSet();
            Assert.True(picks.Count > 15);
        }

        [Fact]
        public async Task ExamsComeFirstThenTutorialsStudyMaterialsAndPapers()
        {
            // Enough of every kind for a tab: two more public exams (6; statuses 5 and 7 are public like 1, a draft isn't),
            // 5 tutorials and 5 study materials, next to the 6 papers.
            var now = DateTimeOffset.UtcNow;
            await context.Set<Exam>().AddRangeAsync(
                new Exam { Id = 5, Title = "Exam 5", Status = 5, CurriculumBoardId = 1, CreationDate = now },
                new Exam { Id = 6, Title = "Exam 6", Status = 7, CurriculumBoardId = 1, CreationDate = now },
                new Exam { Id = 7, Title = "Draft", Status = 0, CurriculumBoardId = 1, CreationDate = now });
            await context.Set<Tutorial>().AddRangeAsync(Enumerable.Range(1, 5).Select(t =>
                new Tutorial { Id = t, Title = $"Tutorial {t}", Status = TutorialStatus.Confirmed, CurriculumBoardId = 1, CreationDate = now }));
            await context.Set<PastPaper>().AddRangeAsync(Enumerable.Range(40, 5).Select(t => new PastPaper
            {
                Id = t,
                Title = $"Notes {t}",
                IsPaper = false,
                Status = PastPaperStatus.Confirmed,
                CurriculumBoardId = 1,
                CreationDate = now,
                SyncDate = now,
            }));
            _ = await context.SaveChangesAsync();

            var result = await Service().GetSchoolResourcesAsync(SchoolWithBoards);

            var tabs = result.Data!["boards"]![0]!["tabs"]!.AsArray().Select(t => (string?)t!["type"]).ToList();
            Assert.Equal(["exam", "tutorial", "study-materials", "paper"], tabs);
            Assert.Equal(6, (int)result.Data!["boards"]![0]!["tabs"]![0]!["total"]!);
        }

        [Fact]
        public async Task OnlyTabsWithFiveOrMorePublishedItemsOfEnabledBoardsAreShown()
        {
            var result = await Service().GetSchoolResourcesAsync(SchoolWithBoards);

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            var boards = result.Data!["boards"]!.AsArray();
            // The hidden board is left out; Cambridge has 6 published papers (the pending and deleted ones don't count) and
            // only 4 exams, so only its paper tab is shown.
            var board = Assert.Single(boards)!;
            Assert.Equal(6627, (int)board["code"]!);
            var tab = Assert.Single(board["tabs"]!.AsArray())!;
            Assert.Equal(("paper", 6), ((string?)tab["type"], (int)tab["total"]!));
            var items = tab["items"]!.AsArray().Select(t => (long)t!["id"]!).ToList();
            Assert.Equal(5, items.Count);
            Assert.All(items, t => Assert.InRange(t, 1, 6));
        }

        [Fact]
        public async Task TheSameSchoolGetsTheSameItemsFromTheCache()
        {
            var service = Service();

            var first = await service.GetSchoolResourcesAsync(SchoolWithBoards);
            var calls = rowCalls.Count;
            var second = await service.GetSchoolResourcesAsync(SchoolWithBoards);

            Assert.Equal(first.Data!.ToJsonString(), second.Data!.ToJsonString());
            Assert.Equal(calls, rowCalls.Count);
            Assert.Contains("Search:v1:school:5", cache.Keys);
            Assert.Contains("Search:v1:boardPool:1:paper", cache.Keys);
        }

        [Theory]
        [InlineData(SchoolWithoutBoards)]
        [InlineData(DeletedSchool)]
        [InlineData(99999)]
        [InlineData(-1)]
        public async Task ASchoolWithNothingToShowIsEmptyAndNotCached(long schoolId)
        {
            var result = await Service().GetSchoolResourcesAsync(schoolId);

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.Empty(result.Data!["boards"]!.AsArray());
            Assert.Empty(cache);
            Assert.Empty(rowCalls);
        }

        [Fact]
        public async Task AFailedRowLoadFailsTheAnswerSoItIsNotCached()
        {
            var result = await Service(failRows: true).GetSchoolResourcesAsync(SchoolWithBoards);

            Assert.Equal(OperationResult.Failed, result.OperationResult);
            Assert.DoesNotContain("Search:v1:school:5", cache.Keys);
        }

        private SearchService Service(bool failRows = false) => new(
            new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
            new(() => new HttpContextAccessor()),
            new(() => null!),
            new(() => NullLogger<SearchService>.Instance),
            new(() => Fake.Create<ICacheProvider>(new()
            {
                ["GetAsync"] = args => Task.FromResult(cache.TryGetValue((string)args[0]!, out var value) ? value as JsonObject : null),
                ["SetAsync"] = args =>
                {
                    cache[(string)args[0]!] = args[1];
                    return Task.CompletedTask;
                },
            })),
            new(() => Fake.Create<IPastPaperSource>(new() { ["GetPaperRowsAsync"] = args => RowsAsync("papers", args, failRows) })),
            new(() => Fake.Create<IExamSource>(new() { ["GetExamRowsAsync"] = args => RowsAsync("exams", args, failRows) })),
            new(() => Fake.Create<ITutorialSource>(new() { ["GetTutorialRowsAsync"] = args => RowsAsync("tutorials", args, failRows) })),
            new(() => Fake.Create<ITaxonomySource>([])));

        // A source's rows: one per id asked for, in that order.
        private Task<ResultData<JsonArray>> RowsAsync(string kind, object?[] args, bool fail)
        {
            rowCalls.Add(kind);
            return Task.FromResult(fail
                ? new ResultData<JsonArray>(OperationResult.Failed) { Errors = [new() { Message = "down" }] }
                : new ResultData<JsonArray>(OperationResult.Succeeded)
                {
                    Data = [.. ((IReadOnlyList<long>)args[0]!).Select(t => (JsonNode)new JsonObject { ["id"] = t })],
                });
        }

        private void Seed()
        {
            var now = DateTimeOffset.UtcNow;
            context.Set<CurriculumBoard>().AddRange(
                new CurriculumBoard { Id = 1, LegacyId = 6627, Slug = "cambridge", Name = "Cambridge", IsEnabled = true, ListOrder = 0, CreationDate = now },
                new CurriculumBoard { Id = 2, LegacyId = 9999, Slug = "hidden", Name = "Hidden", IsEnabled = false, ListOrder = 1, CreationDate = now });
            context.Set<School>().AddRange(
                new School { Id = SchoolWithBoards, Name = "Al-Noor", CreationDate = now, CreationUserId = 1 },
                new School { Id = SchoolWithoutBoards, Name = "No board", CreationDate = now, CreationUserId = 1 },
                new School { Id = DeletedSchool, Name = "Gone", IsDeleted = true, CreationDate = now, CreationUserId = 1 });
            context.Set<SchoolQualification>().AddRange(
                new SchoolQualification { Id = 1, SchoolId = SchoolWithBoards, BoardId = 1, CreationDate = now },
                new SchoolQualification { Id = 2, SchoolId = SchoolWithBoards, BoardId = 2, CreationDate = now },
                new SchoolQualification { Id = 3, SchoolId = DeletedSchool, BoardId = 1, CreationDate = now });

            // Six published Cambridge papers, one pending, one deleted, and plenty on the hidden board.
            context.Set<PastPaper>().AddRange(Enumerable.Range(1, 6).Select(t => Paper(t, 1, PastPaperStatus.Confirmed)));
            context.Set<PastPaper>().AddRange(Paper(7, 1, PastPaperStatus.Pending), Paper(8, 1, PastPaperStatus.Confirmed, deleted: true));
            context.Set<PastPaper>().AddRange(Enumerable.Range(20, 6).Select(t => Paper(t, 2, PastPaperStatus.Confirmed)));

            // Four confirmed Cambridge exams: one short of a tab.
            context.Set<Exam>().AddRange(Enumerable.Range(1, 4).Select(t => new Exam { Id = t, Title = $"Exam {t}", Status = 1, CurriculumBoardId = 1, CreationDate = now }));
            _ = context.SaveChanges();
            context.ChangeTracker.Clear();

            PastPaper Paper(long id, int board, PastPaperStatus status, bool deleted = false) => new()
            {
                Id = id,
                Title = $"Paper {id}",
                IsPaper = true,
                Status = status,
                IsDeleted = deleted,
                CurriculumBoardId = board,
                CreationDate = now,
                SyncDate = now,
            };
        }
    }
}
