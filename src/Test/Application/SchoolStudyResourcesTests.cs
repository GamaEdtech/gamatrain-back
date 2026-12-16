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
    /// A school page's study resources: each tab is its board's own search list (the "See all" page's), shown only with 5 or
    /// more items, in the order exams, tutorials, study materials, papers; only the school's enabled boards; a stable pick per
    /// school; and no cache entry for a school with nothing to show.
    /// </summary>
    public sealed class SchoolStudyResourcesTests : IDisposable
    {
        private const long SchoolWithBoards = 5;
        private const long SchoolWithoutBoards = 6;
        private const long DeletedSchool = 7;
        private const int Cambridge = 6627;
        private const int Hidden = 9999;

        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;
        private readonly Dictionary<string, object?> cache = [];
        private readonly List<string> searches = [];

        // What each search answers: its total and how many rows its first page has, by "kind:query".
        private readonly Dictionary<string, (int Total, int Rows)> answers = new()
        {
            [$"exams:section={Cambridge}&page=1&perpage=50"] = (174, 50),
            [$"tutorials:section={Cambridge}&page=1&perpage=50"] = (3, 3),
            [$"papers:section={Cambridge}&page=1&perpage=50&is_paper=false"] = (7, 7),
            [$"papers:section={Cambridge}&page=1&perpage=50&is_paper=true"] = (784, 50),
        };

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
            List<JsonNode?> pool = [.. Enumerable.Range(1, 50).Select(t => (JsonNode?)Row(t))];

            var first = Ids(SchoolStudyResources.Pick(pool, 42));
            var again = Ids(SchoolStudyResources.Pick([.. pool.AsEnumerable().Reverse()], 42));

            Assert.Equal(5, first.Count);
            Assert.Equal(first, again);
            Assert.Equal(5, first.Distinct().Count());
            // Different schools get different picks from the same pool.
            var picks = Enumerable.Range(1, 20).Select(t => string.Join(',', Ids(SchoolStudyResources.Pick(pool, t)))).ToHashSet();
            Assert.True(picks.Count > 15);
        }

        [Fact]
        public void APickReadsIdsWrittenAsNumbersOrStringsAndSkipsRowsWithout()
        {
            List<JsonNode?> pool = [new JsonObject { ["id"] = 1 }, new JsonObject { ["id"] = "2" }, new JsonObject { ["title"] = "no id" }, null];

            Assert.Equal([1L, 2L], Ids(SchoolStudyResources.Pick(pool, 7)).Order());
        }

        [Fact]
        public async Task EachTabIsItsBoardsSearchListWithFiveOrMoreItemsExamsFirst()
        {
            var result = await Service().GetSchoolResourcesAsync(SchoolWithBoards);

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            // The hidden board is never searched or listed.
            var board = Assert.Single(result.Data!["boards"]!.AsArray())!;
            Assert.Equal(Cambridge, (int)board["code"]!);
            Assert.DoesNotContain(searches, t => t.Contains($"section={Hidden}", StringComparison.Ordinal));

            // Tutorials (3) are left out; the totals are the searches' own.
            var tabs = board["tabs"]!.AsArray().Select(t => ((string?)t!["type"], (int)t["total"]!, t["items"]!.AsArray().Count)).ToList();
            Assert.Equal([("exam", 174, 5), ("study-materials", 7, 5), ("paper", 784, 5)], tabs);
        }

        [Fact]
        public async Task TheSameSchoolGetsTheSameItemsAndBoardSearchesAreShared()
        {
            var service = Service();

            var first = await service.GetSchoolResourcesAsync(SchoolWithBoards);
            var count = searches.Count;
            var second = await service.GetSchoolResourcesAsync(SchoolWithBoards);
            _ = cache.Remove("Search:v2:school:5");
            var third = await service.GetSchoolResourcesAsync(SchoolWithBoards);

            Assert.Equal(first.Data!.ToJsonString(), second.Data!.ToJsonString());
            Assert.Equal(first.Data!.ToJsonString(), third.Data!.ToJsonString());
            // The second answer came from the school's cache entry, the third from the board's: no search ran again.
            Assert.Equal(4, count);
            Assert.Equal(count, searches.Count);
            Assert.Contains($"Search:v1:schoolPool:{Cambridge}:exam", cache.Keys);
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
            Assert.Empty(searches);
        }

        [Fact]
        public async Task AFailedSearchFailsTheAnswerSoItIsNotCached()
        {
            var result = await Service(failSearches: true).GetSchoolResourcesAsync(SchoolWithBoards);

            Assert.Equal(OperationResult.Failed, result.OperationResult);
            Assert.Empty(cache);
        }

        private static JsonObject Row(long id) => new() { ["id"] = id.ToString(System.Globalization.CultureInfo.InvariantCulture), ["title"] = $"Item {id}" };

        private static List<long> Ids(IEnumerable<JsonNode> rows) => [.. rows.Select(t => long.Parse(t["id"]!.ToString(), System.Globalization.CultureInfo.InvariantCulture))];

        private SearchService Service(bool failSearches = false) => new(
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
            new(() => Fake.Create<IPastPaperSource>(new() { ["SearchPapersAsync"] = args => SearchAsync("papers", (string)args[0]!, failSearches) })),
            new(() => Fake.Create<IExamSource>(new() { ["SearchExamsAsync"] = args => SearchAsync("exams", (string)args[0]!, failSearches) })),
            new(() => Fake.Create<ITutorialSource>(new() { ["SearchTutorialsAsync"] = args => SearchAsync("tutorials", (string)args[0]!, failSearches) })),
            new(() => Fake.Create<ITaxonomySource>([])));

        // A search's answer in the searches' shape: its total as a string and its first page's rows.
        private Task<ResultData<JsonObject>> SearchAsync(string kind, string query, bool fail)
        {
            var key = $"{kind}:{query}";
            searches.Add(key);
            if (fail)
            {
                return Task.FromResult(new ResultData<JsonObject>(OperationResult.Failed) { Errors = [new() { Message = "down" }] });
            }

            var (total, rows) = answers.GetValueOrDefault(key);
            var offset = kind.Length * 1000;
            return Task.FromResult(new ResultData<JsonObject>(OperationResult.Succeeded)
            {
                Data = new()
                {
                    ["num"] = total.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ["list"] = new JsonArray([.. Enumerable.Range(1, rows).Select(t => (JsonNode)Row(offset + t))]),
                },
            });
        }

        private void Seed()
        {
            var now = DateTimeOffset.UtcNow;
            context.Set<CurriculumBoard>().AddRange(
                new CurriculumBoard { Id = 1, LegacyId = Cambridge, Slug = "cambridge", Name = "Cambridge", IsEnabled = true, ListOrder = 0, CreationDate = now },
                new CurriculumBoard { Id = 2, LegacyId = Hidden, Slug = "hidden", Name = "Hidden", IsEnabled = false, ListOrder = 1, CreationDate = now });
            context.Set<School>().AddRange(
                new School { Id = SchoolWithBoards, Name = "Al-Noor", CreationDate = now, CreationUserId = 1 },
                new School { Id = SchoolWithoutBoards, Name = "No board", CreationDate = now, CreationUserId = 1 },
                new School { Id = DeletedSchool, Name = "Gone", IsDeleted = true, CreationDate = now, CreationUserId = 1 });
            context.Set<SchoolQualification>().AddRange(
                new SchoolQualification { Id = 1, SchoolId = SchoolWithBoards, BoardId = 1, CreationDate = now },
                new SchoolQualification { Id = 2, SchoolId = SchoolWithBoards, BoardId = 2, CreationDate = now },
                new SchoolQualification { Id = 3, SchoolId = DeletedSchool, BoardId = 1, CreationDate = now });
            _ = context.SaveChanges();
            context.ChangeTracker.Clear();
        }
    }
}
