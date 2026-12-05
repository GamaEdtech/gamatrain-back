namespace GamaEdtech.Application.Service
{
    using System.Globalization;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Data.Dto.PastPaper;
    using GamaEdtech.Data.Dto.Provider.ContentDelivery;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    /// <inheritdoc cref="IPastPaperDownloadService"/>
    public sealed class PastPaperDownloadService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor,
        Lazy<ILogger<PastPaperDownloadService>> logger, Lazy<IFileService> fileService, Lazy<IDownloadReportService> downloadReports)
        : ServiceBase<PastPaperDownloadService>(unitOfWorkProvider, httpContextAccessor, logger), IPastPaperDownloadService
    {
        public async Task<ResultData<PastPaperDownloadDto>> GetFileAsync(long userId, long paperId, long fileId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var paper = await uow.GetRepository<PastPaper>()
                    .GetManyQueryable(t => t.Id == paperId && !t.IsDeleted, includes: t => t.Include(p => p.Files))
                    .FirstOrDefaultAsync();
                if (paper is null)
                {
                    return Refused("noResult");
                }

                // gama-api: the owner and managers download free; anyone else only a published paper.
                var privileged = (paper.OwnerUserId is long owner && owner == userId) || await IsAdminAsync(uow, userId);
                if (!privileged && paper.Status != PastPaperStatus.Confirmed)
                {
                    return Refused("accessDenied");
                }

                // A file counts only when it is stored (its checked size), as gama-api's is_file.
                var file = paper.Files?.FirstOrDefault(t => t.Id == fileId && t.Size > 0);
                if (file?.Path is null)
                {
                    return Refused("fileNotExist");
                }

                var kind = file.Kind;
                var variant = Variant(file);
                var downloadName = DownloadName(paper.Id, kind, file.Path);
                var extraFileTypeId = kind == PastPaperFileKind.Extra ? file.CoreTypeId : null;
                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        PaperId = paper.Id,
                        Variant = variant,
                        Points = await PriceAsync(uow, paper, file),
                        Privileged = privileged,
                        Path = file.Path,
                        DownloadName = downloadName,
                        ReportDetails = privileged ? null : new(paper.Id, file.Id, paper.Title, paper.CorePaperTypeId,
                            kind, extraFileTypeId, downloadName),
                        OwnerUserId = paper.OwnerUserId,
                    },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<Uri>> GetLinkAsync(PastPaperDownloadDto file, bool recordAsFree = false)
        {
            ArgumentNullException.ThrowIfNull(file);
            try
            {
                var url = await fileService.Value.GetFileUrlAsync(new() { FileId = file.Path, ContainerType = ContainerType.PastPaper, DownloadName = file.DownloadName });
                if (url is null)
                {
                    return new(OperationResult.Failed) { Errors = [new() { Message = "fileNotExist" }] };
                }

                if (!file.Privileged)
                {
                    await CountDownloadAsync(file.PaperId);
                    if (recordAsFree && file.ReportDetails is { } reportDetails)
                    {
                        await downloadReports.Value.RecordAsync(reportDetails, gemsPaid: 0);
                    }
                }

                return new(OperationResult.Succeeded) { Data = url };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<GetPaperOwnershipResponseDto>> GetOwnershipAsync(long userId, long paperId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var owner = await uow.GetRepository<PastPaper>().GetManyQueryable(t => t.Id == paperId).Select(t => t.OwnerUserId).FirstOrDefaultAsync();
                var files = await uow.GetRepository<PastPaperFile>().GetManyQueryable(t => t.PastPaperId == paperId && t.Size > 0).ToListAsync();
                if (owner == userId || await IsAdminAsync(uow, userId))
                {
                    return new(OperationResult.Succeeded) { Data = new() { FileIds = [.. files.Select(t => t.Id)] } };
                }

                // Ownership is kept per file role (the purchase's variant), so it survives a file being replaced.
                var owned = await uow.GetRepository<ContentPurchase>()
                    .GetManyQueryable(t => t.UserId == userId && t.ContentType == PurchasableContentType.PastPaper && t.ContentId == paperId)
                    .Select(t => t.Variant)
                    .ToListAsync();
                return new(OperationResult.Succeeded) { Data = new() { FileIds = [.. files.Where(t => owned.Contains(Variant(t))).Select(t => t.Id)] } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        /// <summary>gama-api's download name: <c>{id}_{qp|qm|ms|attached}_Gamatrain.com.{ext}</c> (it also adds a random
        /// part, which only kept its own temporary links apart). Internal for the tests.</summary>
        internal static string DownloadName(long paperId, PastPaperFileKind kind, string path)
        {
            var label = kind switch
            {
                _ when kind == PastPaperFileKind.QuestionWord => "qm",
                _ when kind == PastPaperFileKind.Answer => "ms",
                _ when kind == PastPaperFileKind.Extra => "attached",
                _ => "qp",
            };
            var extension = System.IO.Path.GetExtension(path);
            return string.Create(CultureInfo.InvariantCulture, $"{paperId}_{label}_Gamatrain.com{extension}");
        }

        /// <summary>The file's <c>ContentPurchases</c> variant: its kind (<c>Question</c>, <c>QuestionWord</c>, <c>Answer</c>), or
        /// <c>Extra:{CoreExtraFileId}</c>. Ownership is per variant, not per stored file, so a replaced file stays owned.</summary>
        internal static string Variant(PastPaperFile file) => file.Kind == PastPaperFileKind.Extra
            ? $"{PastPaperFileKind.Extra.Name}:{Invariant(file.CoreExtraFileId)}"
            : file.Kind.Name;

        /// <summary>gama-api's name for a file (<c>pdf</c>, <c>word</c>, <c>answer</c>, or <c>extra</c> with its extra id), for
        /// the legacy download and MCP routes that still ask gama-api.</summary>
        internal static (string Type, long? ExtraId) LegacyName(PastPaperFile file) => file.Kind.Value switch
        {
            1 => ("pdf", null),
            2 => ("answer", null),
            3 => ("word", null),
            _ => ("extra", file.CoreExtraFileId),
        };

        public async Task<(string Type, long? ExtraId)?> GetLegacyNameAsync(long paperId, long fileId)
        {
            var file = await UnitOfWorkProvider.Value.CreateUnitOfWork().GetRepository<PastPaperFile>()
                .GetManyQueryable(t => t.Id == fileId && t.PastPaperId == paperId).FirstOrDefaultAsync();
            return file is null ? null : LegacyName(file);
        }

        /// <summary>The price the paper page shows for this file (<c>PastPaperTypePrices</c>): by its document type, its pages
        /// (<see cref="PastPaperTypePrices.Pages"/>) and the multipliers.</summary>
        private static async Task<int> PriceAsync(IUnitOfWork uow, PastPaper paper, PastPaperFile file)
        {
            var rows = await uow.GetRepository<PastPaperFilePrice>().GetManyQueryable(t => t.CoreType == 1).OrderBy(t => t.Id)
                .Select(t => new { t.Extensions, t.BasePrice }).ToListAsync();
            var basePrices = PastPaperPricing.BasePrices(rows.Select(t => (t.Extensions, t.BasePrice)));
            var extension = System.IO.Path.GetExtension(file.Path)?.TrimStart('.');
            var typePrices = await PastPaperTypePrices.LoadAsync(uow);

            string? metadata = null;
            if (file.Kind == PastPaperFileKind.Extra)
            {
                var typeId = file.CoreTypeId ?? 0;
                metadata = await uow.GetRepository<LegacyTaxonomyItem, int>().GetManyQueryable(t => t.Id == typeId).Select(t => t.Metadata).FirstOrDefaultAsync();
            }

            var questionPages = paper.Files?.FirstOrDefault(t => t.Kind == PastPaperFileKind.Question && t.Size > 0)?.PageCount;
            var pages = PastPaperTypePrices.Pages(file.Kind, file.PageCount, file.Length, questionPages);
            return typePrices.Price(basePrices, file.Kind, file.CoreTypeId, extension, pages, paper.RefereeScore, paper.PriceMultiplier, metadata);
        }

        private static Task<bool> IsAdminAsync(IUnitOfWork uow, long userId) =>
            uow.GetRepository<ApplicationUser>().GetManyQueryable(t => t.Id == userId && t.UserRoles!.Any(r => r.Role!.Name == nameof(Role.Admin))).AnyAsync();

        /// <summary>One more download, in one statement. Best effort: a failed count never fails the download.</summary>
        private async Task CountDownloadAsync(long paperId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                _ = await uow.GetRepository<PastPaper>().GetManyQueryable(t => t.Id == paperId)
                    .ExecuteUpdateAsync(t => t.SetProperty(p => p.DownloadCount, p => p.DownloadCount + 1));
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
            }
        }

        private static ResultData<PastPaperDownloadDto> Refused(string reason) => new(OperationResult.Failed) { Errors = [new() { Message = reason }] };

        private static string Invariant(long? value) => value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
    }
}
