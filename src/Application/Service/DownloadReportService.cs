namespace GamaEdtech.Application.Service
{
    using System.Globalization;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Data.Dto.DownloadReport;
    using GamaEdtech.Data.Dto.Taxonomy;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Logging;

    using static DownloadReportTaxonomy;
    using static GamaEdtech.Common.Core.Constants;

    public sealed class DownloadReportService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor,
        Lazy<ILogger<DownloadReportService>> logger)
        : ServiceBase<DownloadReportService>(unitOfWorkProvider, httpContextAccessor, logger), IDownloadReportService
    {
        public Task<ResultData<DownloadReportFiltersDto>> GetFiltersAsync(CancellationToken cancellationToken) => ReadAsync(async uow =>
        {
            // Use the same catalog and public ids as the paper admin. Include options with no downloads.
            var boardCatalog = await NativeTaxonomySource.RowsAsync(uow, LegacyTaxonomyKinds.Board, parentKey: null);
            var classificationCatalog = await NativeTaxonomySource.RowsAsync(uow, LegacyTaxonomyKinds.Classification, parentKey: null);
            var fileTypeCatalog = await NativeTaxonomySource.RowsAsync(uow, LegacyTaxonomyKinds.ExtraFileType, parentKey: null);

            cancellationToken.ThrowIfCancellationRequested();
            var boards = boardCatalog
                .Select(t => new DownloadReportOptionDto<int>(t.Id, TaxonomyTitle(t.Title, "Board", t.Id)))
                .OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Value).ToList();
            var classifications = classificationCatalog.GroupBy(t => t.Id)
                .Select(group => new DownloadReportClassificationOptionDto(group.Key,
                    TaxonomyTitle(group.First().Title, "Classification", group.Key), BoardIds(group.SelectMany(t => t.Parent.Split('+')))))
                .OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Value)
                .Append(new(0, "Unclassified", [.. boards.Select(t => t.Value)]))
                .ToList();
            var extraFileTypes = fileTypeCatalog
                .Select(t => new DownloadReportOptionDto<string>(ExtraFileTypeKey(t.Id), TaxonomyTitle(t.Title, "File type", t.Id)))
                .OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Value, StringComparer.Ordinal);

            return new DownloadReportFiltersDto(DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), boards, classifications,
                [new("question-paper", "Question Paper"), new("mark-scheme", "Mark Scheme"), .. extraFileTypes, new("other", "Other")],
                [new(DownloadChannel.Website.Name, "Website"), new(DownloadChannel.ExamImport.Name, "Exam import")]);
        });

        public Task<ResultData<DownloadReportDto>> GetAsync(DownloadReportQueryDto query, CancellationToken cancellationToken) => ReadAsync(async uow =>
        {
            var events = FilteredEvents(uow, query);
            var (total, paid, gemsPaid, purchases, quotaPurchases, types) = await GetTotalsAsync(events, FilteredSales(uow, query), cancellationToken);
            var items = await GetEventPageAsync(events, query, cancellationToken);
            return new DownloadReportDto(total, paid, gemsPaid, types, items, purchases, quotaPurchases);
        });

        public Task<ResultData<DownloadPaperReportDto>> GetPapersAsync(DownloadReportQueryDto query, CancellationToken cancellationToken) => ReadAsync(async uow =>
        {
            var events = FilteredEvents(uow, query);
            var sales = FilteredSales(uow, query);
            var (total, paid, gemsPaid, purchases, quotaPurchases, types) = await GetTotalsAsync(events, sales, cancellationToken);
            var papers = events.Select(t => new { t.ContentId, Downloads = 1L })
                .Concat(sales.Select(t => new { t.ContentId, Downloads = 0L }))
                .GroupBy(t => t.ContentId)
                .Select(g => new { ContentId = g.Key, Downloads = g.Sum(t => t.Downloads) });
            var totalPapers = await papers.LongCountAsync(cancellationToken);
            var pageIds = await papers.OrderByDescending(t => t.Downloads).ThenBy(t => t.ContentId).Select(t => t.ContentId)
                .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToArrayAsync(cancellationToken);

            var pageEvents = events.Where(t => pageIds.Contains(t.ContentId));
            var eventTitles = await pageEvents.GroupBy(t => t.ContentId)
                .Select(g => new { ContentId = g.Key, Title = g.Max(t => t.ContentTitle)! })
                .ToDictionaryAsync(t => t.ContentId, t => t.Title, cancellationToken);
            var salesOnlyIds = pageIds.Where(id => !eventTitles.ContainsKey(id)).ToArray();
            var paperTitles = await uow.GetRepository<PastPaper>().GetManyQueryable(t => salesOnlyIds.Contains(t.Id))
                .ToDictionaryAsync(t => t.Id, t => t.Title, cancellationToken);
            var counts = await pageEvents.GroupBy(t => new { t.ContentId, t.FileType })
                .Select(g => new { g.Key.ContentId, g.Key.FileType, Name = g.Max(t => t.FileTypeName)!, Total = g.LongCount() })
                .ToListAsync(cancellationToken);
            var gemsByPaper = await sales.Where(t => t.PaidBy == SpendSource.Points && pageIds.Contains(t.ContentId)).GroupBy(t => t.ContentId)
                .Select(g => new { ContentId = g.Key, GemsPaid = g.Sum(t => t.Points) })
                .ToDictionaryAsync(t => t.ContentId, t => t.GemsPaid, cancellationToken);

            var countsByPaper = counts.ToLookup(t => t.ContentId);
            List<DownloadPaperReportRowDto> rows = [.. pageIds.Select(paperId =>
            {
                var breakdown = countsByPaper[paperId];
                var title = eventTitles.GetValueOrDefault(paperId) ?? paperTitles.GetValueOrDefault(paperId)
                    ?? $"Paper #{paperId.ToString(CultureInfo.InvariantCulture)}";
                return new DownloadPaperReportRowDto(paperId, title, breakdown.Sum(t => t.Total), gemsByPaper.GetValueOrDefault(paperId),
                    [.. breakdown.OrderBy(t => t.FileType).Select(t => new DownloadPaperFileTypeCountDto(t.FileType, t.Name, t.Total))]);
            })];

            return new DownloadPaperReportDto(total, paid, gemsPaid, totalPapers, types, rows, purchases, quotaPurchases);
        });

        public Task<ResultData<DownloadPaperEventsDto>> GetPaperEventsAsync(long paperId, DownloadReportQueryDto query, CancellationToken cancellationToken) => ReadAsync(async uow =>
        {
            var events = FilteredEvents(uow, query).Where(t => t.ContentId == paperId);
            var total = await events.LongCountAsync(cancellationToken);
            return new DownloadPaperEventsDto(total, await GetEventPageAsync(events, query, cancellationToken));
        });

        public Task<ResultData<DownloadSalesReportDto>> GetSalesAsync(DownloadReportQueryDto query, CancellationToken cancellationToken,
            PurchasableContentType? contentType = null) => ReadAsync(async uow =>
        {
            var sales = FilteredSales(uow, query, contentType)
                .GroupBy(t => new { Day = t.CreationDate.Date, t.ContentType, t.ContentId, t.Variant, t.PaidBy })
                .Select(g => new
                {
                    g.Key.Day,
                    g.Key.ContentType,
                    g.Key.ContentId,
                    g.Key.Variant,
                    g.Key.PaidBy,
                    Purchases = g.LongCount(),
                    GemsPaid = g.Sum(t => t.PaidBy == SpendSource.Points ? t.Points : 0L),
                });
            var total = await sales.LongCountAsync(cancellationToken);
            var rows = await sales.OrderByDescending(t => t.Day).ThenBy(t => t.ContentId).ThenBy(t => t.Variant).ThenBy(t => t.PaidBy)
                .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToListAsync(cancellationToken);
            return new DownloadSalesReportDto(total, [.. rows.Select(t => new DownloadSalesRowDto(DateOnly.FromDateTime(t.Day),
                t.ContentType, t.ContentId, t.Variant, t.PaidBy, t.Purchases, t.GemsPaid))]);
        });

        private async Task<ResultData<T>> ReadAsync<T>(Func<IUnitOfWork, Task<T>> read)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork(trackChanges: false);
                return new(OperationResult.Succeeded) { Data = await read(uow) };
            }
            catch (Exception exc) when (exc is not OperationCanceledException)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = "The download report could not be loaded." }] };
            }
        }

        private static IQueryable<FileDownloadEvent> FilteredEvents(IUnitOfWork uow, DownloadReportQueryDto query)
        {
            var events = uow.GetRepository<FileDownloadEvent>()
                .GetManyQueryable(t => t.ContentType == PurchasableContentType.PastPaper && t.CreationDate >= query.From && t.CreationDate < query.ToExclusive);
            if (query.BoardId is int boardId)
            {
                events = events.Where(t => t.BoardId == boardId);
            }
            if (query.ClassificationId is int classificationId)
            {
                events = classificationId == 0
                    ? events.Where(t => t.ClassificationId == null || t.ClassificationId == 0)
                    : events.Where(t => t.ClassificationId == classificationId);
            }
            if (!string.IsNullOrWhiteSpace(query.FileType))
            {
                var type = query.FileType.Trim().ToLowerInvariant();
                events = events.Where(t => t.FileType == type);
            }
            if (query.Paid is bool paid)
            {
                events = paid
                    ? events.Where(t => t.PaymentSource == DownloadPaymentSource.Points || t.PaymentSource == DownloadPaymentSource.SubscriptionQuota)
                    : events.Where(t => t.PaymentSource == DownloadPaymentSource.Free);
            }
            if (query.Channel is { } channel)
            {
                events = events.Where(t => t.Channel == channel);
            }

            return events;
        }

        private static IQueryable<ContentPurchase> FilteredSales(IUnitOfWork uow, DownloadReportQueryDto query, PurchasableContentType? contentType = null)
        {
            var typeFilter = contentType ?? PurchasableContentType.PastPaper;
            var sales = uow.GetRepository<ContentPurchase>().GetManyQueryable(t => t.ContentType == typeFilter
                && t.CreationDate >= query.From && t.CreationDate < query.ToExclusive
                && (t.PaidBy == SpendSource.Points || t.PaidBy == SpendSource.SubscriptionQuota));
            // Exam imports only read eligible files. Past-paper purchases are completed on the website.
            if (query.Paid == false || query.Channel == DownloadChannel.ExamImport)
            {
                return sales.Where(t => false);
            }
            if (query.BoardId is int boardId)
            {
                sales = sales.Where(t => t.BoardId == boardId);
            }
            if (query.ClassificationId is int classificationId)
            {
                sales = classificationId == 0
                    ? sales.Where(t => t.ClassificationId == null || t.ClassificationId == 0)
                    : sales.Where(t => t.ClassificationId == classificationId);
            }
            if (!string.IsNullOrWhiteSpace(query.FileType))
            {
                var type = query.FileType.Trim().ToLowerInvariant();
                sales = sales.Where(t => t.FileType == type);
            }

            return sales;
        }

        private static async Task<(long Total, long Paid, long GemsPaid, long Purchases, long QuotaPurchases, List<DownloadFileTypeTotalsDto> Types)> GetTotalsAsync(
            IQueryable<FileDownloadEvent> events, IQueryable<ContentPurchase> sales, CancellationToken cancellationToken)
        {
            var salesByType = await sales.GroupBy(t => t.FileType ?? "other")
                .Select(g => new
                {
                    FileType = g.Key,
                    Purchases = g.LongCount(),
                    QuotaPurchases = g.Sum(t => t.PaidBy == SpendSource.SubscriptionQuota ? 1L : 0L),
                    GemsPaid = g.Sum(t => t.PaidBy == SpendSource.Points ? t.Points : 0L),
                }).ToDictionaryAsync(t => t.FileType, cancellationToken);
            var traffic = await events.GroupBy(t => t.FileType)
                .Select(g => new
                {
                    FileType = g.Key,
                    Name = g.Max(t => t.FileTypeName)!,
                    Total = g.LongCount(),
                    Paid = g.Sum(t => t.PaymentSource == DownloadPaymentSource.Points || t.PaymentSource == DownloadPaymentSource.SubscriptionQuota ? 1L : 0L),
                }).ToListAsync(cancellationToken);
            List<DownloadFileTypeTotalsDto> types = [.. traffic.OrderByDescending(t => t.Total).ThenBy(t => t.FileType)
                .Select(t => new DownloadFileTypeTotalsDto(t.FileType, t.Name, t.Total, t.Paid, salesByType.GetValueOrDefault(t.FileType)?.GemsPaid ?? 0L))];
            return (types.Sum(t => t.Total), types.Sum(t => t.Paid), salesByType.Values.Sum(t => t.GemsPaid),
                salesByType.Values.Sum(t => t.Purchases), salesByType.Values.Sum(t => t.QuotaPurchases), types);
        }

        private static Task<List<DownloadReportRowDto>> GetEventPageAsync(IQueryable<FileDownloadEvent> events, DownloadReportQueryDto query,
            CancellationToken cancellationToken) =>
            events.OrderByDescending(t => t.CreationDate).ThenByDescending(t => t.Id)
                .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
                .Select(t => new DownloadReportRowDto(t.Id, t.ContentId, t.Variant, t.ContentTitle, t.ClassificationId,
                    t.Classification, t.FileType, t.FileTypeName, t.FileName, t.Purchase != null && t.Purchase.PaidBy == SpendSource.Points ? t.Purchase.Points : 0L,
                    t.CreationDate, t.PaymentSource, t.Channel))
                .ToListAsync(cancellationToken);

        private static int[] BoardIds(IEnumerable<string> keys) =>
            [.. keys.Select(key => int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : 0)
                .Where(id => id > 0).Distinct().Order()];
    }
}
