namespace GamaEdtech.Application.Service
{
    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Data.Dto.PastPaper;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Logging;

    using static DownloadReportTaxonomy;

    public sealed class DownloadEventRecorder(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor,
        Lazy<ILogger<DownloadEventRecorder>> logger)
        : ServiceBase<DownloadEventRecorder>(unitOfWorkProvider, httpContextAccessor, logger), IDownloadEventRecorder
    {
        public async Task<PaperDownloadLabelsDto> GetPaperLabelsAsync(PastPaperDownloadDto file)
        {
            ArgumentNullException.ThrowIfNull(file);
            var (type, name) = file.Kind switch
            {
                _ when file.Kind == PastPaperFileKind.Question || file.Kind == PastPaperFileKind.QuestionWord => ("question-paper", "Question Paper"),
                _ when file.Kind == PastPaperFileKind.Answer => ("mark-scheme", "Mark Scheme"),
                _ => ("other", "Other"),
            };
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork(trackChanges: false);
                var board = uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => t.Id == file.CurriculumBoardId && t.LegacyId > 0)
                    .Select(t => new { Kind = nameof(CurriculumBoard), Id = t.LegacyId!.Value, Name = (string?)null });
                var paper = uow.GetRepository<CurriculumPaper, int>().GetManyQueryable(t => t.Id == file.CurriculumPaperId && t.LegacyId > 0)
                    .Select(t => new { Kind = nameof(CurriculumPaper), Id = t.LegacyId!.Value, t.Name });
                var resource = uow.GetRepository<CurriculumResourceType, int>().GetManyQueryable(t => t.Id == file.CurriculumResourceTypeId && t.LegacyId > 0)
                    .Select(t => new { Kind = nameof(CurriculumResourceType), Id = t.LegacyId!.Value, t.Name });
                var documentId = file.Kind == PastPaperFileKind.Extra ? file.CurriculumDocumentTypeId : null;
                var document = uow.GetRepository<CurriculumDocumentType, int>().GetManyQueryable(t => t.Id == documentId && t.LegacyId > 0)
                    .Select(t => new { Kind = nameof(CurriculumDocumentType), Id = t.LegacyId!.Value, t.Name });
                var catalog = await board.Concat(paper).Concat(resource).Concat(document).ToDictionaryAsync(t => t.Kind);
                var classification = catalog.GetValueOrDefault(nameof(CurriculumPaper)) ?? catalog.GetValueOrDefault(nameof(CurriculumResourceType));
                if (catalog.GetValueOrDefault(nameof(CurriculumDocumentType)) is { } extra)
                {
                    (type, name) = (ExtraFileTypeKey(extra.Id), TaxonomyTitle(extra.Name, "File type", extra.Id));
                }

                return new(catalog.GetValueOrDefault(nameof(CurriculumBoard))?.Id, classification?.Id,
                    classification is null ? null : Truncate(TaxonomyTitle(classification.Name, "Classification", classification.Id), 200),
                    type, Truncate(name, 200));
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(null, null, null, type, name);
            }
        }

        public async Task RecordAsync(FileDownloadEvent download)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                uow.GetRepository<FileDownloadEvent>().Add(download);
                _ = await uow.SaveChangesAsync();
            }
            catch (Exception exc)
            {
                // A reporting failure must not withhold the file or undo a recorded purchase.
                Logger.Value.LogException(exc);
            }
        }
    }
}
