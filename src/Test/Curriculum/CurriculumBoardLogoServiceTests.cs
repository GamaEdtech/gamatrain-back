namespace GamaEdtech.Test.Curriculum
{
    using System.Text;

    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Test.Application;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging.Abstractions;

    using SkiaSharp;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    // A board's logo: a real JPG/PNG/WebP of at most 2 MB, made at most 256 pixels a side (never larger), stored as WebP in the
    // public BoardLogo container, and the board's Logo set to its address.
    public sealed class CurriculumBoardLogoServiceTests : IDisposable
    {
        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;
        private readonly EditorImageServiceTests.StorageFake storage = new();

        public CurriculumBoardLogoServiceTests()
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
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        [Fact]
        public async Task ALogoIsStoredAsWebpAndBecomesTheBoardsLogo()
        {
            var board = await BoardAsync();

            var result = await Service().UploadAsync(board, Png(1000, 500), userId: 7);

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.Equal("https://cdn.test/boardlogo/stored-1.webp", result.Data!.ToString());
            Assert.Equal(("logo.webp", ContainerType.BoardLogo), (storage.Names.Single(), storage.Containers.Single()));
            var saved = await context.Set<CurriculumBoard>().AsNoTracking().SingleAsync(t => t.Id == board);
            Assert.Equal((result.Data.ToString(), 7L), (saved.Logo, saved.LastModifyUserId));
        }

        [Fact]
        public void ALargeLogoIsMadeSmallAndASmallOneIsNeverEnlarged()
        {
            using var large = SKBitmap.Decode(CurriculumBoardLogoService.Optimized(Png(1000, 500))!);
            Assert.Equal((256, 128), (large.Width, large.Height));
            using var small = SKBitmap.Decode(CurriculumBoardLogoService.Optimized(Png(40, 30))!);
            Assert.Equal((40, 30), (small.Width, small.Height));
            Assert.Equal("webp", EditorImageService.Kind(CurriculumBoardLogoService.Optimized(Png(40, 30))!));
        }

        [Fact]
        public async Task OnlyARealImageOfAtMostTwoMegabytesForABoardThatExists()
        {
            var board = await BoardAsync();
            var service = Service();
            // An SVG (a script can hide in one) renamed to a PNG is refused by its content; so is an animated GIF.
            Assert.Equal(OperationResult.NotValid, (await service.UploadAsync(board, Encoding.ASCII.GetBytes("<svg onload=alert(1)>"), 7)).OperationResult);
            Assert.Equal(OperationResult.NotValid, (await service.UploadAsync(board, Encoding.ASCII.GetBytes("GIF89a......"), 7)).OperationResult);
            Assert.Equal(OperationResult.NotValid, (await service.UploadAsync(board, new byte[(2 * 1024 * 1024) + 1], 7)).OperationResult);
            Assert.Equal(OperationResult.NotFound, (await service.UploadAsync(board + 100, Png(10, 10), 7)).OperationResult);
            Assert.Empty(storage.Names);
            Assert.Null((await context.Set<CurriculumBoard>().AsNoTracking().SingleAsync(t => t.Id == board)).Logo);
        }

        private async Task<int> BoardAsync()
        {
            CurriculumBoard board = new() { Slug = "waec", Name = "West African Examinations Council", CreationDate = DateTimeOffset.UtcNow };
            _ = context.Add(board);
            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
            return board.Id;
        }

        private CurriculumBoardLogoService Service() => new(new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
            new(serviceProvider.GetRequiredService<IHttpContextAccessor>), new(() => NullLogger<CurriculumBoardLogoService>.Instance),
            new(() => EditorImageServiceTests.FileServiceFake.Create(storage)));

        private static byte[] Png(int width, int height)
        {
            using SKBitmap bitmap = new(width, height);
            bitmap.Erase(SKColors.SteelBlue);
            using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            return data.ToArray();
        }
    }
}
