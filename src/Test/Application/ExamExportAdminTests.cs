namespace GamaEdtech.Test.Application
{
    using GamaEdtech.Application.Interface;
    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.Caching;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Identity;
    using GamaEdtech.Data.Dto.ApplicationSettings;
    using GamaEdtech.Data.Dto.ContentPurchase;
    using GamaEdtech.Data.Dto.Game;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Infrastructure.Interface;

    using Microsoft.AspNetCore.Hosting;
    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    using Fake = GamaEdtech.Test.ExamImport.McpSignOutTests.Fake;
    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    /// <summary>An admin, or a user given SystemClaim.FreeExamExport, exports an exam free: no charge, no purchase lookup, every format shown as owned. Anyone else is
    /// charged as before.</summary>
    public sealed class ExamExportAdminTests : IDisposable
    {
        private const long Admin = 1;
        private const long Student = 2;
        private const long Granted = 3;
        private const long ExamId = 2299;

        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;
        private readonly List<string> purchaseCalls = [];

        public ExamExportAdminTests()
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

            context.Set<ApplicationUser>().AddRange(User(Admin, "admin"), User(Student, "student"), User(Granted, "granted"));
            ApplicationRole adminRole = new() { Id = 1, Name = nameof(Role.Admin), NormalizedName = "ADMIN", ConcurrencyStamp = "1" };
            _ = context.Set<ApplicationRole>().Add(adminRole);
            _ = context.Set<ApplicationUserRole>().Add(new() { UserId = Admin, RoleId = adminRole.Id });
            _ = context.Set<ApplicationUserClaim>().Add(new() { UserId = Granted, ClaimType = PermissionConstants.SystemClaim, ClaimValue = nameof(SystemClaim.FreeExamExport) });
            _ = context.SaveChanges();
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        [Theory]
        [InlineData(Admin)]
        [InlineData(Granted)]
        public async Task AnAdminOrAGrantedUserSeesEveryFormatAsOwnedWithoutAPurchaseLookup(long userId)
        {
            var result = await Service().GetExportPricesAsync(userId, ExamId, "token");

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.All(result.Data!.Items!, t => Assert.True(t.Purchased));
            Assert.Empty(purchaseCalls);
        }

        [Fact]
        public async Task AnyoneElseSeesOnlyWhatTheyBought()
        {
            var result = await Service().GetExportPricesAsync(Student, ExamId, "token");

            Assert.Equal(["Word"], result.Data!.Items!.Where(t => t.Purchased).Select(t => t.FileType.Name));
            Assert.Equal(["GetPurchasedVariantsAsync"], purchaseCalls);
        }

        [Theory]
        [InlineData(Admin)]
        [InlineData(Granted)]
        public async Task AnAdminsOrAGrantedUsersExportIsNeverCharged(long userId)
        {
            // The file generation fails here (no renderer), which is fine: the charge, had there been one, comes first.
            _ = await Service().ExportExamAsync(Request(userId));

            Assert.DoesNotContain("ChargeAsync", purchaseCalls);
        }

        [Fact]
        public async Task AnyoneElsesExportIsCharged()
        {
            var result = await Service().ExportExamAsync(Request(Student));

            Assert.Equal(["ChargeAsync"], purchaseCalls);
            Assert.Equal(OperationResult.Failed, result.OperationResult);
            Assert.NotNull(result.Data?.Charge);
        }

        private static ExportExamRequestDto Request(long userId) => new()
        {
            UserId = userId,
            Url = "https://test",
            SecretKey = "token",
            ExamId = ExamId,
            FileType = ExportFileType.Pdf,
        };

        private ExamSerivce Service() => new(
            new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
            new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
            new(() => Fake.Create<IStringLocalizer<ExamSerivce>>(new()
            {
                ["get_Item"] = args => new LocalizedString((string)args[0]!, (string)args[0]!),
            })),
            new(() => NullLogger<ExamSerivce>.Instance),
            new(() => Fake.Create<IExamSource>(new()
            {
                ["GetExamQuestionCountAsync"] = _ => Task.FromResult(new ResultData<int>(OperationResult.Succeeded) { Data = 10 }),
                ["GetExamInformationAsync"] = _ => Task.FromResult(new ResultData<ExamInformationResponseDto>(OperationResult.Succeeded)
                {
                    Data = new() { Exam = new() { Title = "Physics" }, Tests = [new(), new()] },
                }),
            })),
            new(() => Fake.Create<IPastPaperSource>([])),
            new(() => Fake.Create<IWebHostEnvironment>([])),
            new(() => Fake.Create<IHeadlessBrowserRenderProvider>([])),
            new(() => Fake.Create<IHttpClientFactory>([])),
            new(() => Fake.Create<IFileService>([])),
            new(() => Fake.Create<IContentPurchaseService>(new()
            {
                ["GetPurchasedVariantsAsync"] = _ =>
                {
                    purchaseCalls.Add("GetPurchasedVariantsAsync");
                    return Task.FromResult(new ResultData<IReadOnlyCollection<string>>(OperationResult.Succeeded) { Data = ["Word"] });
                },
                ["ChargeAsync"] = _ =>
                {
                    purchaseCalls.Add("ChargeAsync");
                    return Task.FromResult(new ResultData<ContentChargeResponseDto>(OperationResult.Failed)
                    {
                        Data = new() { Points = 2, Refused = new() { Spent = false } },
                    });
                },
                ["RefundAsync"] = _ => Task.CompletedTask,
                ["CompletePurchaseAsync"] = _ => Task.FromResult<long?>(null),
            })),
            new(() => Fake.Create<IApplicationSettingsService>(new()
            {
                ["GetApplicationSettingsAsync"] = _ => Task.FromResult(new ResultData<ApplicationSettingsDto>(OperationResult.Succeeded) { Data = new() }),
            })),
            new(() => Fake.Create<ICacheProvider>([])));

        private static ApplicationUser User(long id, string name) => new()
        {
            Id = id,
            UserName = name,
            NormalizedUserName = name.ToUpperInvariant(),
            Email = $"{name}@example.test",
            ProfileVisibility = ProfileVisibility.Private,
            Enabled = true,
        };
    }
}
