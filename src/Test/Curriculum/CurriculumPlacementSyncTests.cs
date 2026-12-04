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

    // The linked lists' stored rows (CurriculumContentPlacements): the rules, and the save hook and daily job that keep them.
    public sealed class CurriculumPlacementSyncTests : IDisposable
    {
        // Topics: GAMA 1 (board 10), Cambridge 2 and 3 (board 20), Edexcel 4 (board 30); all exactly linked to GAMA 1.
        private static readonly Dictionary<int, int> Boards = new() { [1] = 10, [2] = 20, [3] = 20, [4] = 30 };
        private static readonly (int, int)[] Links = [(1, 2), (1, 3), (1, 4)];

        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;

        public CurriculumPlacementSyncTests()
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
            _ = context.SaveChanges();
            context.ChangeTracker.Clear();
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        [Fact]
        public void ContentOnAGamaTopicIsInEveryLinkedTopicsListAsGamas()
        {
            var rows = CurriculumPlacementSync.Build(Links, Boards, [(CurriculumContentKind.Exam, 7, 1)]);
            Assert.Equal([(2, 20, 10), (3, 20, 10), (4, 30, 10)], rows.Where(t => t.Source == CurriculumPlacementSource.Master).Select(t => (t.ViewTopicId, t.ViewBoardId, t.SourceBoardId)).Order());
            Assert.Equal(3, rows.Count);
        }

        [Fact]
        public void ContentOnALinkedTopicIsInGamasListAndTheOtherBoardsListsButNotItsOwnBoards()
        {
            // Cambridge 2's content: in GAMA 1's list and Edexcel 4's, not in Cambridge 3's (same board).
            var rows = CurriculumPlacementSync.Build(Links, Boards, [(CurriculumContentKind.PastPaper, 7, 2)]);
            Assert.All(rows, t => Assert.Equal((CurriculumPlacementSource.OtherBoard, 20, 1), (t.Source, t.SourceBoardId, t.MasterTopicId)));
            Assert.Equal([1, 4], rows.Select(t => t.ViewTopicId).Order());

            // Only exact links are given: a topic with no link brings nothing.
            Assert.Empty(CurriculumPlacementSync.Build(Links, Boards, [(CurriculumContentKind.PastPaper, 8, 99)]));
        }

        [Fact]
        public async Task TheSaveHookWritesTheRowsOfTheContentAndLinksItSaves()
        {
            // Seed: GAMA's Motion (topic 4, old id 21) is exactly linked to Cambridge's Chapter 1 (topic 3, old id 11).
            _ = context.Set<Tutorial>().Add(new Tutorial { Id = 900, Title = "On GAMA", TopicsInput = new("21"), Status = TutorialStatus.Confirmed, CreationDate = DateTimeOffset.UtcNow });
            _ = context.Set<Tutorial>().Add(new Tutorial { Id = 901, Title = "On Cambridge", TopicsInput = new("11"), Status = TutorialStatus.Confirmed, CreationDate = DateTimeOffset.UtcNow });
            _ = await context.SaveChangesAsync();
            Assert.Equal([(900L, 3, 1, CurriculumPlacementSource.Master), (901L, 4, 2, CurriculumPlacementSource.OtherBoard)], Rows());

            // The content's topics change: its rows follow.
            var tutorial = context.Set<Tutorial>().Single(t => t.Id == 901);
            tutorial.TopicsInput = new("12");
            _ = await context.SaveChangesAsync();
            Assert.Equal([(900L, 3, 1, CurriculumPlacementSource.Master)], Rows());

            // A link is removed: its GAMA topic's rows go.
            context.ChangeTracker.Clear();
            _ = context.Set<CurriculumTopicLink>().Remove(context.Set<CurriculumTopicLink>().Single());
            _ = await context.SaveChangesAsync();
            Assert.Empty(Rows());

            // ... and added again: they come back.
            _ = context.Set<CurriculumTopicLink>().Add(new() { MasterTopicId = 4, TopicId = 3, Kind = CurriculumLinkKind.Exact, CreationDate = DateTimeOffset.UtcNow });
            _ = await context.SaveChangesAsync();
            Assert.Equal([(900L, 3, 1, CurriculumPlacementSource.Master)], Rows());

            // A partial link brings nothing into lists.
            var link = context.Set<CurriculumTopicLink>().Single();
            link.Kind = CurriculumLinkKind.Partial;
            _ = await context.SaveChangesAsync();
            Assert.Empty(Rows());
        }

        [Fact]
        public async Task TheDailyJobRepairsRowsAWriteMissed()
        {
            _ = context.Set<Exam>().Add(new Exam { Id = 70, Title = "On GAMA", TopicsInput = new("21"), Status = 1, CreationDate = DateTimeOffset.UtcNow });
            _ = await context.SaveChangesAsync();
            var expected = Rows();
            _ = Assert.Single(expected);

            // A row lost, a wrong one added (as a write outside the context could leave them).
            context.Set<CurriculumContentPlacement>().RemoveRange(context.Set<CurriculumContentPlacement>().Where(t => t.ContentKind == CurriculumContentKind.Exam));
            _ = context.Set<CurriculumContentPlacement>().Add(new() { ContentKind = CurriculumContentKind.Exam, ContentId = 71, ViewTopicId = 3, ViewBoardId = 1, MasterTopicId = 4, SourceBoardId = 2 });
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();

            CurriculumAdminService service = new(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>), new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => NullLogger<CurriculumAdminService>.Instance));
            Assert.Equal(2, (await service.SyncContentPlacementsAsync()).Data);
            Assert.Equal(expected, Rows());
            Assert.Equal(0, (await service.SyncContentPlacementsAsync()).Data);
        }

        // The rows of tutorials and exams (the seed's past paper on Cambridge's linked topic has its own).
        private List<(long ContentId, int ViewTopicId, int ViewBoardId, CurriculumPlacementSource Source)> Rows() =>
            [.. context.Set<CurriculumContentPlacement>().Where(t => t.ContentKind != CurriculumContentKind.PastPaper).AsEnumerable().Select(t => (t.ContentId, t.ViewTopicId, t.ViewBoardId, t.Source)).OrderBy(t => t.ContentId).ThenBy(t => t.ViewTopicId)];
    }
}
