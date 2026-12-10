namespace GamaEdtech.Test.Curriculum
{
    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.Curriculum;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    // What the website reads from the model after the copy: the filter panel with counts, the paper's SEO texts worked out
    // from the model, the landing page, the linked lists' plan, and the native flag that is the one switch.
    public sealed class CurriculumPublicServiceTests : IDisposable
    {
        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;

        public CurriculumPublicServiceTests()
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

            // The default templates the migration seeds.
            foreach (var text in CurriculumSeoDefaults.All)
            {
                _ = context.Set<CurriculumSeoTemplate>().Add(new() { Page = text.Page, TitleTemplate = text.Title, DescriptionTemplate = text.Description });
            }

            _ = context.SaveChanges();
            context.ChangeTracker.Clear();
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        [Fact]
        public async Task TheFilterPanelHasTheBoardsFiltersWithLiveCountsAndSearchParameters()
        {
            var answer = (await Service().GetFiltersAsync(6627, 22, 2195, isPaper: true)).Data!;
            Assert.True(answer.Native);
            var panel = answer.Data!;
            Assert.Equal(["level", "subject", "year", "series", "paper", "variant.variant"], panel.Select(t => t.Key));

            var series = panel.Single(t => t.Key == "series");
            Assert.Equal(("edu_month", "Chips"), (series.Param, series.Style));
            Assert.Equal([("6", "May/Jun", 1)], series.Options.Select(t => (t.Value, t.Label, t.Count)));
            Assert.Equal([("6920", "4")], panel.Single(t => t.Key == "paper").Options.Select(t => (t.Value, t.Label)));
            Assert.Equal([("7815", "2")], panel.Single(t => t.Key == "variant.variant").Options.Select(t => (t.Value, t.Label)));
            Assert.Equal("variant", panel.Single(t => t.Key == "variant.variant").Param);
        }

        [Fact]
        public async Task APapersSeoTextsAreWorkedOutFromTheModel()
        {
            var seo = (await Service().GetPaperSeoAsync(1)).Data!.Data!;
            Assert.Equal("Cambridge IGCSE Physics (0625) Paper 4 past paper 0625/42/M/J/23", seo.Title);
            Assert.Equal(
                "Download 0625/42/M/J/23 Cambridge IGCSE Physics 0625/42 Paper 4 May June 2023 past paper. In this page you can find question paper (QP) 0625_s23_qp_42, mark scheme (MS) 0625_s23_ms_42, insert 0625_s23_in_42 pdfs available for your upcoming exam series preparation.",
                seo.Description);
        }

        [Fact]
        public async Task ALandingPageHasItsChildrenSchoolsAndTexts()
        {
            var landing = (await Service().GetLandingAsync("cambridge", "igcse", null)).Data!.Data!;
            Assert.Equal(("Cambridge", "IGCSE"), (landing.Board.Name, landing.Level!.Name));
            Assert.Equal(["Physics"], landing.Children.Select(t => t.Name));
            Assert.Equal(1, landing.PaperCount);
            Assert.Equal("Al-Noor", landing.Schools.Single().Name);
            Assert.Equal("Cambridge IGCSE Past Papers and Revision Notes", landing.Seo!.Title);
            Assert.Equal(Common.Core.Constants.OperationResult.NotFound, (await Service().GetLandingAsync("cambridge", "nope", null)).OperationResult);
        }

        [Fact]
        public async Task AChangedSlugStillFindsItsPageAndChangingItBackForgetsIt()
        {
            Rename<CurriculumBoard>(1, "cie");
            Rename<CurriculumSyllabus>(1, "0625-physics-igcse");

            var boards = (await Service().GetBoardsAsync()).Data!.Data!;
            Assert.Equal(["cambridge"], boards.Single(t => t.Id == 1).PreviousSlugs);
            Assert.Null(boards.Single(t => t.Id == 2).PreviousSlugs);
            Assert.Equal(["0625-physics"], (await Service().GetTypeListAsync("lesson", 22)).Data!.Data!.Single().PreviousSlugs);

            // An old URL finds the same page, which answers with the current slugs (the website redirects to them).
            var landing = (await Service().GetLandingAsync("cambridge", "igcse", "0625-physics")).Data!.Data!;
            Assert.Equal(("cie", "igcse", "0625-physics-igcse"), (landing.Board.Slug, landing.Level!.Slug, landing.Subject!.Slug));

            // Back to a slug it had: that one is current again, the one it leaves is the earlier one now.
            Rename<CurriculumBoard>(1, "cambridge");
            Assert.Equal(["cie"], (await Service().GetBoardsAsync()).Data!.Data!.Single(t => t.Id == 1).PreviousSlugs);
            Assert.Equal(2, context.Set<CurriculumSlugHistory>().Count());

            // A board's current slug wins over another board's earlier one.
            Rename<CurriculumBoard>(2, "cie");
            Assert.Equal("GAMA", (await Service().GetLandingAsync("cie", null, null)).Data!.Data!.Board.Name);
            Assert.Equal("Cambridge", (await Service().GetLandingAsync("cambridge", null, null)).Data!.Data!.Board.Name);
        }

        [Fact]
        public async Task ListsFollowTheBoardsTabScopeThroughGama()
        {
            // A tutorial on GAMA's topic is in Cambridge's topic's list, as GAMA's, from the stored rows.
            _ = context.Set<Tutorial>().Add(new Tutorial { Id = 900, Title = "Motion explained", TopicsInput = new("21"), Status = TutorialStatus.Confirmed, CreationDate = DateTimeOffset.UtcNow });
            _ = await context.SaveChangesAsync();
            var uow = serviceProvider.GetRequiredService<IUnitOfWorkProvider>().CreateUnitOfWork();
            var place = await CurriculumLinking.PlaceAsync(uow, null, null, null, null);
            var tutorials = await CurriculumLinking.LinkAsync(uow, uow.GetRepository<Tutorial>().GetManyQueryable(), CurriculumContentKind.Tutorial,
                CurriculumContentTab.Tutorials, place, 11, t => true);
            Assert.True(tutorials.IsLinked);
            Assert.Equal([900L], tutorials.Query.Select(t => t.Id).ToList());
            var ranks = await tutorials.RanksAsync();
            Assert.Equal(CurriculumLinkSource.Master, CurriculumLinking.Linked<Tutorial>.Source(ranks[900]));
            Assert.Equal(1, tutorials.Query.Select(tutorials.Rank!).Single());

            // The lesson tree puts GAMA's tutorials under Cambridge's chapter.
            var tree = (await Service().GetLessonTreeAsync(2195)).Data!.Data!;
            var chapter = tree["list"]![0]!["chapters"]![0]!;
            Assert.Equal("900", (string?)chapter["tutorials"]![0]!["id"]);

            // A board's own scope leaves it out.
            var board = context.Set<CurriculumBoard>().Single(t => t.LegacyId == 6627);
            _ = context.Add(new CurriculumBoardTab { BoardId = board.Id, Tab = CurriculumContentTab.Tutorials, Scope = CurriculumLinkScope.Own });
            _ = await context.SaveChangesAsync();
            var own = await CurriculumLinking.LinkAsync(uow, uow.GetRepository<Tutorial>().GetManyQueryable(), CurriculumContentKind.Tutorial,
                CurriculumContentTab.Tutorials, place, 11, t => true);
            Assert.Empty(own.Query.ToList());
        }

        [Fact]
        public async Task TheFormsListsAnswerByTodaysIds()
        {
            var levels = (await Service().GetTypeListAsync("base", 6627)).Data!.Data!;
            // "Shared" is under two boards on gama-api; the copy put it under the first, Cambridge.
            Assert.Equal([(22, "IGCSE"), (99, "Shared")], levels.Select(t => (t.LegacyId!.Value, t.Name)));
            var topics = (await Service().GetTypeListAsync("topic", 2195)).Data!.Data!;
            Assert.Equal([10, 11, 12, 13, 14], topics.Select(t => t.LegacyId!.Value));
            Assert.True(topics[0].IsUnit);
        }

        // Saved through the context, as the admin's save is: the save hook keeps the earlier slug.
        private void Rename<T>(int id, string slug)
            where T : class
        {
            var entity = context.Set<T>().Find(id)!;
            context.Entry(entity).Property("Slug").CurrentValue = slug;
            _ = context.SaveChanges();
            context.ChangeTracker.Clear();
        }

        [Fact]
        public async Task ALevelsBrowseListsOnlyItsSubjectsWithContentOfTheType()
        {
            var subjects = (await Service().GetBrowseAsync("paper", 6627, 22)).Data!.Data!;

            Assert.Equal([(2195, "0625-physics", "Physics", 1)], subjects.Select(t => (t.LegacyId!.Value, t.Slug, t.Name, t.Count!.Value)));
        }

        [Fact]
        public async Task ABoardsBrowseLeavesOutALevelWithNoContent()
        {
            // "Shared" (99) is a level of the board with no papers: a link to it would open an empty list.
            var levels = (await Service().GetBrowseAsync("paper", 6627, null)).Data!.Data!;

            Assert.Equal([(22, "igcse", 1)], levels.Select(t => (t.LegacyId!.Value, t.Slug, t.Count!.Value)));
        }

        [Fact]
        public async Task TheBrowseCountsOnlyTheAskedType()
        {
            _ = context.Set<PastPaper>().Add(new PastPaper
            {
                Id = 3,
                Title = "Worksheet 2",
                PlaceInput = new(6627, 22, 2195, 310, 7813),
                IsPaper = false,
                Status = PastPaperStatus.Confirmed,
                CreationDate = DateTimeOffset.UtcNow,
                SyncDate = DateTimeOffset.UtcNow,
            });
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            Assert.Equal([1], (await Service().GetBrowseAsync("study-materials", 6627, 22)).Data!.Data!.Select(t => t.Count!.Value));
            Assert.Equal([1], (await Service().GetBrowseAsync("paper", 6627, 22)).Data!.Data!.Select(t => t.Count!.Value));
            Assert.Empty((await Service().GetBrowseAsync("tutorial", 6627, 22)).Data!.Data!);
        }

        [Theory]
        [InlineData("teacher", 6627, 22)]
        [InlineData(null, 6627, 22)]
        [InlineData("paper", 1, null)]
        [InlineData("paper", 6627, 7132)]
        public async Task TheBrowseIsEmptyForAnotherTypeOrAnUnknownBoardOrLevel(string? type, int board, int? level) =>
            Assert.Empty((await Service().GetBrowseAsync(type, board, level)).Data!.Data!);

        private CurriculumPublicService Service()
        {
            CurriculumService reader = new(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>), new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => NullLogger<CurriculumService>.Instance));
            return new(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>), new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => NullLogger<CurriculumPublicService>.Instance), new(() => reader));
        }
    }
}
