namespace GamaEdtech.Test.Application
{

    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    /// <summary>
    /// Copying the past paper files bought on gama-api: only paid paper files are kept, card and IP columns are never read,
    /// each purchase becomes one ownership row once its paper and buyer are here (a buyer or paper that arrives later is
    /// picked up by the next link), and the same file bought twice is owned once. User and paper ids are made up.
    /// </summary>
    public sealed class PastPaperPurchaseImportTests : IDisposable
    {
        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;
        private readonly PastPaperPurchaseImportService service;

        public PastPaperPurchaseImportTests()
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

            service = new(
                new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
                new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => NullLogger<PastPaperPurchaseImportService>.Instance));
        }

        [Fact]
        public async Task CopiedPurchasesOfPaperFilesBecomeOwned()
        {
            AddUser(10, coreId: 91001);
            AddPaper(31617, extraFileId: 5);
            Purchase(1, user: 91001, usage: 31617, type: 1);
            Purchase(2, user: 91001, usage: 31617, type: 2);
            Purchase(3, user: 91001, usage: 31617, type: 8);
            Purchase(4, user: 91001, usage: 5, type: 12);

            var result = await service.LinkAsync();

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.Equal(4, result.Data!.Owned);
            var owned = await context.Set<ContentPurchase>().OrderBy(t => t.Variant).ToListAsync();
            Assert.Equal(["Answer", "Extra:5", "Question", "QuestionWord"], owned.Select(t => t.Variant));
            Assert.All(owned, t => Assert.Equal((10L, PurchasableContentType.PastPaper, 31617L, SpendSource.GamaApi, 0L), (t.UserId, t.ContentType, t.ContentId, t.PaidBy, t.Points)));
        }

        [Fact]
        public async Task ABuyerWhoJoinsLaterGetsTheirFiles()
        {
            AddPaper(31617);
            Purchase(1, user: 91001, usage: 31617, type: 1);

            var first = await service.LinkAsync();
            Assert.Equal((0, 1), (first.Data!.Owned, first.Data.WithoutUser));

            AddUser(11, coreId: 91001);
            var link = await service.LinkAsync();

            Assert.Equal(1, link.Data!.Owned);
            Assert.Equal(11L, (await context.Set<ContentPurchase>().SingleAsync()).UserId);
            _ = Assert.NotNull((await CopyAsync(1)).ContentPurchaseId);
        }

        [Fact]
        public async Task AFileBoughtTwiceIsOwnedOnceAndARerunAddsNothing()
        {
            AddUser(10, coreId: 91001);
            AddPaper(31617);
            Purchase(1, user: 91001, usage: 31617, type: 1);
            Purchase(2, user: 91001, usage: 31617, type: 1);

            var first = await service.LinkAsync();
            var second = await service.LinkAsync();

            Assert.Equal((1, 1), (first.Data!.Owned, first.Data.AlreadyOwned));
            Assert.Equal(0, second.Data!.Owned);
            var ownership = await context.Set<ContentPurchase>().SingleAsync();
            Assert.Equal([ownership.Id, ownership.Id], await context.Set<LegacyPastPaperPurchase>().OrderBy(t => t.Id).Select(t => t.ContentPurchaseId!.Value).ToListAsync());
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        private void AddUser(long id, long coreId)
        {
            _ = context.Set<ApplicationUser>().Add(new() { Id = id, UserName = $"user{id}", NormalizedUserName = $"USER{id}", ProfileVisibility = ProfileVisibility.Private, CoreId = coreId, Enabled = true });
            _ = context.SaveChanges();
            context.ChangeTracker.Clear();
        }

        private void AddPaper(long id, long? extraFileId = null)
        {
            List<PastPaperFile> files = [new() { Kind = PastPaperFileKind.Question, Path = "q.pdf" }];
            if (extraFileId is not null)
            {
                files.Add(new() { Kind = PastPaperFileKind.Extra, Path = "x.pdf", CoreExtraFileId = extraFileId });
            }

            _ = context.Set<PastPaper>().Add(new() { Id = id, CoreOwnerId = 91999, Title = "Physics", Files = files });
            _ = context.SaveChanges();
            context.ChangeTracker.Clear();
        }

        /// <summary>A paid file purchase copied from gama-api's payments.</summary>
        private void Purchase(long id, long user, long usage, byte type)
        {
            _ = context.Set<LegacyPastPaperPurchase>().Add(new()
            {
                Id = id,
                CoreUserId = user,
                CoreUsageId = usage,
                CoreType = type,
                CoreStatus = 2,
                Price = 50000,
                PurchaseDate = new DateTimeOffset(2025, 6, 1, 12, 0, 0, TimeSpan.Zero),
                SyncDate = DateTimeOffset.UtcNow,
            });
            _ = context.SaveChanges();
            context.ChangeTracker.Clear();
        }

        private async Task<LegacyPastPaperPurchase> CopyAsync(long id)
        {
            context.ChangeTracker.Clear();
            return await context.Set<LegacyPastPaperPurchase>().SingleAsync(t => t.Id == id);
        }
    }
}
