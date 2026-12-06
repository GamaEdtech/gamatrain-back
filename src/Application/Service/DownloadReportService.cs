namespace GamaEdtech.Application.Service
{
    using System.Globalization;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.DownloadReport;
    using GamaEdtech.Data.Dto.Taxonomy;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Logging;

    public sealed class DownloadReportService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<ILogger<DownloadReportService>> logger)
        : IDownloadReportService
    {
        public async Task RecordAsync(PaperDownloadDetailsDto file, DownloadPaymentSource paymentSource, long gemsPaid = 0)
        {
            ArgumentNullException.ThrowIfNull(file);

            try
            {
                var uow = unitOfWorkProvider.Value.CreateUnitOfWork();
                // Snapshot the keys and names from the file lookup in a single trip to SQL.
                var board = uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => t.Id == file.CurriculumBoardId && t.LegacyId > 0)
                    .Select(t => new { Kind = nameof(CurriculumBoard), Id = t.LegacyId!.Value, Name = (string?)null });
                var paper = uow.GetRepository<CurriculumPaper, int>().GetManyQueryable(t => t.Id == file.CurriculumPaperId && t.LegacyId > 0)
                    .Select(t => new { Kind = nameof(CurriculumPaper), Id = t.LegacyId!.Value, t.Name });
                var resource = uow.GetRepository<CurriculumResourceType, int>().GetManyQueryable(t => t.Id == file.CurriculumResourceTypeId && t.LegacyId > 0)
                    .Select(t => new { Kind = nameof(CurriculumResourceType), Id = t.LegacyId!.Value, t.Name });
                var documentTypeId = file.Kind == PastPaperFileKind.Extra ? file.CurriculumDocumentTypeId : null;
                var document = uow.GetRepository<CurriculumDocumentType, int>().GetManyQueryable(t => t.Id == documentTypeId && t.LegacyId > 0)
                    .Select(t => new { Kind = nameof(CurriculumDocumentType), Id = t.LegacyId!.Value, t.Name });
                var catalog = await board.Concat(paper).Concat(resource).Concat(document).ToDictionaryAsync(t => t.Kind);
                var classification = catalog.GetValueOrDefault(nameof(CurriculumPaper)) ?? catalog.GetValueOrDefault(nameof(CurriculumResourceType));
                var extraType = catalog.GetValueOrDefault(nameof(CurriculumDocumentType));
                var (type, name) = file.Kind switch
                {
                    _ when file.Kind == PastPaperFileKind.Question || file.Kind == PastPaperFileKind.QuestionWord => ("question-paper", "Question Paper"),
                    _ when file.Kind == PastPaperFileKind.Answer => ("mark-scheme", "Mark Scheme"),
                    _ when extraType is not null => (ExtraFileTypeKey(extraType.Id), TaxonomyTitle(extraType.Name, "File type", extraType.Id)),
                    _ => ("other", "Other"),
                };
                var paperTitle = file.PaperTitle ?? $"Paper #{file.PaperId.ToString(CultureInfo.InvariantCulture)}";

                uow.GetRepository<FileDownloadEvent>().Add(new()
                {
                    PaperId = file.PaperId,
                    FileId = file.FileId,
                    PaperTitle = Truncate(paperTitle, 512),
                    BoardId = catalog.GetValueOrDefault(nameof(CurriculumBoard))?.Id,
                    ClassificationId = classification?.Id,
                    Classification = classification is null ? null : Truncate(TaxonomyTitle(classification.Name, "Classification", classification.Id), 200),
                    FileType = type,
                    FileTypeName = Truncate(name, 200),
                    FileName = Truncate(file.FileName, 512),
                    PaymentSource = paymentSource,
                    GemsPaid = paymentSource == DownloadPaymentSource.Points ? gemsPaid : 0,
                    CreationDate = DateTimeOffset.UtcNow,
                });
                _ = await uow.SaveChangesAsync();
            }
            catch (Exception exc)
            {
                // A reporting failure must not withhold a file the customer may already have paid for.
                logger.Value.LogException(exc);
            }
        }

        public async Task<DownloadReportFiltersDto> GetFiltersAsync(CancellationToken cancellationToken)
        {
            var uow = unitOfWorkProvider.Value.CreateUnitOfWork(trackChanges: false);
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

            return new(DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), [.. boards], classifications,
                [new("question-paper", "Question Paper"), new("mark-scheme", "Mark Scheme"), .. extraFileTypes, new("other", "Other")]);
        }

        public async Task<DownloadReportDto> GetAsync(DownloadReportQueryDto query, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(query);
            var events = FilteredEvents(query);
            var types = await GetFileTypeTotalsAsync(events, cancellationToken);
            var items = await GetEventPageAsync(events, query, cancellationToken);
            return new(types.Sum(t => t.Total), types.Sum(t => t.Paid), types.Sum(t => t.GemsPaid), types, items);
        }

        public async Task<DownloadPaperReportDto> GetPapersAsync(DownloadReportQueryDto query, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(query);
            var events = FilteredEvents(query);
            var types = await GetFileTypeTotalsAsync(events, cancellationToken);
            var papers = events.GroupBy(t => t.PaperId);
            var totalPapers = await papers.LongCountAsync(cancellationToken);
            var pageIds = await papers.Select(g => g.Key).Order()
                .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToArrayAsync(cancellationToken);
            // Fetch titles and counts only for the papers on this page.
            var pageEvents = events.Where(t => pageIds.Contains(t.PaperId));
            var titles = await pageEvents.GroupBy(t => t.PaperId)
                .Select(g => new
                {
                    PaperId = g.Key,
                    Title = g.OrderByDescending(t => t.CreationDate).ThenByDescending(t => t.Id).Select(t => t.PaperTitle).First(),
                }).ToDictionaryAsync(t => t.PaperId, t => t.Title, cancellationToken);
            var counts = await pageEvents.GroupBy(t => new { t.PaperId, t.FileType })
                .Select(g => new
                {
                    g.Key.PaperId,
                    g.Key.FileType,
                    Name = g.Max(t => t.FileTypeName)!,
                    Total = g.LongCount(),
                    GemsPaid = g.Sum(t => t.GemsPaid),
                }).ToListAsync(cancellationToken);

            var countsByPaper = counts.ToLookup(t => t.PaperId);
            List<DownloadPaperReportRowDto> rows = [.. pageIds.Select(paperId =>
            {
                var breakdown = countsByPaper[paperId];
                return new DownloadPaperReportRowDto(paperId, titles[paperId], breakdown.Sum(t => t.Total),
                    breakdown.Sum(t => t.GemsPaid), [.. breakdown.OrderBy(t => t.FileType)
                        .Select(t => new DownloadPaperFileTypeCountDto(t.FileType, t.Name, t.Total))]);
            })];

            return new(types.Sum(t => t.Total), types.Sum(t => t.Paid), types.Sum(t => t.GemsPaid), totalPapers, types, rows);
        }

        public async Task<DownloadPaperEventsDto> GetPaperEventsAsync(long paperId, DownloadReportQueryDto query, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(query);
            var events = FilteredEvents(query).Where(t => t.PaperId == paperId);
            var total = await events.LongCountAsync(cancellationToken);
            var items = await GetEventPageAsync(events, query, cancellationToken);
            return new(total, items);
        }

        private IQueryable<FileDownloadEvent> FilteredEvents(DownloadReportQueryDto query)
        {
            var uow = unitOfWorkProvider.Value.CreateUnitOfWork(trackChanges: false);
            var events = uow.GetRepository<FileDownloadEvent>()
                .GetManyQueryable(t => t.CreationDate >= query.From && t.CreationDate < query.ToExclusive);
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

            return events;
        }

        private static async Task<List<DownloadFileTypeTotalsDto>> GetFileTypeTotalsAsync(IQueryable<FileDownloadEvent> events, CancellationToken cancellationToken)
        {
            var types = await events.GroupBy(t => t.FileType)
                .Select(g => new DownloadFileTypeTotalsDto(g.Key, g.Max(t => t.FileTypeName)!,
                    g.LongCount(), g.Sum(t => t.PaymentSource == DownloadPaymentSource.Points || t.PaymentSource == DownloadPaymentSource.SubscriptionQuota ? 1L : 0L),
                    g.Sum(t => t.GemsPaid)))
                .ToListAsync(cancellationToken);

            return [.. types.OrderByDescending(t => t.Total).ThenBy(t => t.FileType)];
        }

        private static Task<List<DownloadReportRowDto>> GetEventPageAsync(IQueryable<FileDownloadEvent> events, DownloadReportQueryDto query,
            CancellationToken cancellationToken) =>
            events.OrderByDescending(t => t.CreationDate).ThenByDescending(t => t.Id)
                .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
                .Select(t => new DownloadReportRowDto(t.Id, t.PaperId, t.FileId, t.PaperTitle, t.ClassificationId,
                    t.Classification, t.FileType, t.FileTypeName, t.FileName, t.GemsPaid, t.CreationDate, t.PaymentSource))
                .ToListAsync(cancellationToken);

        private static int[] BoardIds(IEnumerable<string> keys) =>
            [.. keys.Select(key => int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : 0)
                .Where(id => id > 0).Distinct().Order()];

        private static string ExtraFileTypeKey(int id) => $"extra:{id.ToString(CultureInfo.InvariantCulture)}";

        private static string TaxonomyTitle(string? title, string fallback, int id) =>
            !string.IsNullOrWhiteSpace(title) ? title.Trim() : $"{fallback} #{id.ToString(CultureInfo.InvariantCulture)}";

        private static string Truncate(string value, int maxLength) => value.Length <= maxLength ? value : value[..maxLength];
    }
}
