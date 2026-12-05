namespace GamaEdtech.Application.Service
{
    using System.Globalization;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.DownloadReport;
    using GamaEdtech.Data.Dto.Taxonomy;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Logging;

    public sealed class DownloadReportService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<ILogger<DownloadReportService>> logger)
        : IDownloadReportService
    {
        public async Task RecordAsync(PaperDownloadDetailsDto file, long gemsPaid)
        {
            ArgumentNullException.ThrowIfNull(file);

            try
            {
                var uow = unitOfWorkProvider.Value.CreateUnitOfWork();
                var labels = await uow.GetRepository<LegacyTaxonomyItem, int>()
                    .GetManyQueryable(t => t.Id == file.ClassificationId || t.Id == file.ExtraFileTypeId)
                    .ToDictionaryAsync(t => t.Id, t => t.Title);
                var (type, name) = file.Kind switch
                {
                    _ when file.Kind == PastPaperFileKind.Question || file.Kind == PastPaperFileKind.QuestionWord => ("question-paper", "Question Paper"),
                    _ when file.Kind == PastPaperFileKind.Answer => ("mark-scheme", "Mark Scheme"),
                    _ when file.Kind == PastPaperFileKind.Extra && file.ExtraFileTypeId is > 0 and int extraId =>
                        (ExtraFileTypeKey(extraId), TaxonomyTitle(labels.GetValueOrDefault(extraId), "File type", extraId)),
                    _ => ("other", "Other"),
                };
                var paperTitle = file.PaperTitle ?? $"Paper #{file.PaperId.ToString(CultureInfo.InvariantCulture)}";
                var classification = file.ClassificationId is > 0 and int id ? TaxonomyTitle(labels.GetValueOrDefault(id), "Classification", id) : null;

                uow.GetRepository<FileDownloadEvent>().Add(new()
                {
                    PaperId = file.PaperId,
                    FileId = file.FileId,
                    PaperTitle = Truncate(paperTitle, 512),
                    ClassificationId = file.ClassificationId is > 0 ? file.ClassificationId : null,
                    Classification = classification is null ? null : Truncate(classification, 200),
                    FileType = type,
                    FileTypeName = Truncate(name, 200),
                    FileName = Truncate(file.FileName, 512),
                    GemsPaid = gemsPaid,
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
            // Keep the entire catalog, including retired values and values with no downloads.
            var taxonomy = await uow.GetRepository<LegacyTaxonomyItem, int>()
                .GetManyQueryable(t => t.Id > 0 && (t.Kind == LegacyTaxonomyKinds.Board || t.Kind == LegacyTaxonomyKinds.Classification ||
                    t.Kind == LegacyTaxonomyKinds.ExtraFileType))
                .Select(t => new { t.Id, t.Kind, t.Title, t.Parent }).ToListAsync(cancellationToken);

            var catalogParents = await uow.GetRepository<LegacyTaxonomyItemParent>()
                .GetManyQueryable(t => t.Item!.Kind == LegacyTaxonomyKinds.Classification)
                .Select(t => new { t.ItemId, t.ParentKey }).ToListAsync(cancellationToken);
            var parentKeys = catalogParents.ToLookup(t => t.ItemId, t => t.ParentKey);

            var papers = uow.GetRepository<PastPaper>().GetManyQueryable();
            var paperClassifications = await papers.Where(t => !t.IsDeleted)
                .Select(t => new { BoardId = t.CoreBoardId, ClassificationId = t.CorePaperTypeId ?? 0 })
                .Distinct().ToListAsync(cancellationToken);
            var paperExtraTypeIds = await uow.GetRepository<PastPaperFile>()
                .GetManyQueryable(t => t.Kind == PastPaperFileKind.Extra && t.CoreTypeId > 0)
                .Select(t => t.CoreTypeId!.Value).Distinct().ToListAsync(cancellationToken);

            // Recorded values remain filterable even if their catalog entries are missing.
            var events = uow.GetRepository<FileDownloadEvent>().GetManyQueryable();
            var recordedClassifications = await events.Where(t => t.ClassificationId > 0)
                .GroupBy(t => t.ClassificationId!.Value)
                .Select(g => new { Id = g.Key, Title = g.OrderByDescending(t => t.Id).Select(t => t.Classification).First() })
                .ToListAsync(cancellationToken);
            var recordedBoardClassifications = await events.Join(papers, download => download.PaperId, paper => paper.Id,
                    (download, paper) => new { BoardId = paper.CoreBoardId, ClassificationId = download.ClassificationId ?? 0 })
                .Distinct().ToListAsync(cancellationToken);
            var recordedFileTypes = await events.Where(t => t.FileType != string.Empty)
                .GroupBy(t => t.FileType)
                .Select(g => new { g.Key, Title = g.OrderByDescending(t => t.Id).Select(t => t.FileTypeName).First() })
                .ToListAsync(cancellationToken);

            var observedBoards = paperClassifications.Concat(recordedBoardClassifications)
                .Where(t => t.BoardId > 0).ToLookup(t => t.ClassificationId, t => t.BoardId);
            var classificationCatalog = taxonomy.Where(t => t.Kind == LegacyTaxonomyKinds.Classification).ToList();
            var catalogBoards = classificationCatalog.ToDictionary(t => t.Id, t =>
                BoardIds(parentKeys[t.Id].DefaultIfEmpty(t.Parent).SelectMany(key => key?.Split('+') ?? [])));

            var classifications = classificationCatalog
                .Select(t => new DownloadReportOptionDto<int>(t.Id, TaxonomyTitle(t.Title, "Classification", t.Id)))
                .Concat(recordedClassifications.Select(t => new DownloadReportOptionDto<int>(t.Id, TaxonomyTitle(t.Title, "Classification", t.Id))))
                .Concat(paperClassifications.Where(t => t.ClassificationId > 0)
                    .Select(t => new DownloadReportOptionDto<int>(t.ClassificationId, TaxonomyTitle(null, "Classification", t.ClassificationId))))
                .DistinctBy(t => t.Value).OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Value)
                .Append(new(0, "Unclassified"))
                .Select(t => new DownloadReportClassificationOptionDto(t.Value, t.Title,
                    catalogBoards.GetValueOrDefault(t.Value) is { Length: > 0 } boardIds ? boardIds : [.. observedBoards[t.Value].Distinct().Order()]))
                .ToList();

            var boards = taxonomy.Where(t => t.Kind == LegacyTaxonomyKinds.Board)
                .Select(t => new DownloadReportOptionDto<int>(t.Id, TaxonomyTitle(t.Title, "Board", t.Id)))
                .Concat(observedBoards.SelectMany(t => t).Concat(catalogBoards.Values.SelectMany(t => t)).Distinct()
                    .Select(id => new DownloadReportOptionDto<int>(id, TaxonomyTitle(null, "Board", id))))
                .DistinctBy(t => t.Value).OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Value);

            var extraFileTypes = taxonomy.Where(t => t.Kind == LegacyTaxonomyKinds.ExtraFileType)
                .Select(t => new DownloadReportOptionDto<string>(ExtraFileTypeKey(t.Id), TaxonomyTitle(t.Title, "File type", t.Id)))
                .Concat(recordedFileTypes.Select(t => new DownloadReportOptionDto<string>(t.Key, string.IsNullOrWhiteSpace(t.Title) ? t.Key : t.Title.Trim())))
                .Concat(paperExtraTypeIds.Select(id => new DownloadReportOptionDto<string>(ExtraFileTypeKey(id), TaxonomyTitle(null, "File type", id))))
                .Where(t => t.Value is not ("question-paper" or "mark-scheme" or "other"))
                .DistinctBy(t => t.Value).OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Value, StringComparer.Ordinal);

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
            var page = await papers.Select(g => new
            {
                PaperId = g.Key,
                PaperTitle = g.OrderByDescending(t => t.CreationDate).ThenByDescending(t => t.Id).Select(t => t.PaperTitle).First(),
            }).OrderBy(t => t.PaperId).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToListAsync(cancellationToken);

            var pageIds = page.Select(t => t.PaperId).ToArray();
            // The breakdown only needs the papers on this page, but keeps every matching event for those papers.
            var counts = await events.Where(t => pageIds.Contains(t.PaperId))
                .GroupBy(t => new { t.PaperId, t.FileType })
                .Select(g => new
                {
                    g.Key.PaperId,
                    g.Key.FileType,
                    Name = g.OrderByDescending(t => t.Id).Select(t => t.FileTypeName).First(),
                    Total = g.LongCount(),
                    GemsPaid = g.Sum(t => t.GemsPaid),
                }).ToListAsync(cancellationToken);

            var countsByPaper = counts.ToLookup(t => t.PaperId);
            List<DownloadPaperReportRowDto> rows = [.. page.Select(paper =>
            {
                var breakdown = countsByPaper[paper.PaperId];
                return new DownloadPaperReportRowDto(paper.PaperId, paper.PaperTitle, breakdown.Sum(t => t.Total),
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
                var boardPapers = uow.GetRepository<PastPaper>().GetManyQueryable(t => t.CoreBoardId == boardId);
                events = events.Where(t => boardPapers.Any(paper => paper.Id == t.PaperId));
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
                events = events.Where(t => (t.GemsPaid > 0) == paid);
            }

            return events;
        }

        private static async Task<List<DownloadFileTypeTotalsDto>> GetFileTypeTotalsAsync(IQueryable<FileDownloadEvent> events, CancellationToken cancellationToken)
        {
            var types = await events.GroupBy(t => t.FileType)
                .Select(g => new DownloadFileTypeTotalsDto(g.Key, g.OrderByDescending(t => t.Id).Select(t => t.FileTypeName).First(),
                    g.LongCount(), g.Sum(t => t.GemsPaid > 0 ? 1L : 0L), g.Sum(t => t.GemsPaid)))
                .ToListAsync(cancellationToken);

            return [.. types.OrderByDescending(t => t.Total).ThenBy(t => t.FileType)];
        }

        private static Task<List<DownloadReportRowDto>> GetEventPageAsync(IQueryable<FileDownloadEvent> events, DownloadReportQueryDto query,
            CancellationToken cancellationToken) =>
            events.OrderByDescending(t => t.CreationDate).ThenByDescending(t => t.Id)
                .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
                .Select(t => new DownloadReportRowDto(t.Id, t.PaperId, t.FileId, t.PaperTitle, t.ClassificationId,
                    t.Classification, t.FileType, t.FileTypeName, t.FileName, t.GemsPaid, t.CreationDate))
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
