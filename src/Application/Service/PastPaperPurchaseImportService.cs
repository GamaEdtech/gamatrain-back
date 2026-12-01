namespace GamaEdtech.Application.Service
{
    using System.Globalization;
    using System.Linq;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Data.Dto.PastPaper;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Identity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    /// <summary>
    /// gama-api's payments are read in id order, a batch at a time, through a column list (card numbers, IPs and bank
    /// fields never leave gama-api). Each batch is saved in its own unit of work; a rerun updates by payment id.
    /// </summary>
    public sealed class PastPaperPurchaseImportService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor,
        Lazy<ILogger<PastPaperPurchaseImportService>> logger)
        : ServiceBase<PastPaperPurchaseImportService>(unitOfWorkProvider, httpContextAccessor, logger), IPastPaperPurchaseImportService
    {
        private const int BatchSize = 2000;

        // gama-api's payment types for a past paper file.
        private const byte QuestionType = 1;
        private const byte AnswerType = 2;
        private const byte WordType = 8;
        private const byte ExtraType = 12;

        public async Task<ResultData<PastPaperPurchaseImportResultDto>> LinkAsync()
        {
            try
            {
                PastPaperPurchaseImportResultDto result = new();
                var users = await CoreUserMapAsync();
                long afterId = 0;
                while (true)
                {
                    var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                    var batch = await uow.GetRepository<LegacyPastPaperPurchase>()
                        .GetManyQueryable(t => t.ContentPurchaseId == null && t.Id > afterId, tracking: true)
                        .OrderBy(t => t.Id).Take(BatchSize).ToListAsync();
                    if (batch.Count == 0)
                    {
                        break;
                    }

                    afterId = batch[^1].Id;
                    await ResolvePapersAsync(uow, batch);

                    // The ownership rows these purchases map to, already there or made in this batch, by (user, paper, variant).
                    var keys = batch.Where(t => t.PastPaperId is not null && users.ContainsKey(t.CoreUserId))
                        .Select(t => (UserId: users[t.CoreUserId], PaperId: t.PastPaperId!.Value, Variant: t.Variant!)).Distinct().ToList();
                    var userIds = keys.Select(t => t.UserId).Distinct().ToList();
                    var paperIds = keys.Select(t => t.PaperId).Distinct().ToList();
                    var owned = (await uow.GetRepository<ContentPurchase>()
                        .GetManyQueryable(t => t.ContentType == PurchasableContentType.PastPaper && userIds.Contains(t.UserId) && paperIds.Contains(t.ContentId), tracking: true)
                        .ToListAsync())
                        .ToDictionary(t => (t.UserId, PaperId: t.ContentId, t.Variant));

                    foreach (var purchase in batch)
                    {
                        if (purchase.PastPaperId is null)
                        {
                            result.WithoutPaper++;
                            continue;
                        }

                        if (!users.TryGetValue(purchase.CoreUserId, out var userId))
                        {
                            result.WithoutUser++;
                            continue;
                        }

                        var key = (userId, purchase.PastPaperId.Value, purchase.Variant!);
                        if (owned.TryGetValue(key, out var ownership))
                        {
                            result.AlreadyOwned++;
                        }
                        else
                        {
                            ownership = new()
                            {
                                UserId = userId,
                                ContentType = PurchasableContentType.PastPaper,
                                ContentId = purchase.PastPaperId.Value,
                                Variant = purchase.Variant!,
                                Points = 0,
                                PaidBy = SpendSource.GamaApi,
                                CreationDate = purchase.PurchaseDate,
                            };
                            uow.GetRepository<ContentPurchase>().Add(ownership);
                            owned[key] = ownership;
                            result.Owned++;
                        }

                        purchase.ContentPurchase = ownership;
                    }

                    _ = await uow.SaveChangesAsync();
                }

                return new(OperationResult.Succeeded) { Data = result };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        /// <summary>The <c>ContentPurchases</c> variant of a gama-api payment type. Internal for the tests.</summary>
        internal static string? Variant(byte coreType, long usageId) => coreType switch
        {
            QuestionType => PastPaperFileKind.Question.Name,
            AnswerType => PastPaperFileKind.Answer.Name,
            WordType => PastPaperFileKind.QuestionWord.Name,
            ExtraType => $"{PastPaperFileKind.Extra.Name}:{usageId.ToString(CultureInfo.InvariantCulture)}",
            _ => null,
        };

        // A paper file's purchase names the paper; an extra file's names the file, whose paper comes from PastPaperFiles.
        private static async Task ResolvePapersAsync(IUnitOfWork uow, List<LegacyPastPaperPurchase> batch)
        {
            var open = batch.Where(t => t.PastPaperId is null).ToList();
            if (open.Count == 0)
            {
                return;
            }

            var paperIds = open.Where(t => t.CoreType != ExtraType).Select(t => t.CoreUsageId).Distinct().ToList();
            var papers = (await uow.GetRepository<PastPaper>().GetManyQueryable(t => paperIds.Contains(t.Id)).Select(t => t.Id).ToListAsync()).ToHashSet();
            List<long?> extraIds = [.. open.Where(t => t.CoreType == ExtraType).Select(t => (long?)t.CoreUsageId).Distinct()];
            var extras = await uow.GetRepository<PastPaperFile>().GetManyQueryable(t => extraIds.Contains(t.CoreExtraFileId))
                .ToDictionaryAsync(t => t.CoreExtraFileId!.Value, t => t.PastPaperId);

            foreach (var purchase in open)
            {
                long? paperId = null;
                if (purchase.CoreType == ExtraType && extras.TryGetValue(purchase.CoreUsageId, out var extraPaper))
                {
                    paperId = extraPaper;
                }
                else if (purchase.CoreType != ExtraType && papers.Contains(purchase.CoreUsageId))
                {
                    paperId = purchase.CoreUsageId;
                }

                if (paperId is not null)
                {
                    purchase.PastPaperId = paperId;
                    purchase.Variant = Variant(purchase.CoreType, purchase.CoreUsageId);
                }
            }
        }

        /// <summary>gama-api user id → this backend's user id, for every user linked by <c>CoreId</c>.</summary>
        private async Task<Dictionary<long, long>> CoreUserMapAsync()
        {
            var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
            var pairs = await uow.GetRepository<ApplicationUser>().GetManyQueryable(t => t.CoreId != null)
                .Select(t => new { CoreId = t.CoreId!.Value, t.Id }).ToListAsync();

            // CoreId is not unique in the schema; if two users ever share one, the first account owns the purchases.
            return pairs.GroupBy(t => t.CoreId).ToDictionary(t => t.Key, t => t.Min(u => u.Id));
        }
    }
}
