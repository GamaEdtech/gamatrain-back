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
    /// The website's lookup lists, answered from the curriculum by old id with gama-api's fields and required parents, and the
    /// old lists' admin, which only reads now that the curriculum admin edits them.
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

        // The curriculum, each row with its old id: Cambridge (Primary, IGCSE), Edexcel; Mathematics under Primary with a unit
        // and its chapter; Cambridge's Paper 1 (on two subjects), Edexcel's Paper 2; Worksheets for both boards, Student Books
        // for Edexcel only.
        private void SeedCurriculum()
        {
            var now = DateTimeOffset.UtcNow;
            Domain.Entity.Curriculum.CurriculumBoard cambridge = new() { LegacyId = Cambridge, Slug = "cambridge", Name = "Cambridge", ListOrder = 0, CreationDate = now };
            Domain.Entity.Curriculum.CurriculumBoard edexcel = new() { LegacyId = Edexcel, Slug = "edexcel", Name = "Edexcel", ListOrder = 1, CreationDate = now };
            Domain.Entity.Curriculum.CurriculumBoard added = new() { Slug = "added", Name = "Added here, no old id", ListOrder = 2, CreationDate = now };
            context.AddRange(cambridge, edexcel, added);
            _ = context.SaveChanges();

            Domain.Entity.Curriculum.CurriculumQualification igcse = new() { LegacyId = Igcse, BoardId = cambridge.Id, Slug = "igcse", Name = "IGCSE", ListOrder = 3, CreationDate = now };
            Domain.Entity.Curriculum.CurriculumQualification primary = new() { LegacyId = Primary, BoardId = cambridge.Id, Slug = "primary", Name = "Primary", ListOrder = 1, CreationDate = now };
            Domain.Entity.Curriculum.CurriculumQualification gcse = new() { LegacyId = 4161, BoardId = edexcel.Id, Slug = "gcse", Name = "GCSE", ListOrder = 1, CreationDate = now };
            context.AddRange(igcse, primary, gcse);
            _ = context.SaveChanges();

            Domain.Entity.Curriculum.CurriculumSyllabus maths = new() { LegacyId = Maths, QualificationId = primary.Id, Slug = "maths", Name = "Checkpoint Mathematics", Code = "0096", ListOrder = 1, CreationDate = now };
            Domain.Entity.Curriculum.CurriculumSyllabus physics = new() { LegacyId = 2195, QualificationId = igcse.Id, Slug = "physics", Name = "Physics", ListOrder = 1, CreationDate = now };
            Domain.Entity.Curriculum.CurriculumSyllabus english = new() { LegacyId = 4190, QualificationId = gcse.Id, Slug = "english", Name = "English", Code = "1EN0", ListOrder = 70, CreationDate = now };
            context.AddRange(maths, physics, english);
            _ = context.SaveChanges();

            Domain.Entity.Curriculum.CurriculumTopic unit = new() { LegacyId = 4265, SyllabusId = maths.Id, Name = "**Number", IsUnit = true, ListOrder = 1, CreationDate = now };
            Domain.Entity.Curriculum.CurriculumTopic later = new() { LegacyId = 4270, SyllabusId = maths.Id, Name = "Geometry", IsUnit = true, ListOrder = 2, CreationDate = now };
            context.AddRange(unit, later);
            _ = context.SaveChanges();
            _ = context.Add(new Domain.Entity.Curriculum.CurriculumTopic { LegacyId = 10401, SyllabusId = maths.Id, ParentTopicId = unit.Id, Name = "Fractions", ListOrder = 1, CreationDate = now });

            context.AddRange(
                new Domain.Entity.Curriculum.CurriculumPaper { LegacyId = 6320, SyllabusId = maths.Id, Name = "Paper 1", ShortLabel = "P1", ListOrder = 11 },
                new Domain.Entity.Curriculum.CurriculumPaper { LegacyId = 6320, SyllabusId = physics.Id, Name = "Paper 1", ShortLabel = "P1", ListOrder = 11 },
                new Domain.Entity.Curriculum.CurriculumPaper { LegacyId = 6924, SyllabusId = english.Id, Name = "Paper 2", ShortLabel = "P2", ListOrder = 27 });
            Domain.Entity.Curriculum.CurriculumResourceType worksheets = new() { LegacyId = 310, Slug = "worksheets", Name = "Worksheets", ListOrder = 0 };
            Domain.Entity.Curriculum.CurriculumResourceType studentBooks = new() { LegacyId = 6980, Slug = "student-books", Name = "Student Books", ListOrder = 7 };
            context.AddRange(worksheets, studentBooks);
            context.AddRange(
                new Domain.Entity.Curriculum.CurriculumExamType { LegacyId = 6043, Name = "Paper 2", ListOrder = 2 },
                new Domain.Entity.Curriculum.CurriculumExamType { LegacyId = 6042, Name = "Paper 1", ListOrder = 1 },
                new Domain.Entity.Curriculum.CurriculumDocumentType { LegacyId = 6351, Code = "insert", Name = "Insert", ListOrder = 1 },
                new Domain.Entity.Curriculum.CurriculumDocumentType { Code = "question-paper", Name = "Question Paper", ListOrder = 0 });
            Domain.Entity.Curriculum.CurriculumVariantKind cambridgeVariants = new() { BoardId = cambridge.Id, Key = "variant", Label = "Variant" };
            Domain.Entity.Curriculum.CurriculumVariantKind edexcelVariants = new() { BoardId = edexcel.Id, Key = "variant", Label = "Variant" };
            context.AddRange(cambridgeVariants, edexcelVariants);
            _ = context.SaveChanges();
            context.AddRange(
                new Domain.Entity.Curriculum.CurriculumBoardResourceType { BoardId = cambridge.Id, ResourceTypeId = worksheets.Id },
                new Domain.Entity.Curriculum.CurriculumBoardResourceType { BoardId = edexcel.Id, ResourceTypeId = worksheets.Id },
                new Domain.Entity.Curriculum.CurriculumBoardResourceType { BoardId = edexcel.Id, ResourceTypeId = studentBooks.Id },
                new Domain.Entity.Curriculum.CurriculumVariantOption { LegacyId = 7815, VariantKindId = cambridgeVariants.Id, Code = "2", Label = "Variant 2", ListOrder = 2 },
                new Domain.Entity.Curriculum.CurriculumVariantOption { LegacyId = 7814, VariantKindId = cambridgeVariants.Id, Code = "1", Label = "Variant 1", ListOrder = 1 },
                new Domain.Entity.Curriculum.CurriculumVariantOption { LegacyId = 7814, VariantKindId = edexcelVariants.Id, Code = "1", Label = "Variant 1", ListOrder = 1 });
            _ = context.SaveChanges();
            context.ChangeTracker.Clear();
        }

        [Fact]
        public async Task ListsComeFromTheCurriculumByOldId()
        {
            SeedCurriculum();

            // Only rows with an old id: content and the website know no other.
            var boards = await native.GetTypeItemsAsync(new() { Type = "section" });
            Assert.Equal([Cambridge, Edexcel], boards.Data!.Select(t => t.Id));

            // Ordered by list order, not by id.
            var grades = await native.GetTypeItemsAsync(new() { Type = "base", SectionId = Cambridge });
            Assert.Equal([Primary, Igcse], grades.Data!.Select(t => t.Id));
            Assert.Equal("Primary", (await native.GetExamOptionsAsync(new() { SecretKey = "x", Kind = "grade", ParentId = Cambridge })).Data!.First().Title);

            // A subject is "Name (Code)" under "0,grade"; there are no courses any more.
            var subjects = await native.GetExamOptionsAsync(new() { SecretKey = "x", Kind = "subject", ParentId = Primary });
            Assert.Equal([(Maths, "Checkpoint Mathematics (0096)")], subjects.Data!.Select(t => (t.Id, t.Title)));
            Assert.Empty((await native.GetExamOptionsAsync(new() { SecretKey = "x", Kind = "subject", ParentId = Primary, CourseId = 5 })).Data!);
            Assert.Empty((await native.GetTypeItemsAsync(new() { Type = "course", SectionId = Cambridge })).Data!);

            // Topics in tree order: a unit, then its chapters.
            Assert.Equal([4265, 10401, 4270], (await native.GetExamOptionsAsync(new() { SecretKey = "x", Kind = "topic", ParentId = Maths })).Data!.Select(t => t.Id));

            // A board's papers (one per old id, however many subjects have it), then the resource types it offers.
            Assert.Equal([6320, 310], (await native.GetTypeItemsAsync(new() { Type = "test_type", SectionId = Cambridge })).Data!.Select(t => t.Id));
            Assert.Equal([6924, 310, 6980], (await native.GetTypeItemsAsync(new() { Type = "test_type", SectionId = Edexcel })).Data!.Select(t => t.Id));

            Assert.Equal([6042, 6043], (await native.GetTypeItemsAsync(new() { Type = "exam_type" })).Data!.Select(t => t.Id));
            Assert.Equal([6351], (await native.GetTypeItemsAsync(new() { Type = "test_extra_file" })).Data!.Select(t => t.Id));
            Assert.Equal([(7814, "1"), (7815, "2")], (await native.GetTypeItemsAsync(new() { Type = "variant" })).Data!.Select(t => (t.Id, t.Title)));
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
        public async Task TheWebsitesTypeListsKeepGamaApisFields()
        {
            SeedCurriculum();

            async Task<string> ListAsync(string query) => (await native.GetTypeListAsync(query)).Data!.ToJsonString(Unescaped);

            // Every column as text, plus each list's own fields.
            Assert.Equal("""[{"id":"4190","master_":"4","list_order":"70","title":"English (1EN0)","parent":"0,4161","parent2":"0","test_link":null,"book_link":null,"metadata":"","bit_delete":"0"}]""",
                await ListAsync("type=lesson&base_id=4161"));
            Assert.Equal("""{"id":"4265","master_":"11","list_order":"1","title":"Number","parent":"6529","season":true}""",
                (await native.GetTypeListAsync("type=topic&lesson_id=6529")).Data![0]!.ToJsonString(Unescaped));
            Assert.Equal("""{"id":"310","master_":"6","list_order":"0","title":"Worksheets","parent":"6627+6657","is_paper":false}""",
                (await native.GetTypeListAsync("type=test_type&section_id=6627")).Data![1]!.ToJsonString(Unescaped));
            Assert.Equal("""[{"id":"6320","master_":"6","list_order":"11","title":"Paper 1","parent":"6627"}]""", await ListAsync("type=test_type&section_id=6627&is_paper=1"));
            Assert.Equal("""[{"id":"310","master_":"6","list_order":"0","title":"Worksheets","parent":"6627+6657"}]""", await ListAsync("type=test_type&section_id=6627&is_paper=0"));

            // is_school keeps gama-api's old school boards (none of them left), or the rest.
            Assert.Equal("[]", await ListAsync("type=section&is_school=1"));
            Assert.Contains("6627", await ListAsync("type=section&is_school=0"), StringComparison.Ordinal);

            Assert.Equal(OperationResult.Failed, (await native.GetTypeListAsync("type=base")).OperationResult);
            Assert.Equal(OperationResult.NotValid, (await native.GetTypeListAsync("type=school_type")).OperationResult);
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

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
