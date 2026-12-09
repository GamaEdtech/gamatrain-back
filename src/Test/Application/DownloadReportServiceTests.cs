namespace GamaEdtech.Test.Application
{
    using System.Globalization;
    using System.Text.Json;

    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.PastPaper;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Configuration;
    using Microsoft.Extensions.DependencyInjection;
    using Microsoft.Extensions.Logging.Abstractions;

    using Xunit;

    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    public sealed class DownloadReportServiceTests
    {
        [Fact]
        public async Task RowsAndGemsUseTheSameFiltersAsTheFileTypeBreakdownBeforePagination()
        {
            Environment.SetEnvironmentVariable("Test", "True");
            var registrations = new ServiceCollection()
                .AddLogging()
                .AddHttpContextAccessor()
                .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["EnableAudit"] = bool.FalseString,
                }).Build())
                .AddSingleton<TestApplicationDBContext>()
                .AddSingleton<IEntityContext>(provider => provider.GetRequiredService<TestApplicationDBContext>())
                .AddTransient(typeof(IRepository<,>), typeof(GenericEntityRepository<,>))
                .AddSingleton<IUnitOfWorkProvider, UnitOfWorkProvider>();
            await using var provider = registrations.BuildServiceProvider();
            var database = provider.GetRequiredService<TestApplicationDBContext>();
            var report = new DownloadReportService(new(provider.GetRequiredService<IUnitOfWorkProvider>),
                new(provider.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>), new(() => NullLogger<DownloadReportService>.Instance));
            var recorder = new DownloadEventRecorder(new(provider.GetRequiredService<IUnitOfWorkProvider>),
                new(provider.GetRequiredService<Microsoft.AspNetCore.Http.IHttpContextAccessor>), new(() => NullLogger<DownloadEventRecorder>.Instance));
            var start = new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);
            long nextBuyer = 100;

            await database.AddRangeAsync(
                new CurriculumBoard { Id = 1, LegacyId = 501, Name = "First board", Slug = "first-board" },
                new CurriculumBoard { Id = 2, LegacyId = 502, Name = "Second board", Slug = "second-board" },
                new CurriculumResourceType { Id = 1, LegacyId = 310, Name = "Worksheets", Slug = "worksheets" },
                new CurriculumResourceType { Id = 2, LegacyId = 8344, Name = "Predicted Papers", Slug = "predicted-papers" },
                new CurriculumBoardResourceType { BoardId = 1, ResourceTypeId = 1 },
                new CurriculumBoardResourceType { BoardId = 2, ResourceTypeId = 2 },
                new CurriculumDocumentType { Id = 1, LegacyId = 8043, Name = "Solved Paper", Code = "solved" },
                new CurriculumDocumentType { Id = 2, LegacyId = 6351, Name = "Insert", Code = "insert" },
                new PastPaper { Id = 10, Title = "Worksheet", CurriculumBoardId = 1, CurriculumResourceTypeId = 1 },
                new PastPaper { Id = 20, Title = "Predicted paper", CurriculumBoardId = 2, CurriculumResourceTypeId = 2 });
            _ = await database.SaveChangesAsync();

            await RecordAsync(10, 11, "Worksheet", PastPaperFileKind.Question, "question.pdf", 1, null, 1, null, DownloadPaymentSource.Points, 20);
            await RecordAsync(10, 12, "Worksheet", PastPaperFileKind.QuestionWord, "question.docx", 1, null, 1, null, DownloadPaymentSource.SubscriptionQuota);
            await RecordAsync(10, 13, "Worksheet", PastPaperFileKind.Answer, "mark-scheme.pdf", 1, null, 1, null, DownloadPaymentSource.Free);
            await RecordAsync(10, 14, "Worksheet", PastPaperFileKind.Extra, "solved.pdf", 1, null, 1, 1, DownloadPaymentSource.Points, 60);
            await RecordAsync(20, 21, "Predicted paper", PastPaperFileKind.Extra, "insert.pdf", 2, null, 2, 2, DownloadPaymentSource.Points, 30);
            await RecordAsync(10, 14, "Worksheet", PastPaperFileKind.Extra, "solved.pdf", 1, null, 1, 1, DownloadPaymentSource.Points, 10);
            var events = await database.Set<FileDownloadEvent>().AsTracking().OrderBy(t => t.Id).ToListAsync();
            for (var index = 0; index < events.Count; index++)
            {
                events[index].CreationDate = start.AddHours(index);
            }
            events[^2].CreationDate = start.AddDays(1).AddTicks(-1);
            events[^1].CreationDate = start.AddDays(1);
            var purchases = await database.Set<ContentPurchase>().AsTracking().ToDictionaryAsync(t => t.Id);
            foreach (var download in events.Where(t => t.PurchaseId.HasValue))
            {
                purchases[download.PurchaseId!.Value].CreationDate = download.CreationDate;
            }
            _ = await database.SaveChangesAsync();

            var daily = (await report.GetAsync(new(start, start.AddDays(1), null, null, null, 2, 1), CancellationToken.None)).Data!;
            Assert.Equal((5L, 4L, 110L), (daily.Total, daily.Paid, daily.TotalGemsPaid));
            Assert.Equal(("question-paper", 2L, 2L), (daily.FileTypes[0].FileType, daily.FileTypes[0].Total, daily.FileTypes[0].Paid));
            Assert.Equal("Solved Paper", Assert.Single(daily.Items).FileTypeName);

            var firstPaperPage = (await report.GetPapersAsync(new(start, start.AddDays(1), null, null, null, 1, 1), CancellationToken.None)).Data!;
            Assert.Equal((2L, 5L, 4L, 110L), (firstPaperPage.TotalPapers, firstPaperPage.Total, firstPaperPage.Paid, firstPaperPage.TotalGemsPaid));
            var worksheet = Assert.Single(firstPaperPage.Items);
            Assert.Equal((10L, "Worksheet", 4L, 80L), (worksheet.PaperId, worksheet.PaperTitle, worksheet.TotalDownloads, worksheet.TotalGemsPaid));
            Assert.Equal(("question-paper", 2L), worksheet.FileTypes.Where(t => t.FileType == "question-paper").Select(t => (t.FileType, t.Total)).Single());

            var secondPaperPage = (await report.GetPapersAsync(new(start, start.AddDays(1), null, null, null, 2, 1), CancellationToken.None)).Data!;
            Assert.Equal((2L, 5L, 110L), (secondPaperPage.TotalPapers, secondPaperPage.Total, secondPaperPage.TotalGemsPaid));
            Assert.Equal(20, Assert.Single(secondPaperPage.Items).PaperId);

            var worksheetDetails = (await report.GetPaperEventsAsync(10, new(start, start.AddDays(1), null, "question-paper", null, 2, 1, BoardId: 501),
                CancellationToken.None)).Data!;
            Assert.Equal(2, worksheetDetails.Total);
            var worksheetEvent = Assert.Single(worksheetDetails.Items);
            Assert.Equal((10L, "Question", "Worksheets", "Question Paper", true, 20L, start),
                (worksheetEvent.PaperId, worksheetEvent.Variant, worksheetEvent.Classification, worksheetEvent.FileTypeName,
                    worksheetEvent.Paid, worksheetEvent.GemsPaid, worksheetEvent.DownloadedAt));

            var paidPapers = (await report.GetPapersAsync(new(start, start.AddDays(1), 310, "extra:8043", true, 1, 10, BoardId: 501),
                CancellationToken.None)).Data!;
            Assert.Equal((1L, 1L, 60L), (paidPapers.TotalPapers, paidPapers.Total, paidPapers.TotalGemsPaid));
            Assert.Equal("Solved Paper", Assert.Single(Assert.Single(paidPapers.Items).FileTypes).Name);

            var movedPaper = await database.Set<PastPaper>().AsTracking().SingleAsync(t => t.Id == 10);
            movedPaper.CurriculumBoardId = 2;
            _ = await database.SaveChangesAsync();

            var invalidBoardEvents = (await report.GetPaperEventsAsync(10, new(start, start.AddDays(1), null, null, null, 1, 10, BoardId: 502),
                CancellationToken.None)).Data!;
            Assert.Equal(0, invalidBoardEvents.Total);
            Assert.Empty(invalidBoardEvents.Items);

            var paid = (await report.GetAsync(new(start, start.AddDays(1), 310, "extra:8043", true, 1, 10), CancellationToken.None)).Data!;
            Assert.Equal((1L, 1L, 60L), (paid.Total, paid.Paid, paid.TotalGemsPaid));
            Assert.Equal("Worksheets", Assert.Single(paid.Items).Classification);
            Assert.Equal(("extra:8043", "Solved Paper", 60L), (paid.FileTypes[0].FileType, paid.FileTypes[0].Name, paid.FileTypes[0].GemsPaid));

            var quota = (await report.GetAsync(new(start.AddHours(1), start.AddHours(2), 310, "question-paper", true, 1, 10), CancellationToken.None)).Data!;
            var quotaDownload = Assert.Single(quota.Items);
            Assert.Equal((DownloadPaymentSource.SubscriptionQuota, true, 0L), (quotaDownload.PaymentSource, quotaDownload.Paid, quotaDownload.GemsPaid));

            var free = (await report.GetAsync(new(start, start.AddDays(1), 310, null, false, 1, 10), CancellationToken.None)).Data!;
            Assert.Equal((1L, 0L, 0L), (free.Total, free.Paid, free.TotalGemsPaid));
            Assert.Contains(free.FileTypes, type => type.FileType == "mark-scheme");

            var nextDay = (await report.GetAsync(new(start.AddDays(1), start.AddDays(2), null, null, null, 1, 10), CancellationToken.None)).Data!;
            Assert.Equal((1L, 10L), (nextDay.Total, nextDay.TotalGemsPaid));

            var firstBoard = (await report.GetAsync(new(start, start.AddDays(1), null, null, null, 1, 10, BoardId: 501), CancellationToken.None)).Data!;
            Assert.Equal((4L, 3L, 80L), (firstBoard.Total, firstBoard.Paid, firstBoard.TotalGemsPaid));
            Assert.All(firstBoard.Items, item => Assert.Equal(10, item.PaperId));
            Assert.DoesNotContain(firstBoard.FileTypes, type => type.FileType == "extra:6351");

            var secondBoard = (await report.GetAsync(new(start, start.AddDays(1), null, null, null, 1, 10, BoardId: 502), CancellationToken.None)).Data!;
            Assert.Equal((1L, 30L), (secondBoard.Total, secondBoard.TotalGemsPaid));
            Assert.Equal(20, Assert.Single(secondBoard.Items).PaperId);

            var wrongBoard = (await report.GetAsync(new(start, start.AddDays(1), 8344, null, null, 1, 10, BoardId: 501), CancellationToken.None)).Data!;
            Assert.Empty(wrongBoard.Items);

            await database.AddRangeAsync(
                new CurriculumResourceType { Id = 3, LegacyId = 9001, Name = "Catalog only", Slug = "catalog-only" },
                new CurriculumBoardResourceType { BoardId = 1, ResourceTypeId = 3 },
                new CurriculumBoardResourceType { BoardId = 2, ResourceTypeId = 3 },
                new CurriculumDocumentType { Id = 3, LegacyId = 9002, Name = "Catalog only file type", Code = "catalog" },
                new FileDownloadEvent
                {
                    ContentType = PurchasableContentType.PastPaper,
                    ContentId = 40,
                    Variant = "Extra:41",
                    ContentTitle = "Archived paper",
                    Channel = DownloadChannel.Website,
                    PaymentSource = DownloadPaymentSource.Free,
                    BoardId = 502,
                    ClassificationId = 9005,
                    Classification = "Archived classification",
                    FileType = "extra:9006",
                    FileTypeName = "Archived file type",
                    FileName = "archived.pdf",
                    CreationDate = start.AddYears(-1),
                });
            _ = await database.SaveChangesAsync();

            var utcDateBefore = DateOnly.FromDateTime(DateTime.UtcNow);
            var filterOptions = (await report.GetFiltersAsync(CancellationToken.None)).Data!;
            var calendarDate = DateOnly.ParseExact(filterOptions.TodayUtc, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            Assert.InRange(calendarDate, utcDateBefore, DateOnly.FromDateTime(DateTime.UtcNow));
            Assert.Equal([501, 502], filterOptions.Boards.Select(t => t.Value));
            Assert.Equal([501], Assert.Single(filterOptions.Classifications, item => item.Value == 310).BoardIds);
            Assert.Equal([502], Assert.Single(filterOptions.Classifications, item => item.Value == 8344).BoardIds);
            Assert.Equal([501, 502], Assert.Single(filterOptions.Classifications, item => item.Value == 9001).BoardIds);
            Assert.Contains(filterOptions.Classifications, item => item.Value == 8344 && item.Title == "Predicted Papers");
            Assert.Contains(filterOptions.Classifications, item => item.Value == 0 && item.Title == "Unclassified");
            Assert.Contains(filterOptions.Classifications, item => item.Value == 9001 && item.Title == "Catalog only");
            Assert.DoesNotContain(filterOptions.Classifications, item => item.Value == 9005);
            Assert.Contains(filterOptions.FileTypes, item => item.Value == "extra:6351" && item.Title == "Insert");
            Assert.Contains(filterOptions.FileTypes, item => item.Value == "extra:9002" && item.Title == "Catalog only file type");
            Assert.DoesNotContain(filterOptions.FileTypes, item => item.Value == "extra:9006");
            _ = Assert.Single(filterOptions.Classifications, item => item.Value == 310);
            _ = Assert.Single(filterOptions.FileTypes, item => item.Value == "extra:8043");

            var archived = (await report.GetAsync(new(start.AddYears(-1), start, 9005, "extra:9006", null, 1, 10, BoardId: 502), CancellationToken.None)).Data!;
            Assert.Equal("Archived paper", Assert.Single(archived.Items).PaperTitle);

            await RecordAsync(30, 31, "Unclassified paper", PastPaperFileKind.Extra, "other.pdf", 1, null, null, null, DownloadPaymentSource.Free);
            await RecordAsync(30, 32, "Unclassified paper", PastPaperFileKind.Extra, "owned.pdf", 1, null, null, null, DownloadPaymentSource.Owned);
            var unclassified = (await report.GetAsync(new(start, DateTimeOffset.UtcNow.AddDays(1), 0, "other", false, 1, 10, BoardId: 501), CancellationToken.None)).Data!;
            Assert.Equal("Unclassified paper", Assert.Single(unclassified.Items).PaperTitle);

            var sales = (await report.GetSalesAsync(new(start, start.AddDays(1), null, null, null, 1, 10), CancellationToken.None)).Data!;
            Assert.Equal(4L, sales.Total);
            Assert.Equal(110L, sales.Items.Sum(t => t.GemsPaid));
            Assert.All(sales.Items, item => Assert.Equal(DateOnly.FromDateTime(start.Date), item.Day));
            Assert.Contains(sales.Items, item => item.PaidBy == SpendSource.SubscriptionQuota && item.GemsPaid == 0);

            _ = database.Set<ContentPurchase>().Add(new()
            {
                UserId = 10,
                ContentType = PurchasableContentType.PastPaper,
                ContentId = 30,
                Variant = "Answer",
                Points = 15,
                PaidBy = SpendSource.Points,
                CreationDate = start.AddHours(3),
                BoardId = 501,
                FileType = "mark-scheme",
            });
            for (var index = 0; index < 5; index++)
            {
                _ = database.Set<FileDownloadEvent>().Add(new()
                {
                    ContentType = PurchasableContentType.PastPaper,
                    ContentId = 20,
                    Variant = "Extra:21",
                    ContentTitle = "Predicted paper",
                    BoardId = 502,
                    ClassificationId = 8344,
                    FileType = "extra:6351",
                    FileTypeName = "Insert",
                    FileName = "insert.pdf",
                    CreationDate = start.AddHours(3),
                    Channel = DownloadChannel.ExamImport,
                    PaymentSource = DownloadPaymentSource.Owned,
                });
            }
            _ = await database.SaveChangesAsync();

            var combined = (await report.GetPapersAsync(new(start, start.AddDays(1), null, null, null, 1, 10), CancellationToken.None)).Data!;
            Assert.Equal(20L, combined.Items[0].PaperId);
            Assert.Equal(125L, combined.TotalGemsPaid);
            Assert.Equal(5L, combined.TotalPurchases);
            Assert.Equal(1L, combined.QuotaPurchases);
            var salesOnly = Assert.Single(combined.Items, t => t.PaperId == 30);
            Assert.Equal((0L, 15L), (salesOnly.TotalDownloads, salesOnly.TotalGemsPaid));

            var importsQuery = new GamaEdtech.Data.Dto.DownloadReport.DownloadReportQueryDto(start, start.AddDays(1), null, null, null, 1, 10,
                Channel: DownloadChannel.ExamImport);
            var imports = (await report.GetPapersAsync(importsQuery, CancellationToken.None)).Data!;
            Assert.Equal((5L, 0L, 0L), (imports.Total, imports.TotalGemsPaid, imports.TotalPurchases));
            var importEvents = (await report.GetPaperEventsAsync(20, importsQuery, CancellationToken.None)).Data!;
            Assert.All(importEvents.Items, t => Assert.Equal(DownloadChannel.ExamImport, t.Channel));
            var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            var importJson = JsonSerializer.SerializeToElement(importEvents.Items[0], jsonOptions);
            Assert.Equal("ExamImport", importJson.GetProperty("channel").GetString());
            Assert.Equal("Owned", importJson.GetProperty("paymentSource").GetString());
            var saleJson = JsonSerializer.SerializeToElement(sales.Items[0], jsonOptions);
            Assert.Equal("PastPaper", saleJson.GetProperty("contentType").GetString());
            Assert.Equal(sales.Items[0].PaidBy.Name, saleJson.GetProperty("paidBy").GetString());
            Assert.Contains(filterOptions.Channels, t => t.Value == nameof(DownloadChannel.ExamImport));

            async Task RecordAsync(long paperId, long fileId, string title, PastPaperFileKind kind, string fileName, int boardId, int? curriculumPaperId,
                int? curriculumResourceTypeId, int? documentTypeId, DownloadPaymentSource payment, long points = 0)
            {
                var variant = kind == PastPaperFileKind.Extra ? $"Extra:{fileId.ToString(CultureInfo.InvariantCulture)}" : kind.Name;
                var labels = await recorder.GetPaperLabelsAsync(new PastPaperDownloadDto
                {
                    PaperId = paperId,
                    PaperTitle = title,
                    Variant = variant,
                    Kind = kind,
                    Points = 0,
                    Privileged = false,
                    Path = fileName,
                    DownloadName = fileName,
                    CurriculumBoardId = boardId,
                    CurriculumPaperId = curriculumPaperId,
                    CurriculumResourceTypeId = curriculumResourceTypeId,
                    CurriculumDocumentTypeId = documentTypeId,
                });
                long? purchaseId = null;
                if (payment == DownloadPaymentSource.Points || payment == DownloadPaymentSource.SubscriptionQuota)
                {
                    var purchase = new ContentPurchase
                    {
                        UserId = nextBuyer++,
                        ContentType = PurchasableContentType.PastPaper,
                        ContentId = paperId,
                        Variant = variant,
                        Points = payment == DownloadPaymentSource.Points ? points : 45,
                        PaidBy = payment == DownloadPaymentSource.Points ? SpendSource.Points : SpendSource.SubscriptionQuota,
                        CreationDate = DateTimeOffset.UtcNow,
                        BoardId = labels.BoardId,
                        ClassificationId = labels.ClassificationId,
                        FileType = labels.FileType,
                    };
                    _ = database.Set<ContentPurchase>().Add(purchase);
                    _ = await database.SaveChangesAsync();
                    purchaseId = purchase.Id;
                }

                await recorder.RecordAsync(new()
                {
                    ContentType = PurchasableContentType.PastPaper,
                    ContentId = paperId,
                    Variant = variant,
                    ContentTitle = title,
                    FileName = fileName,
                    FileType = labels.FileType,
                    FileTypeName = labels.FileTypeName,
                    BoardId = labels.BoardId,
                    ClassificationId = labels.ClassificationId,
                    Classification = labels.Classification,
                    Channel = DownloadChannel.Website,
                    PaymentSource = payment,
                    PurchaseId = purchaseId,
                    CreationDate = DateTimeOffset.UtcNow,
                });
            }
        }
    }
}
