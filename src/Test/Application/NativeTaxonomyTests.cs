namespace GamaEdtech.Test.Application
{

    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.Taxonomy;
    using GamaEdtech.Domain.Entity;

    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    /// <summary>
    /// The lookup lists answered from this backend's tables, by gama-api's old rules (same items, same order, same required
    /// parents), and their admin, which only reads now that the curriculum admin edits them.
    /// </summary>
    public sealed class NativeTaxonomyTests : IDisposable
    {
        private const int Cambridge = 6627;
        private const int Edexcel = 6657;
        private const int Igcse = 22;
        private const int Primary = 6635;
        private const int Maths = 6529;

        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;
        private readonly NativeTaxonomySource native;

        public NativeTaxonomyTests()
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

            native = new(
                new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
                new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => NullLogger<NativeTaxonomySource>.Instance));
        }

        private LegacyTaxonomyAdminService Admin() => new(
            new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
            new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
            new(() => NullLogger<LegacyTaxonomyAdminService>.Instance));

        [Fact]
        public async Task TheListsAreOnlyEditedInTheCurriculumAdmin()
        {
            Seed(new TaxonomyItemDto { Id = Cambridge, Kind = LegacyTaxonomyKinds.Board, Title = "Cambridge", Parent = "" });
            TaxonomyItemEditDto topic = new() { Kind = LegacyTaxonomyKinds.Topic, Title = "**Season 1", ListOrder = 2, Parent = "4164+4165" };
            var admin = Admin();

            Assert.Equal("curriculumNative", (await admin.CreateItemAsync(topic)).Errors!.Single().Reference);
            Assert.Equal("curriculumNative", (await admin.UpdateItemAsync(Cambridge, topic)).Errors!.Single().Reference);
            Assert.Equal("curriculumNative", (await admin.RemoveItemAsync(Cambridge)).Errors!.Single().Reference);

            // Reading is fine.
            Assert.Equal([Cambridge], (await admin.GetItemsAsync(LegacyTaxonomyKinds.Board, null, null, false, 1, 50)).Data!.Items.Select(t => t.Id));
        }

        [Theory]
        [InlineData("6627", new[] { "6627" })]
        [InlineData("6627+6657+6658", new[] { "6627", "6657", "6658" })]
        [InlineData("0,6635+3,6635", new[] { "0,6635", "3,6635" })]
        [InlineData("", new string[0])]
        [InlineData(null, new string[0])]
        public void ParentFieldSplitsLikeGamaApisFilter(string? parent, string[] keys) =>
            Assert.Equal(keys, ContentFields.ParentKeys(parent));

        [Fact]
        public async Task ListsFollowGamaApisRules()
        {
            Seed(
                Item(Cambridge, LegacyTaxonomyKinds.Board, "Cambridge", 0),
                Item(Edexcel, LegacyTaxonomyKinds.Board, "Edexcel", 1),
                Item(9999, LegacyTaxonomyKinds.Board, "Old board", 2, deleted: true),
                Item(Igcse, LegacyTaxonomyKinds.Grade, "IGCSE", 3, $"{Cambridge}"),
                Item(Primary, LegacyTaxonomyKinds.Grade, " Primary", 1, $"{Cambridge}"),
                Item(310, LegacyTaxonomyKinds.Classification, "Worksheets", 0, $"{Cambridge}+{Edexcel}"),
                Item(Maths, LegacyTaxonomyKinds.Subject, "Checkpoint Mathematics (0096)", 1, $"0,{Primary}"),
                Item(6530, LegacyTaxonomyKinds.Subject, "In a course", 1, $"5,{Primary}"),
                Item(10401, LegacyTaxonomyKinds.Topic, "Number", 1, $"{Maths}"));

            var boards = await native.GetTypeItemsAsync(new() { Type = "section" });
            Assert.Equal([Cambridge, Edexcel], boards.Data!.Select(t => t.Id));

            // Ordered by list order, not by id; the title is trimmed only for the MCP options, as gama-api's proxy does.
            var grades = await native.GetTypeItemsAsync(new() { Type = "base", SectionId = Cambridge });
            Assert.Equal([Primary, Igcse], grades.Data!.Select(t => t.Id));
            var gradeOptions = await native.GetExamOptionsAsync(new() { SecretKey = "x", Kind = "grade", ParentId = Cambridge });
            Assert.Equal("Primary", gradeOptions.Data!.First().Title);

            // An item with several parents is under each of them.
            _ = Assert.Single((await native.GetTypeItemsAsync(new() { Type = "test_type", SectionId = Edexcel })).Data!);

            // A subject's parent is "course,grade"; no course means course 0.
            var subjects = await native.GetExamOptionsAsync(new() { SecretKey = "x", Kind = "subject", ParentId = Primary });
            Assert.Equal([Maths], subjects.Data!.Select(t => t.Id));
            var inCourse = await native.GetExamOptionsAsync(new() { SecretKey = "x", Kind = "subject", ParentId = Primary, CourseId = 5 });
            Assert.Equal([6530], inCourse.Data!.Select(t => t.Id));

            Assert.Equal([10401], (await native.GetExamOptionsAsync(new() { SecretKey = "x", Kind = "topic", ParentId = Maths })).Data!.Select(t => t.Id));
        }

        [Theory]
        [InlineData("base")]
        [InlineData("course")]
        [InlineData("lesson")]
        [InlineData("topic")]
        public async Task AListWithoutItsParentFailsAsGamaApiDoes(string type)
        {
            var result = await native.GetTypeItemsAsync(new() { Type = type });

            Assert.Equal(OperationResult.Failed, result.OperationResult);
        }

        private static readonly System.Text.Json.JsonSerializerOptions Unescaped = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        [Fact]
        public async Task TheWebsitesTypeListsAreGamaApisItems()
        {
            LegacyTaxonomyItem Row(int id, short kind, string title, int order, string parent, string? metadata = null, bool? isPaper = null, string? parent2 = null) => new()
            {
                Id = id,
                Kind = kind,
                Title = title,
                ListOrder = order,
                Parent = parent,
                Parent2 = parent2,
                Metadata = metadata,
                IsPaper = isPaper,
                SyncDate = DateTimeOffset.UtcNow,
                Parents = [.. ContentFields.ParentKeys(parent).Select(t => new LegacyTaxonomyItemParent { ParentKey = t })],
            };
            await context.Set<LegacyTaxonomyItem>().AddRangeAsync(
                Row(Cambridge, LegacyTaxonomyKinds.Board, "Cambridge", 0, ""),
                Row(1, LegacyTaxonomyKinds.Board, "A school board", 1, ""),
                Row(310, LegacyTaxonomyKinds.Classification, "Worksheets", 0, "6627+6657", isPaper: false),
                Row(6320, LegacyTaxonomyKinds.Classification, "Paper 1", 11, "6627", """{"is_paper":true}""", isPaper: true),
                Row(6321, LegacyTaxonomyKinds.Classification, "Paper 2", 12, "6627+6657", """{"is_paper":true}""", isPaper: true),
                Row(4190, LegacyTaxonomyKinds.Subject, "Mathematics (9709)", 70, "0,4161", """{"code":""}""", parent2: "0"),
                Row(4265, LegacyTaxonomyKinds.Topic, "**AS Level", 1, "4164", """{"season":true}"""));
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            async Task<string> ListAsync(string query) => (await native.GetTypeListAsync(query)).Data!.ToJsonString(Unescaped);

            // As gama-api's live answers: every column as text, plus each list's own fields.
            Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(
                System.Text.Json.Nodes.JsonNode.Parse("""[{"id":"4190","master_":"4","list_order":"70","title":"Mathematics (9709)","parent":"0,4161","parent2":"0","test_link":null,"book_link":null,"metadata":"{\"code\":\"\"}","bit_delete":"0"}]"""),
                (await native.GetTypeListAsync("type=lesson&base_id=4161")).Data));
            Assert.Equal(string.Empty, (string?)NativeTaxonomySource.ListItem(new() { Id = 6028, Kind = LegacyTaxonomyKinds.Subject, Title = "x", Parent = "0,6026" })["metadata"]);
            Assert.Equal("""[{"id":"4265","master_":"11","list_order":"1","title":"AS Level","parent":"4164","season":true}]""", await ListAsync("type=topic&lesson_id=4164"));
            Assert.Equal("""{"id":"310","master_":"6","list_order":"0","title":"Worksheets","parent":"6627+6657","is_paper":false}""",
                (await native.GetTypeListAsync("type=test_type&section_id=6627")).Data![0]!.ToJsonString(Unescaped));
            Assert.Equal("""[{"id":"6320","master_":"6","list_order":"11","title":"Paper 1","parent":"6627"}]""", await ListAsync("type=test_type&section_id=6627&is_paper=1"));

            // is_school keeps the school boards, or the rest.
            Assert.Equal("""[{"id":"1","master_":"1","list_order":"1","title":"A school board","parent":""}]""", await ListAsync("type=section&is_school=1"));
            Assert.Contains("6627", await ListAsync("type=section&is_school=0"), StringComparison.Ordinal);

            Assert.Equal(OperationResult.Failed, (await native.GetTypeListAsync("type=base")).OperationResult);
            Assert.Equal(OperationResult.NotValid, (await native.GetTypeListAsync("type=school_type")).OperationResult);
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        private static TaxonomyItemDto Item(int id, short kind, string title, int order, string parent = "", bool deleted = false, bool? season = null) => new()
        {
            Id = id,
            Kind = kind,
            Title = title,
            ListOrder = order,
            Parent = parent,
            IsSeason = season,
            Metadata = deleted ? "deleted" : null,
        };

        private void Seed(params TaxonomyItemDto[] items)
        {
            foreach (var item in items)
            {
                _ = context.Set<LegacyTaxonomyItem>().Add(new()
                {
                    Id = item.Id,
                    Kind = item.Kind,
                    Title = item.Title,
                    ListOrder = item.ListOrder,
                    Parent = item.Parent,
                    IsDeleted = item.Metadata == "deleted",
                    SyncDate = DateTimeOffset.UtcNow,
                    Parents = [.. LegacyTaxonomyService(item.Parent)],
                });
            }

            _ = context.SaveChanges();
            context.ChangeTracker.Clear();

            static IEnumerable<LegacyTaxonomyItemParent> LegacyTaxonomyService(string? parent) =>
                ContentFields.ParentKeys(parent).Select(t => new LegacyTaxonomyItemParent { ParentKey = t });
        }
    }
}
