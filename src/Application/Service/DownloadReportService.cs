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
        public async Task RecordAsync(PaperDownloadDetailsDto file, long gemsPaid)
        {
            ArgumentNullException.ThrowIfNull(file);

            try
            {
                var uow = unitOfWorkProvider.Value.CreateUnitOfWork();
                var classification = file.CurriculumPaperId is int paperTypeId
                    ? await uow.GetRepository<CurriculumPaper, int>().GetManyQueryable(t => t.Id == paperTypeId && t.LegacyId > 0)
                        .Select(t => new DownloadReportOptionDto<int>(t.LegacyId!.Value, t.Name ?? string.Empty)).FirstOrDefaultAsync()
                    : null;
                if (classification is null && file.CurriculumResourceTypeId is int resourceTypeId)
                {
                    classification = await uow.GetRepository<CurriculumResourceType, int>().GetManyQueryable(t => t.Id == resourceTypeId && t.LegacyId > 0)
                        .Select(t => new DownloadReportOptionDto<int>(t.LegacyId!.Value, t.Name ?? string.Empty)).FirstOrDefaultAsync();
                }

                var extraType = file.Kind == PastPaperFileKind.Extra && file.CurriculumDocumentTypeId is int documentTypeId
                    ? await uow.GetRepository<CurriculumDocumentType, int>().GetManyQueryable(t => t.Id == documentTypeId && t.LegacyId > 0)
                        .Select(t => new DownloadReportOptionDto<int>(t.LegacyId!.Value, t.Name ?? string.Empty)).FirstOrDefaultAsync()
                    : null;
                var (type, name) = file.Kind switch
                {
                    _ when file.Kind == PastPaperFileKind.Question || file.Kind == PastPaperFileKind.QuestionWord => ("question-paper", "Question Paper"),
                    _ when file.Kind == PastPaperFileKind.Answer => ("mark-scheme", "Mark Scheme"),
                    _ when extraType is not null => (ExtraFileTypeKey(extraType.Value), TaxonomyTitle(extraType.Title, "File type", extraType.Value)),
                    _ => ("other", "Other"),
                };
                var paperTitle = file.PaperTitle ?? $"Paper #{file.PaperId.ToString(CultureInfo.InvariantCulture)}";

                uow.GetRepository<FileDownloadEvent>().Add(new()
                {
                    PaperId = file.PaperId,
                    FileId = file.FileId,
                    PaperTitle = Truncate(paperTitle, 512),
                    ClassificationId = classification?.Value,
                    Classification = classification is null ? null : Truncate(TaxonomyTitle(classification.Title, "Classification", classification.Value), 200),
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
            // Use the same catalog and public ids as the paper admin. Include options with no downloads.
            var boardCatalog = await NativeTaxonomySource.RowsAsync(uow, LegacyTaxonomyKinds.Board, parentKey: null);
            var classificationCatalog = await NativeTaxonomySource.RowsAsync(uow, LegacyTaxonomyKinds.Classification, parentKey: null);
            var fileTypeCatalog = await NativeTaxonomySource.RowsAsync(uow, LegacyTaxonomyKinds.ExtraFileType, parentKey: null);

            var papers = uow.GetRepository<PastPaper>().GetManyQueryable();
            var paperPlacements = await papers.Where(t => !t.IsDeleted)
                .Select(t => new { t.CurriculumBoardId, t.CurriculumPaperId, t.CurriculumResourceTypeId })
                .Distinct().ToListAsync(cancellationToken);
            var maps = await CurriculumLegacyIds.Maps.LoadAsync(uow, paperPlacements.Select(t => t.CurriculumBoardId), [], [],
                paperPlacements.Select(t => t.CurriculumPaperId), paperPlacements.Select(t => t.CurriculumResourceTypeId), [], []);
            var paperClassifications = paperPlacements.Select(t => new
            {
                BoardId = maps.Board(t.CurriculumBoardId),
                ClassificationId = maps.Paper(t.CurriculumPaperId) ?? maps.Resource(t.CurriculumResourceTypeId) ?? 0,
            });

            // Recorded values remain filterable even if their catalog entries are missing.
            var events = uow.GetRepository<FileDownloadEvent>().GetManyQueryable();
            var recordedClassifications = await events.Where(t => t.ClassificationId > 0)
                .GroupBy(t => t.ClassificationId!.Value)
                .Select(g => new { Id = g.Key, Title = g.OrderByDescending(t => t.Id).Select(t => t.Classification).First() })
                .ToListAsync(cancellationToken);
            var boardsWithLegacyIds = uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => t.LegacyId > 0);
            var eventsWithBoard = from download in events
                                  join paper in papers on download.PaperId equals paper.Id
                                  join board in boardsWithLegacyIds on paper.CurriculumBoardId equals board.Id
                                  select new { BoardId = board.LegacyId, ClassificationId = download.ClassificationId ?? 0 };
            var recordedBoardClassifications = await eventsWithBoard.Distinct().ToListAsync(cancellationToken);
            var recordedFileTypes = await events.Where(t => t.FileType != string.Empty)
                .GroupBy(t => t.FileType)
                .Select(g => new { g.Key, Title = g.OrderByDescending(t => t.Id).Select(t => t.FileTypeName).First() })
                .ToListAsync(cancellationToken);

            var observedBoards = paperClassifications.Concat(recordedBoardClassifications)
                .Where(t => t.BoardId > 0).ToLookup(t => t.ClassificationId, t => t.BoardId!.Value);
            var catalogBoards = classificationCatalog.ToLookup(t => t.Id, t => t.Parent);
            var resourceCatalog = await uow.GetRepository<CurriculumResourceType, int>().GetManyQueryable(t => t.LegacyId > 0)
                .Select(t => new { Id = t.LegacyId!.Value, t.Name }).ToListAsync(cancellationToken);

            var classifications = classificationCatalog
                .Select(t => new DownloadReportOptionDto<int>(t.Id, TaxonomyTitle(t.Title, "Classification", t.Id)))
                .Concat(resourceCatalog.Select(t => new DownloadReportOptionDto<int>(t.Id, TaxonomyTitle(t.Name, "Classification", t.Id))))
                .Concat(recordedClassifications.Select(t => new DownloadReportOptionDto<int>(t.Id, TaxonomyTitle(t.Title, "Classification", t.Id))))
                .Concat(paperClassifications.Where(t => t.ClassificationId > 0)
                    .Select(t => new DownloadReportOptionDto<int>(t.ClassificationId, TaxonomyTitle(null, "Classification", t.ClassificationId))))
                .DistinctBy(t => t.Value).OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Value)
                .Append(new(0, "Unclassified"))
                .Select(t => new DownloadReportClassificationOptionDto(t.Value, t.Title,
                    [.. BoardIds(catalogBoards[t.Value].SelectMany(parent => parent.Split('+'))).Union(observedBoards[t.Value]).Order()]))
                .ToList();

            var boards = boardCatalog
                .Select(t => new DownloadReportOptionDto<int>(t.Id, TaxonomyTitle(t.Title, "Board", t.Id)))
                .OrderBy(t => t.Title, StringComparer.OrdinalIgnoreCase).ThenBy(t => t.Value);

            var extraFileTypes = fileTypeCatalog
                .Select(t => new DownloadReportOptionDto<string>(ExtraFileTypeKey(t.Id), TaxonomyTitle(t.Title, "File type", t.Id)))
                .Concat(recordedFileTypes.Select(t => new DownloadReportOptionDto<string>(t.Key, string.IsNullOrWhiteSpace(t.Title) ? t.Key : t.Title.Trim())))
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
                var boards = uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => t.LegacyId == boardId);
                var boardPaperIds = from paper in uow.GetRepository<PastPaper>().GetManyQueryable()
                                    join board in boards on paper.CurriculumBoardId equals board.Id
                                    select paper.Id;
                events = events.Where(t => boardPaperIds.Contains(t.PaperId));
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
