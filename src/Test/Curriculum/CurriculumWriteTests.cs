namespace GamaEdtech.Test.Curriculum
{
    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    // A curriculum row made in the admin gets a fresh old id, so content, forms and lists use it like any other; a school's
    // boards are curriculum boards; a document type's price settings are where pricing reads them.
    public sealed class CurriculumWriteTests : IDisposable
    {
        private const long AdminId = 7;
        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;

        public CurriculumWriteTests()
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
        public async Task ARowMadeInTheAdminGetsAFreshOldIdContentCanUse()
        {
            var highest = new[] { context.Set<CurriculumBoard>().Max(t => t.LegacyId), context.Set<CurriculumTopic>().Max(t => t.LegacyId),
                context.Set<CurriculumPaper>().Max(t => t.LegacyId), context.Set<CurriculumVariantOption>().Max(t => t.LegacyId) }.Max()!.Value;
            var admin = Admin();
            var board = (await admin.SaveBoardAsync(new() { Slug = "necta", Name = "NECTA", IsEnabled = true }, AdminId)).Data;
            var level = (await admin.SaveQualificationAsync(new() { BoardId = board, Slug = "csee", Name = "CSEE (Form 4)" }, AdminId)).Data;
            var syllabus = (await admin.SaveSyllabusAsync(new() { QualificationId = level, Slug = "031-physics", Name = "Physics", Code = "031" }, AdminId)).Data;
            var unit = (await admin.SaveTopicAsync(new() { SyllabusId = syllabus, Name = "Mechanics", IsUnit = true }, AdminId)).Data;
            _ = await admin.SaveTopicAsync(new() { SyllabusId = syllabus, ParentTopicId = unit, Name = "Motion" }, AdminId);
            Assert.True((await admin.SavePapersAsync(syllabus, [new() { Name = "Paper 2", ShortLabel = "2" }])).Data);

            // Each row has its own old id, above every id given before, so an old link or tag never points at it.
            var boardRow = context.Set<CurriculumBoard>().Single(t => t.Id == board);
            var levelRow = context.Set<CurriculumQualification>().Single(t => t.Id == level);
            var syllabusRow = context.Set<CurriculumSyllabus>().Single(t => t.Id == syllabus);
            var topics = context.Set<CurriculumTopic>().Where(t => t.SyllabusId == syllabus).OrderBy(t => t.Id).ToList();
            var paper = context.Set<CurriculumPaper>().Single(t => t.SyllabusId == syllabus);
            int[] ids = [boardRow.LegacyId!.Value, levelRow.LegacyId!.Value, syllabusRow.LegacyId!.Value, topics[0].LegacyId!.Value, topics[1].LegacyId!.Value, paper.LegacyId!.Value];
            Assert.Equal(ids.Length, ids.Distinct().Count());
            Assert.All(ids, t => Assert.True(t > highest));

            // A paper saved with those ids is placed in the model, with its topic.
            _ = context.Set<PastPaper>().Add(new PastPaper
            {
                Id = 50,
                Title = "031/2 Physics 2022",
                PlaceInput = new(boardRow.LegacyId, levelRow.LegacyId, syllabusRow.LegacyId, paper.LegacyId),
                TopicsInput = new(topics[1].LegacyId!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                CreationDate = DateTimeOffset.UtcNow,
                SyncDate = DateTimeOffset.UtcNow,
            });
            _ = await context.SaveChangesAsync();
            var placed = context.Set<PastPaper>().Single(t => t.Id == 50);
            Assert.Equal((board, syllabus, paper.Id), (placed.CurriculumBoardId, placed.CurriculumSyllabusId, placed.CurriculumPaperId));
            Assert.Equal(topics[1].Id, context.Set<CurriculumContentTopic>().Single(t => t.ContentId == 50).TopicId);
        }

        [Fact]
        public async Task APaperTypeSharesTheOldIdOfOneOfTheSameNameOnItsBoard()
        {
            // Cambridge's Paper 4 on another Cambridge syllabus is the same paper type (as the lookup list had it); a new name
            // is a new one.
            var admin = Admin();
            var chemistry = (await admin.SaveSyllabusAsync(new() { QualificationId = 2, Slug = "0620-chemistry", Name = "Chemistry", Code = "0620" }, AdminId)).Data;
            Assert.True((await admin.SavePapersAsync(chemistry, [new() { Name = "Paper 4", ShortLabel = "4" }, new() { Name = "Paper 6", ShortLabel = "6" }])).Data);

            var papers = context.Set<CurriculumPaper>().Where(t => t.SyllabusId == chemistry).ToDictionary(t => t.Name!, t => t.LegacyId);
            Assert.Equal(6920, papers["Paper 4"]);
            Assert.NotEqual(6920, papers["Paper 6"]);
        }

        [Fact]
        public async Task ASchoolsBoardsAreCurriculumBoardsSetByOldId()
        {
            var uow = serviceProvider.GetRequiredService<IUnitOfWorkProvider>().CreateUnitOfWork();
            var gama = context.Set<CurriculumBoard>().Single(t => t.LegacyId == 7131).Id;

            // Only GAMA: Cambridge's row goes. An old id the curriculum doesn't know is skipped.
            await SchoolBoards.SetAsync(uow, 5, [7131, 999], AdminId, DateTimeOffset.UtcNow);
            Assert.Equal(gama, context.Set<SchoolQualification>().Single().BoardId);

            // Both, read back in the boards' order by old id, and whether each is on (the school page links only those to
            // their search page).
            await SchoolBoards.SetAsync(uow, 5, [6627, 7131], AdminId, DateTimeOffset.UtcNow);
            Assert.Equal(2, context.Set<SchoolQualification>().Count());
            foreach (var board in context.Set<CurriculumBoard>())
            {
                board.IsEnabled = board.LegacyId == 6627;
                board.Logo = board.LegacyId == 6627 ? "/images/boards/cambridge.svg" : null;
            }

            _ = await context.SaveChangesAsync();
            var boards = await SchoolBoards.OfAsync(uow, 5);
            Assert.Equal([(6627, 6627, true, "cambridge"), (7131, 7131, false, null)], boards.Select(t => (t.Code!.Value, t.Id, t.IsEnabled, t.Icon)));

            // And the school list finds the school by either board's old id.
            _ = Assert.Single(context.Set<School>().Where(new Domain.Specification.School.BoardCodeContainsSpecification([7131]).Expression()));
            Assert.Empty(context.Set<School>().Where(new Domain.Specification.School.BoardCodeContainsSpecification([999]).Expression()));
        }

        [Theory]
        [InlineData("/images/boards/cambridge.svg", "cambridge")]
        [InlineData("https://cdn.example.org/logo.png", null)]
        [InlineData(null, null)]
        public void ABoardsIconIsItsSiteImagesName(string? logo, string? icon) => Assert.Equal(icon, SchoolBoards.IconOf(logo));

        [Fact]
        public async Task ADocumentTypesPriceMultiplierIsSavedAndOutOfRangeRefused()
        {
            var admin = Admin();
            var insert = context.Set<CurriculumDocumentType>().Single(t => t.LegacyId == 6351);
            Assert.True((await admin.SaveDocumentTypeAsync(new() { Id = insert.Id, Code = insert.Code, Name = "Insert", ListOrder = 1, PriceMultiplier = 0.25m })).Data > 0);
            var audio = (await admin.SaveDocumentTypeAsync(new() { Code = "audio", Name = "Audio", ListOrder = 5, PriceMultiplier = 0.6m })).Data;
            context.ChangeTracker.Clear();
            Assert.Equal(0.25m, context.Set<CurriculumDocumentType>().Single(t => t.Id == insert.Id).PriceMultiplier);
            var audioRow = context.Set<CurriculumDocumentType>().Single(t => t.Id == audio);
            Assert.Equal(0.6m, audioRow.PriceMultiplier);
            _ = Assert.NotNull(audioRow.LegacyId);
            Assert.False((await admin.SaveDocumentTypeAsync(new() { Code = "video", Name = "Video", PriceMultiplier = 11 })).Data > 0);
        }

        [Fact]
        public async Task EveryFileIsPricedByItsDocumentTypesMultiplier()
        {
            var uow = serviceProvider.GetRequiredService<IUnitOfWorkProvider>().CreateUnitOfWork();

            // Nothing set: a question paper is the paper's multiplier, an extra file 1.
            var prices = await PastPaperTypePrices.LoadAsync(uow);
            Assert.Equal((1.5m, 1.5m, 1m, 1m), (prices.Multiplier(PastPaperFileKind.Question, null, 1.5m), prices.Multiplier(PastPaperFileKind.Answer, null, 1.5m),
                prices.Multiplier(PastPaperFileKind.Extra, 6351, 1.5m), prices.Multiplier(PastPaperFileKind.Extra, 999, 1.5m)));

            // The mark scheme at 2 and the insert at 0.5: each file follows its own type, the main ones the paper's too.
            foreach (var (code, multiplier) in new[] { ("ms", 2m), ("in", 0.5m) })
            {
                var row = context.Set<CurriculumDocumentType>().Single(t => t.Code == code || (code == "in" && t.LegacyId == 6351));
                row.PriceMultiplier = multiplier;
            }

            _ = await context.SaveChangesAsync();
            prices = await PastPaperTypePrices.LoadAsync(uow);
            Assert.Equal((1.5m, 3m, 0.5m), (prices.Multiplier(PastPaperFileKind.Question, null, 1.5m), prices.Multiplier(PastPaperFileKind.Answer, null, 1.5m),
                prices.Multiplier(PastPaperFileKind.Extra, 6351, 1.5m)));
        }

        [Fact]
        public async Task AFileStartsFromItsDocumentTypesBasePriceElseItsFormats()
        {
            var uow = serviceProvider.GetRequiredService<IUnitOfWorkProvider>().CreateUnitOfWork();
            Dictionary<string, int> formats = new(StringComparer.Ordinal) { ["pdf"] = 50, ["docx"] = 100 };

            // No base price yet: the format's, as before (50 * sqrt(4) * 2 / 10 = 20; the Word file 40).
            var prices = await PastPaperTypePrices.LoadAsync(uow);
            Assert.Equal((20, 40), (prices.Price(formats, PastPaperFileKind.Question, null, "pdf", 4, 4, 1), prices.Price(formats, PastPaperFileKind.QuestionWord, null, "docx", 4, 4, 1)));

            // The Word file is its own type, and with base prices a file's format no longer matters.
            Assert.Contains(context.Set<CurriculumDocumentType>(), t => t.Code == "qpw");
            foreach (var row in context.Set<CurriculumDocumentType>().Where(t => t.Code == "qp" || t.Code == "qpw"))
            {
                row.BasePrice = row.Code == "qp" ? 80 : 150;
            }

            _ = await context.SaveChangesAsync();
            prices = await PastPaperTypePrices.LoadAsync(uow);
            // An extra file type with no multiplier of its own is priced at 1, by its format (the old lookup item's metadata is
            // no longer read).
            Assert.Equal((30, 60, 20), (prices.Price(formats, PastPaperFileKind.Question, null, "pdf", 4, 4, 1), prices.Price(formats, PastPaperFileKind.QuestionWord, null, "docx", 4, 4, 1),
                prices.Price(formats, PastPaperFileKind.Extra, 6351, "pdf", 4, 4, 1)));
        }

        private CurriculumAdminService Admin() => new(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
            new(serviceProvider.GetRequiredService<IHttpContextAccessor>), new(() => NullLogger<CurriculumAdminService>.Instance));
    }
}
