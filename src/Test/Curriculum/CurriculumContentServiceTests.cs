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
        public async Task ContentGetsItsCurriculumKeysAndAgainAfterAChange()
        {
            await CopyAsync();
            var service = Service();
            Assert.True((await service.LinkAsync()).Data >= 2);

            var paper = context.Set<PastPaper>().Single(t => t.Id == 1);
            var syllabus = context.Set<CurriculumSyllabus>().Single(t => t.LegacyId == 2195);
            Assert.Equal(syllabus.Id, paper.CurriculumSyllabusId);
            Assert.Equal(context.Set<CurriculumPaper>().Single().Id, paper.CurriculumPaperId);
            Assert.Equal(context.Set<CurriculumVariantOption>().Single().Id, paper.CurriculumVariantOptionId);
            Assert.Equal("May/Jun", context.Set<CurriculumSeriesType>().Single(t => t.Id == paper.CurriculumSeriesTypeId).Name);
            var topics = context.Set<CurriculumTopic>().Where(t => t.LegacyId == 10 || t.LegacyId == 11).Select(t => t.Id).Order().ToList();
            Assert.Equal(topics, context.Set<CurriculumContentTopic>().Where(t => t.ContentKind == CurriculumContentKind.PastPaper && t.ContentId == 1).Select(t => t.TopicId).Order());

            // Nothing new: nothing to do. A change: placed again.
            Assert.Equal(0, (await service.LinkAsync()).Data);
            paper.CoreTopicIds = "12";
            paper.LastModifyDate = DateTimeOffset.UtcNow.AddMinutes(1);
            _ = await context.SaveChangesAsync();
            Assert.Equal(1, (await service.LinkAsync()).Data);
            Assert.Equal([context.Set<CurriculumTopic>().Single(t => t.LegacyId == 12).Id], context.Set<CurriculumContentTopic>().Where(t => t.ContentId == 1).Select(t => t.TopicId));
        }

        [Fact]
        public async Task LandingPagesReachTheSitemap()
        {
            await CopyAsync();
            var uow = serviceProvider.GetRequiredService<IUnitOfWorkProvider>().CreateUnitOfWork();
            var native = new CurriculumSiteMapHandler();
            var paths = native.GetSiteMapData(uow).Select(t => t.Path1).ToList();
            Assert.Contains("cambridge", paths);
            Assert.Contains("cambridge/igcse", paths);
            Assert.Contains("cambridge/igcse/0625-physics", paths);
            Assert.Equal(paths.Count, native.GetSiteMapData(uow).Select(t => t.Id).Distinct().Count());
        }

        [Fact]
        public async Task TheOldListsAreNotEditedOnceTheCurriculumIs()
        {
            var admin = new LegacyTaxonomyAdminService(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>), new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => NullLogger<LegacyTaxonomyAdminService>.Instance));
            var refused = await admin.CreateItemAsync(new() { Kind = Data.Dto.Taxonomy.LegacyTaxonomyKinds.Board, Title = "New board" });
            Assert.Equal("curriculumNative", refused.Errors!.Single().Reference);
        }

        [Fact]
        public void TheStatusSaysTheCurriculumIsOn()
        {
            var status = Service().GetStatus();
            Assert.Equal((true, true), (status.ReadNative, status.WriteNative));
        }

        [Fact]
        public async Task UnplacedContentIsPlacedOnceItsSubjectIsAdded()
        {
            await CopyAsync();
            var service = Service();
            _ = await service.LinkAsync();

            // A subject the curriculum doesn't have: the paper is unplaced, which is null, never 0.
            var paper = context.Set<PastPaper>().Single(t => t.Id == 1);
            paper.CoreSubjectId = 99999;
            paper.LastModifyDate = DateTimeOffset.UtcNow.AddMinutes(1);
            _ = await context.SaveChangesAsync();
            Assert.Equal(1, (await service.LinkAsync()).Data);
            Assert.Null(context.Set<PastPaper>().Single(t => t.Id == 1).CurriculumSyllabusId);

            // The subject is added later: the paper is tried again once a day, not on every run.
            var qualification = context.Set<CurriculumSyllabus>().Single(t => t.LegacyId == 2195).QualificationId;
            _ = context.Set<CurriculumSyllabus>().Add(new() { LegacyId = 99999, QualificationId = qualification, Slug = "added-later", Name = "Added later", CreationDate = DateTimeOffset.UtcNow });
            _ = await context.SaveChangesAsync();
            Assert.Equal(0, (await service.LinkAsync()).Data);

            paper = context.Set<PastPaper>().Single(t => t.Id == 1);
            paper.CurriculumLinkDate = DateTimeOffset.UtcNow.AddDays(-2);
            paper.LastModifyDate = DateTimeOffset.UtcNow.AddDays(-3);
            _ = await context.SaveChangesAsync();
            Assert.Equal(1, (await service.LinkAsync()).Data);
            Assert.Equal(context.Set<CurriculumSyllabus>().Single(t => t.LegacyId == 99999).Id, context.Set<PastPaper>().Single(t => t.Id == 1).CurriculumSyllabusId);
        }

        private CurriculumContentService Service() => new(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
            new(serviceProvider.GetRequiredService<IHttpContextAccessor>), new(() => NullLogger<CurriculumContentService>.Instance));

        private async Task CopyAsync()
        {
            var copied = await new CurriculumCopyService(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>), new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => NullLogger<CurriculumCopyService>.Instance)).CopyAsync();
            Assert.NotNull(copied.Data);
        }
    }
}
