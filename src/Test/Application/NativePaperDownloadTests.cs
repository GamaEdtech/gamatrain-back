namespace GamaEdtech.Test.Application
{
    using GamaEdtech.Application.Interface;
    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.ApplicationSettings;
    using GamaEdtech.Data.Dto.Content;
    using GamaEdtech.Data.Dto.ContentPurchase;
    using GamaEdtech.Data.Dto.PastPaper;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using static GamaEdtech.Common.Core.Constants;

    using Fake = GamaEdtech.Test.ExamImport.McpSignOutTests.Fake;
    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    /// <summary>
    /// A past paper download: charged once through the pay-once purchases, the link made only after the charge, a failed
    /// link refunded, and the owner's commission.
    /// </summary>
    public sealed class NativePaperDownloadTests : IDisposable
    {
        private const long Downloader = 57;
        private const long Owner = 56;

        private readonly ServiceProvider serviceProvider;
        private readonly TestApplicationDBContext context;
        private readonly List<string> calls = [];
        private readonly List<FileDownloadEvent> reported = [];

        public NativePaperDownloadTests()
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
        }

        [Fact]
        public async Task APaidFileIsChargedThenLinkedThenRecordedAndItsOwnerEarns()
        {
            var service = Service(File(points: 190));

            var result = await service.DownloadContentAsync(Request(1));

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.Equal(("https://private.test/q.pdf", "45830_qp_Gamatrain.com.pdf", true), (result.Data!.Url, result.Data.Name, result.Data.Spent));
            var download = Assert.Single(reported);
            Assert.Equal((DownloadPaymentSource.Points, 41L, DownloadChannel.Website), (download.PaymentSource, download.PurchaseId, download.Channel));
            Assert.Equal(["charge:Question:190", "link", "complete", "report"], calls);
            var commission = Assert.Single(context.Set<ContentOwnerCommission>());
            Assert.Equal((Owner, Downloader, ContentSource.Native, 190L), (commission.OwnerUserId, commission.DownloaderUserId, commission.Source, commission.Points));
        }

        [Fact]
        public async Task ARefundedDuplicateIsDeliveredWithoutAPaidDownloadOrCommission()
        {
            var service = Service(File(points: 190), purchaseRecorded: false, alreadyOwned: true);

            var result = await service.DownloadContentAsync(Request(1));

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.NotNull(result.Data!.Url);
            Assert.False(result.Data.Spent);
            Assert.Null(result.Data.PaidBy);
            var download = Assert.Single(reported);
            Assert.Equal(DownloadPaymentSource.Unknown, download.PaymentSource);
            Assert.Null(download.PurchaseId);
            Assert.Empty(context.Set<ContentOwnerCommission>());
        }

        [Fact]
        public async Task AFailedLinkRefundsTheCharge()
        {
            var service = Service(File(points: 190), linkWorks: false);

            var result = await service.DownloadContentAsync(Request(1));

            Assert.Equal(OperationResult.Failed, result.OperationResult);
            Assert.Equal(["charge:Question:190", "link", "refund"], calls);
            Assert.Empty(reported);
            Assert.Empty(context.Set<ContentOwnerCommission>());
        }

        [Fact]
        public async Task ARefusedChargeNeverMakesALink()
        {
            var service = Service(File(points: 190), chargeWorks: false);

            var result = await service.DownloadContentAsync(Request(1));

            Assert.Equal(OperationResult.Failed, result.OperationResult);
            Assert.Equal(QuotaFailureReason.QuotaExhausted, result.Data!.Reason);
            Assert.Equal(["charge:Question:190"], calls);
            Assert.Empty(reported);
        }

        [Theory]
        [InlineData(0, false)]
        [InlineData(190, true)]
        public async Task AFreeFileOrTheOwnersOwnIsLinkedWithoutACharge(int points, bool privileged)
        {
            var service = Service(File(points, privileged));

            var result = await service.DownloadContentAsync(Request(1));

            Assert.False(result.Data!.Spent);
            Assert.Equal(privileged ? ["link"] : ["link", "report"], calls);
        }

        [Fact]
        public async Task QuotaDownloadsAreReportedWithoutGems()
        {
            var service = Service(File(points: 190), spendSource: SpendSource.SubscriptionQuota);

            var result = await service.DownloadContentAsync(Request(1));

            Assert.Equal(SpendSource.SubscriptionQuota, result.Data!.PaidBy);
            var download = Assert.Single(reported);
            Assert.Equal(DownloadPaymentSource.SubscriptionQuota, download.PaymentSource);
            Assert.Equal(41L, download.PurchaseId);
        }

        [Theory]
        [InlineData(0, false, nameof(DownloadPaymentSource.Free))]
        [InlineData(190, true, nameof(DownloadPaymentSource.Owned))]
        [InlineData(190, false, null)]
        public async Task ExamImportOnlyLinksAndReportsFreeOrOwnedFiles(int points, bool alreadyOwned, string? expected)
        {
            var service = Service(File(points), alreadyOwned: alreadyOwned);
            var result = await service.GetAvailablePaperLinkAsync(Downloader, 45830, 1, DownloadChannel.ExamImport);

            if (expected is null)
            {
                Assert.Equal("notPaid", Assert.Single(result.Errors!).Reference);
                Assert.Empty(calls);
                Assert.Empty(reported);
                return;
            }

            Assert.Equal(OperationResult.Succeeded, result.OperationResult);
            Assert.Equal(["link", "report"], calls);
            var download = Assert.Single(reported);
            Assert.Equal((expected, DownloadChannel.ExamImport), (download.PaymentSource.Name, download.Channel));
            Assert.Null(download.PurchaseId);
        }

        public void Dispose()
        {
            context.Dispose();
            serviceProvider.Dispose();
        }

        private static DownloadContentRequestDto Request(long fileId) => new()
        {
            UserId = Downloader,
            Id = 45830,
            ContentType = DownloadContentType.PastPaper,
            FileId = fileId,
        };

        private static PastPaperDownloadDto File(int points, bool privileged = false) => new()
        {
            PaperId = 45830,
            Variant = PastPaperFileKind.Question.Name,
            Points = points,
            Privileged = privileged,
            Path = "q.pdf",
            DownloadName = "45830_qp_Gamatrain.com.pdf",
            OwnerUserId = Owner,
            PaperTitle = "Paper",
            Kind = PastPaperFileKind.Question,
        };

        private ContentDeliveryService Service(PastPaperDownloadDto file, bool chargeWorks = true, bool linkWorks = true, bool purchaseRecorded = true,
            bool alreadyOwned = false, SpendSource? spendSource = null) => new(
            new(serviceProvider.GetRequiredService<IUnitOfWorkProvider>),
            new(serviceProvider.GetRequiredService<IHttpContextAccessor>),
            new(() => null!),
            new(() => NullLogger<ContentDeliveryService>.Instance),
            new(() => Fake.Create<IApplicationSettingsService>(new()
            {
                ["GetApplicationSettingsAsync"] = _ => Task.FromResult(new ResultData<ApplicationSettingsDto>(OperationResult.Succeeded)
                {
                    Data = new() { ContentOwnerCommissionPercent = 20 },
                }),
            })),
            new(() => Fake.Create<IPastPaperDownloadService>(new()
            {
                ["GetFileAsync"] = _ => Task.FromResult(new ResultData<PastPaperDownloadDto>(OperationResult.Succeeded) { Data = file }),
                ["GetLegacyNameAsync"] = _ => Task.FromResult<(string Type, long? ExtraId)?>(("pdf", null)),
                ["GetLinkAsync"] = _ =>
                {
                    calls.Add("link");
                    return Task.FromResult(linkWorks
                        ? new ResultData<Uri>(OperationResult.Succeeded) { Data = new("https://private.test/q.pdf") }
                        : new ResultData<Uri>(OperationResult.Failed) { Errors = [new() { Message = "fileNotExist" }] });
                },
            })),
            new(() => Fake.Create<IContentPurchaseService>(new()
            {
                ["ChargeAsync"] = args =>
                {
                    var purchase = (ContentPurchaseRequestDto)args[0]!;
                    calls.Add($"charge:{purchase.Variant}:{purchase.Points}");
                    return Task.FromResult(chargeWorks
                        ? new ResultData<ContentChargeResponseDto>(OperationResult.Succeeded)
                        {
                            Data = new() { Points = purchase.Points, Spend = new() { Spent = true, PaidBy = spendSource ?? SpendSource.Points } },
                        }
                        : new ResultData<ContentChargeResponseDto>(OperationResult.Failed)
                        {
                            Data = new() { Points = purchase.Points, Refused = new() { Reason = QuotaFailureReason.QuotaExhausted } },
                        });
                },
                ["CompletePurchaseAsync"] = _ =>
                {
                    calls.Add("complete");
                    return Task.FromResult<long?>(purchaseRecorded ? 41L : null);
                },
                ["GetPurchasedVariantsAsync"] = _ => Task.FromResult(new ResultData<IReadOnlyCollection<string>>(OperationResult.Succeeded)
                {
                    Data = alreadyOwned ? [file.Variant] : [],
                }),
                ["RefundAsync"] = _ =>
                {
                    calls.Add("refund");
                    return Task.CompletedTask;
                },
            })),
            new(() => Fake.Create<IDownloadEventRecorder>(new()
            {
                ["GetPaperLabelsAsync"] = _ => Task.FromResult(new PaperDownloadLabelsDto(null, null, null, "question-paper", "Question Paper")),
                ["RecordAsync"] = args =>
                {
                    calls.Add("report");
                    reported.Add((FileDownloadEvent)args[0]!);
                    return Task.CompletedTask;
                },
            })));
    }
}
