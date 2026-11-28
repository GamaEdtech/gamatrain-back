namespace GamaEdtech.Test.Curriculum
{
    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.Taxonomy;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Test.Application;

    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    // After the write switch, a board made in the admin gets lookup ids, so content, forms and lists use it like any
    // other; the switch waits for the lookup lists' own; a school's boards keep its curriculum boards in step.
    public sealed class CurriculumMirrorTests : IDisposable
    {
        private const long AdminId = 7;
        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;

        public CurriculumMirrorTests()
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
            CurriculumTestData.Seed(context);
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        [Fact]
        public async Task ABoardMadeAfterTheSwitchGetsLookupIdsContentCanUse()
        {
            var admin = Admin(MigrationRoute.Native, MigrationRoute.Native);
            var board = (await admin.SaveBoardAsync(new() { Slug = "necta", Name = "NECTA", IsEnabled = true }, AdminId)).Data;
            var level = (await admin.SaveQualificationAsync(new() { BoardId = board, Slug = "csee", Name = "CSEE (Form 4)" }, AdminId)).Data;
            var syllabus = (await admin.SaveSyllabusAsync(new() { QualificationId = level, Slug = "031-physics", Name = "Physics", Code = "031" }, AdminId)).Data;
            var chapterUnit = (await admin.SaveTopicAsync(new() { SyllabusId = syllabus, Name = "Mechanics", IsUnit = true }, AdminId)).Data;
            _ = await admin.SaveTopicAsync(new() { SyllabusId = syllabus, ParentTopicId = chapterUnit, Name = "Motion" }, AdminId);
            Assert.True((await admin.SavePapersAsync(syllabus, [new() { Name = "Paper 2", ShortLabel = "2" }])).Data);

            var items = context.Set<LegacyTaxonomyItem>().ToDictionary(t => t.Id);
            var boardRow = context.Set<CurriculumBoard>().Single(t => t.Id == board);
            var levelRow = context.Set<CurriculumQualification>().Single(t => t.Id == level);
            var syllabusRow = context.Set<CurriculumSyllabus>().Single(t => t.Id == syllabus);
            Assert.Equal((LegacyTaxonomyKinds.Board, "NECTA"), (items[boardRow.LegacyId!.Value].Kind, items[boardRow.LegacyId.Value].Title));
            Assert.Equal((LegacyTaxonomyKinds.Grade, boardRow.LegacyId.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)), (items[levelRow.LegacyId!.Value].Kind, items[levelRow.LegacyId.Value].Parent));
            Assert.Equal(("Physics (031)", $"0,{levelRow.LegacyId}"), (items[syllabusRow.LegacyId!.Value].Title, items[syllabusRow.LegacyId.Value].Parent));

            // Schools can pick it: it is in the native boards list too, by its code.
            Assert.Equal("NECTA", context.Set<Board>().Single(t => t.Code == boardRow.LegacyId).Title);

            // The topics, flat in tree order with the unit as a season, as gama-api lists them.
            var topics = context.Set<CurriculumTopic>().Where(t => t.SyllabusId == syllabus).OrderBy(t => t.Id).ToList();
            Assert.True(items[topics[0].LegacyId!.Value].IsSeason);
            Assert.True(items[topics[0].LegacyId!.Value].ListOrder < items[topics[1].LegacyId!.Value].ListOrder);
            var paper = context.Set<CurriculumPaper>().Single(t => t.SyllabusId == syllabus);
            Assert.Equal((LegacyTaxonomyKinds.Classification, true), (items[paper.LegacyId!.Value].Kind, items[paper.LegacyId.Value].IsPaper));

            // A paper saved with those ids is placed in the model.
            _ = context.Set<PastPaper>().Add(new PastPaper
            {
                Id = 50,
                Title = "031/2 Physics 2022",
                CoreBoardId = boardRow.LegacyId.Value,
                CoreGradeId = levelRow.LegacyId.Value,
                CoreSubjectId = syllabusRow.LegacyId.Value,
                CorePaperTypeId = paper.LegacyId,
                CoreTopicIds = topics[1].LegacyId!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                CreationDate = DateTimeOffset.UtcNow,
                SyncDate = DateTimeOffset.UtcNow,
            });
            _ = await context.SaveChangesAsync();
            _ = await new CurriculumContentService(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>), new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => NullLogger<CurriculumContentService>.Instance), new(() => new PassThroughMigrationRouter())).LinkAsync();
            var placed = context.Set<PastPaper>().Single(t => t.Id == 50);
            Assert.Equal((board, syllabus, paper.Id), (placed.CurriculumBoardId, placed.CurriculumSyllabusId, placed.CurriculumPaperId));
            Assert.Equal(topics[1].Id, context.Set<CurriculumContentTopic>().Single(t => t.ContentId == 50).TopicId);
        }

        [Fact]
        public async Task TheCurriculumsWritesWaitForTheListsOwn()
        {
            var refused = await Admin(MigrationRoute.Native, MigrationRoute.Legacy).SaveBoardAsync(new() { Slug = "ib", Name = "IB" }, AdminId);
            Assert.Equal("typesNotNative", refused.Errors!.Single().Reference);

            // Before the switch nothing is mirrored.
            var before = (await Admin(MigrationRoute.Legacy, MigrationRoute.Legacy).SaveBoardAsync(new() { Slug = "ib", Name = "IB" }, AdminId)).Data;
            Assert.Null(context.Set<CurriculumBoard>().Single(t => t.Id == before).LegacyId);
        }

        [Fact]
        public async Task ASchoolsBoardsKeepItsCurriculumBoardsInStep()
        {
            _ = await new CurriculumCopyService(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>), new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => NullLogger<CurriculumCopyService>.Instance), new(() => new PassThroughMigrationRouter()), new(() => new CurriculumCopyServiceTests.NoJobs())).CopyAsync();
            var uow = serviceProvider.GetRequiredService<IUnitOfWorkProvider>().CreateUnitOfWork();
            _ = Assert.Single(context.Set<SchoolQualification>());

            // The school drops its only board: its curriculum board goes too.
            _ = context.Set<SchoolBoard>().Remove(context.Set<SchoolBoard>().Single());
            _ = await context.SaveChangesAsync();
            await CurriculumMirror.SyncSchoolAsync(uow, 5);
            Assert.Empty(context.Set<SchoolQualification>());

            // And picks it again.
            _ = context.Set<SchoolBoard>().Add(new SchoolBoard { Id = 9, SchoolId = 5, BoardId = 3, CreationDate = DateTimeOffset.UtcNow, CreationUserId = 1 });
            _ = await context.SaveChangesAsync();
            await CurriculumMirror.SyncSchoolAsync(uow, 5);
            Assert.Equal(9, context.Set<SchoolQualification>().Single().LegacySchoolBoardId);
        }

        [Fact]
        public async Task ASchoolsBoardsSetByCodeAreItsCurriculumBoards()
        {
            _ = await new CurriculumCopyService(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>), new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => NullLogger<CurriculumCopyService>.Instance), new(() => new PassThroughMigrationRouter()), new(() => new CurriculumCopyServiceTests.NoJobs())).CopyAsync();
            var uow = serviceProvider.GetRequiredService<IUnitOfWorkProvider>().CreateUnitOfWork();
            var gama = context.Set<CurriculumBoard>().Single(t => t.LegacyId == 7131).Id;

            // Only GAMA, which has no native board: the native row goes, the curriculum one is GAMA's.
            await CurriculumMirror.SetSchoolBoardsAsync(uow, 5, [7131], AdminId, DateTimeOffset.UtcNow);
            Assert.Empty(context.Set<SchoolBoard>());
            Assert.Equal(gama, context.Set<SchoolQualification>().Single().BoardId);

            // Both: Cambridge's native row comes back and its curriculum row keeps the link to it.
            await CurriculumMirror.SetSchoolBoardsAsync(uow, 5, [6627, 7131], AdminId, DateTimeOffset.UtcNow);
            var native = context.Set<SchoolBoard>().Single();
            Assert.Equal(3, native.BoardId);
            Assert.Equal(2, context.Set<SchoolQualification>().Count());
            Assert.Equal(native.Id, context.Set<SchoolQualification>().Single(t => t.BoardId != gama).LegacySchoolBoardId);

            // Read back in the boards' order, by code, with the native id where there is one.
            var boards = await CurriculumMirror.SchoolBoardsAsync(uow, 5);
            Assert.Equal([(6627, 3), (7131, 0)], boards.Select(t => (t.Code!.Value, t.Id)));

            // And the school list finds the school by either board's code.
            _ = Assert.Single(context.Set<School>().Where(new Domain.Specification.School.BoardCodeContainsSpecification([7131]).Expression()));
            Assert.Empty(context.Set<School>().Where(new Domain.Specification.School.BoardCodeContainsSpecification([999]).Expression()));
        }

        [Theory]
        [InlineData("/images/boards/cambridge.svg", "cambridge")]
        [InlineData("https://cdn.example.org/logo.png", null)]
        [InlineData(null, null)]
        public void ABoardsIconIsItsSiteImagesName(string? logo, string? icon) => Assert.Equal(icon, CurriculumMirror.IconOf(logo));

        [Fact]
        public async Task ADocumentTypesPriceMultiplierIsCopiedAndWrittenWherePricingReadsIt()
        {
            // The copy brings an extra file type's multiplier across, so a file costs the same.
            var insert = context.Set<LegacyTaxonomyItem>().Single(t => t.Id == 6351);
            insert.Metadata = """{"price_multiplier":0.5,"icon":"mdi-file"}""";
            _ = await context.SaveChangesAsync();
            _ = await new CurriculumCopyService(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>), new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => NullLogger<CurriculumCopyService>.Instance), new(() => new PassThroughMigrationRouter()), new(() => new CurriculumCopyServiceTests.NoJobs())).CopyAsync();
            var copied = context.Set<CurriculumDocumentType>().Single(t => t.LegacyId == 6351);
            Assert.Equal(0.5m, copied.PriceMultiplier);
            Assert.Null(context.Set<CurriculumDocumentType>().Single(t => t.Code == "qp").PriceMultiplier);

            // After the switch an admin changes it, and adds a type: pricing reads both from the lookup items.
            var admin = Admin(MigrationRoute.Native, MigrationRoute.Native);
            Assert.True((await admin.SaveDocumentTypeAsync(new() { Id = copied.Id, Code = copied.Code, Name = "Insert", ListOrder = 1, PriceMultiplier = 0.25m })).Data > 0);
            var audio = (await admin.SaveDocumentTypeAsync(new() { Code = "audio", Name = "Audio", ListOrder = 5, PriceMultiplier = 0.6m })).Data;
            var items = context.Set<LegacyTaxonomyItem>().ToDictionary(t => t.Id);
            Assert.Equal(0.25m, PastPaperPricing.ExtraTypeMultiplier(items[6351].Metadata));
            Assert.Contains("\"icon\":\"mdi-file\"", items[6351].Metadata, StringComparison.Ordinal);
            var audioItem = items[context.Set<CurriculumDocumentType>().Single(t => t.Id == audio).LegacyId!.Value];
            Assert.Equal((LegacyTaxonomyKinds.ExtraFileType, 0.6m), (audioItem.Kind, PastPaperPricing.ExtraTypeMultiplier(audioItem.Metadata)));

            // Out of range is refused.
            Assert.False((await admin.SaveDocumentTypeAsync(new() { Code = "video", Name = "Video", PriceMultiplier = 11 })).Data > 0);
        }

        [Fact]
        public async Task EveryFileIsPricedByItsDocumentTypesMultiplier()
        {
            _ = await new CurriculumCopyService(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>), new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => NullLogger<CurriculumCopyService>.Instance), new(() => new PassThroughMigrationRouter()), new(() => new CurriculumCopyServiceTests.NoJobs())).CopyAsync();
            var uow = serviceProvider.GetRequiredService<IUnitOfWorkProvider>().CreateUnitOfWork();

            // Nothing set: a question paper is the paper's multiplier, an extra file its old lookup item's (free at 0), else 1.
            var prices = await PastPaperTypePrices.LoadAsync(uow);
            Assert.Equal((1.5m, 1.5m, 1m, 0m, 0.5m), (prices.Multiplier(PastPaperFileKind.Question, null, 1.5m, null), prices.Multiplier(PastPaperFileKind.Answer, null, 1.5m, null),
                prices.Multiplier(PastPaperFileKind.Extra, 6351, 1.5m, null), prices.Multiplier(PastPaperFileKind.Extra, 6351, 1.5m, """{"price_multiplier":"0"}"""),
                prices.Multiplier(PastPaperFileKind.Extra, 999, 1.5m, """{"price_multiplier":0.5}""")));

            // The mark scheme at 2 and the insert at 0.5: each file follows its own type, the main ones the paper's too.
            foreach (var (code, multiplier) in new[] { ("ms", 2m), ("in", 0.5m) })
            {
                var row = context.Set<CurriculumDocumentType>().Single(t => t.Code == code || (code == "in" && t.LegacyId == 6351));
                row.PriceMultiplier = multiplier;
            }

            _ = await context.SaveChangesAsync();
            prices = await PastPaperTypePrices.LoadAsync(uow);
            Assert.Equal((1.5m, 3m, 0.5m), (prices.Multiplier(PastPaperFileKind.Question, null, 1.5m, null), prices.Multiplier(PastPaperFileKind.Answer, null, 1.5m, null),
                prices.Multiplier(PastPaperFileKind.Extra, 6351, 1.5m, null)));
        }

        [Fact]
        public async Task AFileStartsFromItsDocumentTypesBasePriceElseItsFormats()
        {
            _ = await new CurriculumCopyService(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>), new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => NullLogger<CurriculumCopyService>.Instance), new(() => new PassThroughMigrationRouter()), new(() => new CurriculumCopyServiceTests.NoJobs())).CopyAsync();
            var uow = serviceProvider.GetRequiredService<IUnitOfWorkProvider>().CreateUnitOfWork();
            Dictionary<string, int> formats = new(StringComparer.Ordinal) { ["pdf"] = 50, ["docx"] = 100 };

            // No base price yet: the format's, as before (50 * sqrt(4) * 2 / 10 = 20; the Word file 40).
            var prices = await PastPaperTypePrices.LoadAsync(uow);
            Assert.Equal((20, 40), (prices.Price(formats, PastPaperFileKind.Question, null, "pdf", 4, 4, 1, null), prices.Price(formats, PastPaperFileKind.QuestionWord, null, "docx", 4, 4, 1, null)));

            // The Word file is its own type, and with base prices a file's format no longer matters.
            Assert.Contains(context.Set<CurriculumDocumentType>(), t => t.Code == "qpw");
            foreach (var row in context.Set<CurriculumDocumentType>().Where(t => t.Code == "qp" || t.Code == "qpw"))
            {
                row.BasePrice = row.Code == "qp" ? 80 : 150;
            }

            _ = await context.SaveChangesAsync();
            prices = await PastPaperTypePrices.LoadAsync(uow);
            Assert.Equal((30, 60, 0), (prices.Price(formats, PastPaperFileKind.Question, null, "pdf", 4, 4, 1, null), prices.Price(formats, PastPaperFileKind.QuestionWord, null, "docx", 4, 4, 1, null),
                prices.Price(formats, PastPaperFileKind.Extra, 6351, "pdf", 4, 4, 1, """{"price_multiplier":"0"}""")));
        }

        [Theory]
        [InlineData(null, 0.5, """{"price_multiplier":0.5}""")]
        [InlineData("""{"icon":"x","price_multiplier":2}""", null, """{"icon":"x"}""")]
        [InlineData("""{"price_multiplier":2}""", null, null)]
        [InlineData("not json", 1.5, """{"price_multiplier":1.5}""")]
        public void APriceMultiplierIsSetInTheMetadataKeepingTheRest(string? metadata, double? multiplier, string? expected) =>
            Assert.Equal(expected, CurriculumMirror.PriceMetadata(metadata, multiplier is double m ? (decimal)m : null));

        private CurriculumAdminService Admin(MigrationRoute curriculumWrites, MigrationRoute typesWrites) => new(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
            new(serviceProvider.GetRequiredService<IHttpContextAccessor>), new(() => NullLogger<CurriculumAdminService>.Instance),
            new(() => new PassThroughMigrationRouter
            {
                WriteRoutes = new Dictionary<string, MigrationRoute> { [nameof(MigrationDomain.Curriculum)] = curriculumWrites, [nameof(MigrationDomain.Types)] = typesWrites },
            }));
    }
}
