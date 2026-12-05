namespace GamaEdtech.Test.Application
{
    using System.Globalization;

    using GamaEdtech.Application.Service;
    using GamaEdtech.Common.DataAccess.Context;
    using GamaEdtech.Common.DataAccess.Repositories;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.Taxonomy;
    using GamaEdtech.Domain.Entity;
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
                new(() => NullLogger<DownloadReportService>.Instance));
            var start = new DateTimeOffset(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);

            await database.AddRangeAsync(
                new LegacyTaxonomyItem { Id = 501, Kind = LegacyTaxonomyKinds.Board, Title = "First board" },
                new LegacyTaxonomyItem { Id = 502, Kind = LegacyTaxonomyKinds.Board, Title = "Second board" },
                new LegacyTaxonomyItem
                {
                    Id = 310,
                    Kind = LegacyTaxonomyKinds.Classification,
                    Title = "Worksheets",
                    Parents = [new() { ParentKey = "501" }],
                },
                new LegacyTaxonomyItem { Id = 8344, Kind = LegacyTaxonomyKinds.Classification, Title = "Predicted Papers", Parent = "502", IsDeleted = true },
                new LegacyTaxonomyItem { Id = 8043, Kind = LegacyTaxonomyKinds.ExtraFileType, Title = "Solved Paper" },
                new LegacyTaxonomyItem { Id = 6351, Kind = LegacyTaxonomyKinds.ExtraFileType, Title = "Insert", IsDeleted = true },
                new PastPaper { Id = 10, Title = "Worksheet", CoreBoardId = 501, CorePaperTypeId = 310 },
                new PastPaper { Id = 20, Title = "Predicted paper", CoreBoardId = 502, CorePaperTypeId = 8344 });
            _ = await database.SaveChangesAsync();

            await report.RecordAsync(new(10, 11, "Worksheet", 310, PastPaperFileKind.Question, null, "question.pdf"), 20);
            await report.RecordAsync(new(10, 12, "Worksheet", 310, PastPaperFileKind.QuestionWord, null, "question.docx"), 0);
            await report.RecordAsync(new(10, 13, "Worksheet", 310, PastPaperFileKind.Answer, null, "mark-scheme.pdf"), 0);
            await report.RecordAsync(new(10, 14, "Worksheet", 310, PastPaperFileKind.Extra, 8043, "solved.pdf"), 60);
            await report.RecordAsync(new(20, 21, "Predicted paper", 8344, PastPaperFileKind.Extra, 6351, "insert.pdf"), 30);
            await report.RecordAsync(new(10, 14, "Worksheet", 310, PastPaperFileKind.Extra, 8043, "solved.pdf"), 10);
            var events = await database.Set<FileDownloadEvent>().OrderBy(t => t.Id).ToListAsync();
            for (var index = 0; index < events.Count; index++)
            {
                events[index].CreationDate = start.AddHours(index);
            }
            events[^2].CreationDate = start.AddDays(1).AddTicks(-1);
            events[^1].CreationDate = start.AddDays(1);
            _ = await database.SaveChangesAsync();

            var daily = await report.GetAsync(new(start, start.AddDays(1), null, null, null, 2, 1), CancellationToken.None);
            Assert.Equal((5L, 3L, 110L), (daily.Total, daily.Paid, daily.TotalGemsPaid));
            Assert.Equal(("question-paper", 2L), (daily.FileTypes[0].FileType, daily.FileTypes[0].Total));
            Assert.Equal("Solved Paper", Assert.Single(daily.Items).FileTypeName);

            var firstPaperPage = await report.GetPapersAsync(new(start, start.AddDays(1), null, null, null, 1, 1), CancellationToken.None);
            Assert.Equal((2L, 5L, 3L, 110L), (firstPaperPage.TotalPapers, firstPaperPage.Total, firstPaperPage.Paid, firstPaperPage.TotalGemsPaid));
            var worksheet = Assert.Single(firstPaperPage.Items);
            Assert.Equal((10L, "Worksheet", 4L, 80L), (worksheet.PaperId, worksheet.PaperTitle, worksheet.TotalDownloads, worksheet.TotalGemsPaid));
            Assert.Equal(("question-paper", 2L), worksheet.FileTypes.Where(t => t.FileType == "question-paper").Select(t => (t.FileType, t.Total)).Single());

            var secondPaperPage = await report.GetPapersAsync(new(start, start.AddDays(1), null, null, null, 2, 1), CancellationToken.None);
            Assert.Equal((2L, 5L, 110L), (secondPaperPage.TotalPapers, secondPaperPage.Total, secondPaperPage.TotalGemsPaid));
            Assert.Equal(20, Assert.Single(secondPaperPage.Items).PaperId);

            var worksheetDetails = await report.GetPaperEventsAsync(10, new(start, start.AddDays(1), null, "question-paper", null, 2, 1, BoardId: 501),
                CancellationToken.None);
            Assert.Equal(2, worksheetDetails.Total);
            var worksheetEvent = Assert.Single(worksheetDetails.Items);
            Assert.Equal((10L, 11L, "Worksheets", "Question Paper", true, 20L, start),
                (worksheetEvent.PaperId, worksheetEvent.FileId, worksheetEvent.Classification, worksheetEvent.FileTypeName,
                    worksheetEvent.Paid, worksheetEvent.GemsPaid, worksheetEvent.DownloadedAt));

            var paidPapers = await report.GetPapersAsync(new(start, start.AddDays(1), 310, "extra:8043", true, 1, 10, BoardId: 501),
                CancellationToken.None);
            Assert.Equal((1L, 1L, 60L), (paidPapers.TotalPapers, paidPapers.Total, paidPapers.TotalGemsPaid));
            Assert.Equal("Solved Paper", Assert.Single(Assert.Single(paidPapers.Items).FileTypes).Name);

            var invalidBoardEvents = await report.GetPaperEventsAsync(10, new(start, start.AddDays(1), null, null, null, 1, 10, BoardId: 502),
                CancellationToken.None);
            Assert.Equal(0, invalidBoardEvents.Total);
            Assert.Empty(invalidBoardEvents.Items);

            var paid = await report.GetAsync(new(start, start.AddDays(1), 310, "extra:8043", true, 1, 10), CancellationToken.None);
            Assert.Equal((1L, 1L, 60L), (paid.Total, paid.Paid, paid.TotalGemsPaid));
            Assert.Equal("Worksheets", Assert.Single(paid.Items).Classification);
            Assert.Equal(("extra:8043", "Solved Paper", 60L), (paid.FileTypes[0].FileType, paid.FileTypes[0].Name, paid.FileTypes[0].GemsPaid));

            var free = await report.GetAsync(new(start, start.AddDays(1), 310, null, false, 1, 10), CancellationToken.None);
            Assert.Equal((2L, 0L, 0L), (free.Total, free.Paid, free.TotalGemsPaid));
            Assert.Contains(free.FileTypes, type => type.FileType == "mark-scheme");

            var nextDay = await report.GetAsync(new(start.AddDays(1), start.AddDays(2), null, null, null, 1, 10), CancellationToken.None);
            Assert.Equal((1L, 10L), (nextDay.Total, nextDay.TotalGemsPaid));

            var firstBoard = await report.GetAsync(new(start, start.AddDays(1), null, null, null, 1, 10, BoardId: 501), CancellationToken.None);
            Assert.Equal((4L, 2L, 80L), (firstBoard.Total, firstBoard.Paid, firstBoard.TotalGemsPaid));
            Assert.All(firstBoard.Items, item => Assert.Equal(10, item.PaperId));
            Assert.DoesNotContain(firstBoard.FileTypes, type => type.FileType == "extra:6351");

            var secondBoard = await report.GetAsync(new(start, start.AddDays(1), null, null, null, 1, 10, BoardId: 502), CancellationToken.None);
            Assert.Equal((1L, 30L), (secondBoard.Total, secondBoard.TotalGemsPaid));
            Assert.Equal(20, Assert.Single(secondBoard.Items).PaperId);

            var wrongBoard = await report.GetAsync(new(start, start.AddDays(1), 8344, null, null, 1, 10, BoardId: 501), CancellationToken.None);
            Assert.Empty(wrongBoard.Items);

            await database.AddRangeAsync(
                new LegacyTaxonomyItem
                {
                    Id = 9001,
                    Kind = LegacyTaxonomyKinds.Classification,
                    Title = "Catalog only",
                    Parents = [new() { ParentKey = "501" }, new() { ParentKey = "502" }],
                },
                new LegacyTaxonomyItem { Id = 9002, Kind = LegacyTaxonomyKinds.ExtraFileType, Title = "Catalog only file type" },
                new PastPaper
                {
                    Id = 30,
                    Title = "Paper with uncatalogued types",
                    CoreBoardId = 501,
                    CorePaperTypeId = 9003,
                    Files = [new() { Id = 32, Kind = PastPaperFileKind.Extra, CoreTypeId = 9004, Path = "current.pdf" }],
                },
                new PastPaper { Id = 40, Title = "Archived paper", CoreBoardId = 502, IsDeleted = true },
                new FileDownloadEvent
                {
                    PaperId = 40,
                    FileId = 41,
                    PaperTitle = "Archived paper",
                    ClassificationId = 9005,
                    Classification = "Archived classification",
                    FileType = "extra:9006",
                    FileTypeName = "Archived file type",
                    FileName = "archived.pdf",
                    CreationDate = start.AddYears(-1),
                });
            _ = await database.SaveChangesAsync();

            var utcDateBefore = DateOnly.FromDateTime(DateTime.UtcNow);
            var filterOptions = await report.GetFiltersAsync(CancellationToken.None);
            var calendarDate = DateOnly.ParseExact(filterOptions.TodayUtc, "yyyy-MM-dd", CultureInfo.InvariantCulture);
            Assert.InRange(calendarDate, utcDateBefore, DateOnly.FromDateTime(DateTime.UtcNow));
            Assert.Equal([501, 502], filterOptions.Boards.Select(t => t.Value));
            Assert.Equal([501], Assert.Single(filterOptions.Classifications, item => item.Value == 310).BoardIds);
            Assert.Equal([502], Assert.Single(filterOptions.Classifications, item => item.Value == 8344).BoardIds);
            Assert.Equal([501, 502], Assert.Single(filterOptions.Classifications, item => item.Value == 9001).BoardIds);
            Assert.Equal([501], Assert.Single(filterOptions.Classifications, item => item.Value == 9003).BoardIds);
            Assert.Equal([502], Assert.Single(filterOptions.Classifications, item => item.Value == 9005).BoardIds);
            Assert.Contains(filterOptions.Classifications, item => item.Value == 8344 && item.Title == "Predicted Papers");
            Assert.Contains(filterOptions.Classifications, item => item.Value == 0 && item.Title == "Unclassified");
            Assert.Contains(filterOptions.Classifications, item => item.Value == 9001 && item.Title == "Catalog only");
            Assert.Contains(filterOptions.Classifications, item => item.Value == 9003 && item.Title == "Classification #9003");
            Assert.Contains(filterOptions.Classifications, item => item.Value == 9005 && item.Title == "Archived classification");
            Assert.Contains(filterOptions.FileTypes, item => item.Value == "extra:6351" && item.Title == "Insert");
            Assert.Contains(filterOptions.FileTypes, item => item.Value == "extra:9002" && item.Title == "Catalog only file type");
            Assert.Contains(filterOptions.FileTypes, item => item.Value == "extra:9004" && item.Title == "File type #9004");
            Assert.Contains(filterOptions.FileTypes, item => item.Value == "extra:9006" && item.Title == "Archived file type");
            _ = Assert.Single(filterOptions.Classifications, item => item.Value == 310);
            _ = Assert.Single(filterOptions.FileTypes, item => item.Value == "extra:8043");

            var archived = await report.GetAsync(new(start.AddYears(-1), start, 9005, "extra:9006", null, 1, 10), CancellationToken.None);
            Assert.Equal("Archived paper", Assert.Single(archived.Items).PaperTitle);

            await report.RecordAsync(new(30, 31, "Unclassified paper", null, PastPaperFileKind.Extra, null, "other.pdf"), 0);
            var unclassified = await report.GetAsync(new(start, DateTimeOffset.UtcNow.AddDays(1), 0, "other", null, 1, 10), CancellationToken.None);
            Assert.Equal("Unclassified paper", Assert.Single(unclassified.Items).PaperTitle);
        }
    }
}
