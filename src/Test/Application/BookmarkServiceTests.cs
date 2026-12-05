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
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    // Bookmarks: only published items, once per user and item, the caller's own list with titles, and removing.
    public sealed class BookmarkServiceTests : IDisposable
    {
        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;
        private readonly BookmarkService service;

        public BookmarkServiceTests()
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

            var now = DateTimeOffset.UtcNow;
            _ = context.Set<ApplicationUser>().Add(new ApplicationUser { Id = 1, UserName = "ana", NormalizedUserName = "ANA", Email = "ana@example.test", FirstName = "Ana", LastName = "Lee", ProfileVisibility = ProfileVisibility.Private, Enabled = true });
            _ = context.Set<ApplicationUser>().Add(new ApplicationUser { Id = 2, UserName = "bo", NormalizedUserName = "BO", Email = "bo@example.test", FirstName = "Bo", LastName = "Ng", ProfileVisibility = ProfileVisibility.Private, Enabled = true });
            _ = context.Set<Exam>().Add(new Exam { Id = 2560, Title = "Nucleic Acids", Status = 1, CreationDate = now, SyncDate = now });
            _ = context.Set<Exam>().Add(new Exam { Id = 2561, Title = "Draft exam", Status = 0, CreationDate = now, SyncDate = now });
            _ = context.Set<PastPaper>().Add(new PastPaper { Id = 45830, Title = "Physics P2 2023", Status = PastPaperStatus.Confirmed, CreationDate = now, SyncDate = now });
            _ = context.Set<PastPaper>().Add(new PastPaper { Id = 45831, Title = "Deleted paper", Status = PastPaperStatus.Confirmed, IsDeleted = true, CreationDate = now, SyncDate = now });
            _ = context.SaveChanges();

            service = new(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>), new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
                new(() => NullLogger<BookmarkService>.Instance));
        }

        [Fact]
        public async Task OnlyPublishedItemsCanBeSavedAndSavingTwiceKeepsOneRow()
        {
            Assert.Equal("notFound", (await service.AddAsync(1, BookmarkContentType.Exam, 2561)).Errors!.Single().Reference);
            Assert.Equal("notFound", (await service.AddAsync(1, BookmarkContentType.Paper, 45831)).Errors!.Single().Reference);
            Assert.Equal("notFound", (await service.AddAsync(1, BookmarkContentType.Paper, 2560)).Errors!.Single().Reference);

            Assert.True((await service.AddAsync(1, BookmarkContentType.Exam, 2560)).Data);
            Assert.True((await service.AddAsync(1, BookmarkContentType.Exam, 2560)).Data);
            _ = Assert.Single(context.Set<Bookmark>());
            Assert.True((await service.IsBookmarkedAsync(1, BookmarkContentType.Exam, 2560)).Data);
            Assert.False((await service.IsBookmarkedAsync(2, BookmarkContentType.Exam, 2560)).Data);
        }

        [Fact]
        public async Task TheListIsTheCallersOwnNewestFirstAndRemovingWorksOnce()
        {
            _ = await service.AddAsync(1, BookmarkContentType.Paper, 45830);
            _ = await service.AddAsync(1, BookmarkContentType.Exam, 2560);
            _ = await service.AddAsync(2, BookmarkContentType.Exam, 2560);

            var list = (await service.GetBookmarksAsync(new() { UserId = 1 })).Data!;
            Assert.Equal(2, list.Total);
            Assert.Equal([("Exam", "Nucleic Acids"), ("Paper", "Physics P2 2023")], list.Items.Select(t => (t.ContentType, t.Title)));
            Assert.Equal("Physics P2 2023", (await service.GetBookmarksAsync(new() { UserId = 1, ContentType = BookmarkContentType.Paper })).Data!.Items.Single().Title);

            // An item unpublished later keeps its bookmark (the user removes it) but no longer shows its title.
            (await context.Set<PastPaper>().FindAsync(45830L))!.Status = PastPaperStatus.Deactivated;
            _ = await context.SaveChangesAsync();
            Assert.Null((await service.GetBookmarksAsync(new() { UserId = 1, ContentType = BookmarkContentType.Paper })).Data!.Items.Single().Title);

            Assert.True((await service.RemoveAsync(1, BookmarkContentType.Exam, 2560)).Data);
            var again = await service.RemoveAsync(1, BookmarkContentType.Exam, 2560);
            Assert.Equal((OperationResult.Succeeded, false), (again.OperationResult, again.Data));
            Assert.True((await service.IsBookmarkedAsync(2, BookmarkContentType.Exam, 2560)).Data);
        }

        [Theory]
        [InlineData("papers", 1)]
        [InlineData("Paper", 1)]
        [InlineData("exams", 2)]
        [InlineData("2", 2)]
        public void TheWebsitesRouteNamesAreRead(string name, byte value) => Assert.Equal(value, BookmarkContentType.FromRouteName(name)!.Value);

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("multimedia")]
        [InlineData("9")]
        public void AnythingElseIsNoType(string? name) => Assert.Null(BookmarkContentType.FromRouteName(name));

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }
    }
}
