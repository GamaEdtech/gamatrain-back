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

    // Content gets real curriculum keys from its lookup ids, again after any change, and the landing pages reach the
    // sitemap only once the website reads the model.
    public sealed class CurriculumContentServiceTests : IDisposable
    {
        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;

        public CurriculumContentServiceTests()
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
        public async Task ContentGetsItsCurriculumKeysOnEverySave()
        {
            // A save's place and topics (old ids, as the API gives them) become the keys and topic rows.
            var paper = context.Set<PastPaper>().Single(t => t.Id == 1);
            paper.PlaceInput = new(6627, 22, 2195, 6920, 7815);
            paper.TopicsInput = new("11+10");
            paper.EduMonth = 5;
            _ = await context.SaveChangesAsync();
            paper.EduMonth = 6;
            _ = await context.SaveChangesAsync();

            paper = context.Set<PastPaper>().Single(t => t.Id == 1);
            var syllabus = context.Set<CurriculumSyllabus>().Single(t => t.LegacyId == 2195);
            Assert.Equal(syllabus.Id, paper.CurriculumSyllabusId);
            Assert.Equal(context.Set<CurriculumPaper>().Single().Id, paper.CurriculumPaperId);
            Assert.Equal(context.Set<CurriculumVariantOption>().Single().Id, paper.CurriculumVariantOptionId);
            Assert.Equal("May/Jun", context.Set<CurriculumSeriesType>().Single(t => t.Id == paper.CurriculumSeriesTypeId).Name);
            var topics = context.Set<CurriculumTopic>().Where(t => t.LegacyId == 10 || t.LegacyId == 11).Select(t => t.Id).Order().ToList();
            Assert.Equal(topics, context.Set<CurriculumContentTopic>().Where(t => t.ContentKind == CurriculumContentKind.PastPaper && t.ContentId == 1).Select(t => t.TopicId).Order());

            paper.TopicsInput = new("12");
            _ = await context.SaveChangesAsync();
            Assert.Equal([context.Set<CurriculumTopic>().Single(t => t.LegacyId == 12).Id], context.Set<CurriculumContentTopic>().Where(t => t.ContentId == 1).Select(t => t.TopicId));

            // A resource type (worksheets) is its own key, not a paper.
            var worksheet = context.Set<PastPaper>().Single(t => t.Id == 2);
            worksheet.PlaceInput = new(6627, 22, 2195, 310, null);
            _ = await context.SaveChangesAsync();
            worksheet = context.Set<PastPaper>().Single(t => t.Id == 2);
            Assert.Equal((null, context.Set<CurriculumResourceType>().Single(t => t.LegacyId == 310).Id), (worksheet.CurriculumPaperId, worksheet.CurriculumResourceTypeId));
        }

        [Fact]
        public void LandingPagesReachTheSitemap()
        {
            var uow = serviceProvider.GetRequiredService<IUnitOfWorkProvider>().CreateUnitOfWork();
            var native = new CurriculumSiteMapHandler();
            var paths = native.GetSiteMapData(uow).Select(t => t.Path1).ToList();
            Assert.Contains("cambridge", paths);
            Assert.Contains("cambridge/igcse", paths);
            Assert.Contains("cambridge/igcse/0625-physics", paths);
            Assert.Equal(paths.Count, native.GetSiteMapData(uow).Select(t => t.Id).Distinct().Count());
        }

        [Fact]
        public void SearchListsReachTheSitemap()
        {
            // The seed's published Physics paper (May/June 2023) gives its board's, level's and subject's paper lists, and its
            // subject's year and session pages; the pending worksheet gives no study materials list.
            var uow = serviceProvider.GetRequiredService<IUnitOfWorkProvider>().CreateUnitOfWork();
            var handler = new SearchSiteMapHandler();
            var items = handler.GetSiteMapData(uow).ToList();
            List<string> urls = [.. items.Select(t => handler.Slug(t.Path2) is { } last ? $"{t.Path1}/{last}" : t.Path1!).Order()];
            Assert.Equal([
                "past-papers/cambridge",
                "past-papers/cambridge/igcse",
                "past-papers/cambridge/igcse/0625-physics",
                "past-papers/cambridge/igcse/0625-physics/2023",
                "past-papers/cambridge/igcse/0625-physics/2023-may-june",
            ], urls);
            Assert.Equal(items.Count, items.Select(t => t.Id).Distinct().Count());
        }

        [Fact]
        public void TheStatusSaysTheCurriculumIsOn()
        {
            var status = Service().GetStatus();
            Assert.Equal((true, true), (status.ReadNative, status.WriteNative));
        }

        [Fact]
        public async Task APaperTypeTheBoardHasIsAddedToTheSyllabusThatLacksIt()
        {
            // Another Cambridge syllabus with no paper types yet: a paper of it filed under Cambridge's Paper 4 gives the syllabus
            // its own Paper 4 (copied from the board's), and the paper keeps its type.
            var igcse = context.Set<CurriculumQualification>().Single(t => t.LegacyId == 22).Id;
            _ = context.Set<CurriculumSyllabus>().Add(new() { LegacyId = 2196, QualificationId = igcse, Slug = "chemistry", Name = "Chemistry", Code = "0620", CreationDate = DateTimeOffset.UtcNow });
            _ = await context.SaveChangesAsync();
            var chemistry = context.Set<CurriculumSyllabus>().Single(t => t.LegacyId == 2196).Id;

            var paper = context.Set<PastPaper>().Single(t => t.Id == 1);
            paper.PlaceInput = new(6627, 22, 2196, 6920, 7815);
            _ = await context.SaveChangesAsync();

            var row = context.Set<CurriculumPaper>().Single(t => t.SyllabusId == chemistry);
            var source = context.Set<CurriculumPaper>().First(t => t.SyllabusId != chemistry && t.LegacyId == 6920);
            Assert.Equal((6920, source.Name, source.ShortLabel), (row.LegacyId, row.Name, row.ShortLabel));
            Assert.Equal(row.Id, context.Set<PastPaper>().Single(t => t.Id == 1).CurriculumPaperId);

            // Saved again: the row is reused, not made twice.
            paper = context.Set<PastPaper>().Single(t => t.Id == 1);
            paper.EduMonth = 11;
            _ = await context.SaveChangesAsync();
            _ = Assert.Single(context.Set<CurriculumPaper>().Where(t => t.SyllabusId == chemistry));
        }

        [Fact]
        public async Task AnOldIdTheCurriculumDoesNotHaveGivesNoKey()
        {
            // A subject the curriculum doesn't have: no key (null, never 0); its exam question and extra file the same way.
            var paper = context.Set<PastPaper>().Single(t => t.Id == 1);
            paper.PlaceInput = new(6627, 22, 99999, 6920, 7815);
            _ = await context.SaveChangesAsync();
            Assert.Null(context.Set<PastPaper>().Single(t => t.Id == 1).CurriculumSyllabusId);

            var file = context.Set<PastPaperFile>().Single(t => t.CurriculumDocumentTypeId != null);
            file.TypeInput = new(99999);
            _ = await context.SaveChangesAsync();
            Assert.Null(context.Set<PastPaperFile>().Single(t => t.Id == file.Id).CurriculumDocumentTypeId);
            file.TypeInput = new(6351);
            _ = await context.SaveChangesAsync();
            Assert.Equal(context.Set<CurriculumDocumentType>().Single(t => t.LegacyId == 6351).Id, context.Set<PastPaperFile>().Single(t => t.Id == file.Id).CurriculumDocumentTypeId);
        }

        private CurriculumContentService Service() => new(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
            new(serviceProvider.GetRequiredService<IHttpContextAccessor>), new(() => NullLogger<CurriculumContentService>.Instance));

    }
}
