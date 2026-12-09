namespace GamaEdtech.Application.Service
{
    using System.Diagnostics.CodeAnalysis;
    using System.Globalization;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Core.Extensions.Linq;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Data.Dto.Content;
    using GamaEdtech.Data.Dto.ContentPurchase;
    using GamaEdtech.Data.Dto.PastPaper;
    using GamaEdtech.Data.Dto.Provider.ContentDelivery;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Localization;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    public class ContentDeliveryService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor
        , Lazy<IStringLocalizer<ContentDeliveryService>> localizer, Lazy<ILogger<ContentDeliveryService>> logger
        , Lazy<IApplicationSettingsService> applicationSettingsService
        , Lazy<IPastPaperDownloadService> pastPaperDownloadService, Lazy<IContentPurchaseService> contentPurchaseService
        , Lazy<IDownloadEventRecorder> downloadEvents)
        : LocalizableServiceBase<ContentDeliveryService>(unitOfWorkProvider, httpContextAccessor, localizer, logger), IContentDeliveryService
    {
        /// <summary>Fixed points-to-USD rate for commission accounting, first phase - not admin-configurable yet, unlike the percent/threshold settings below.</summary>
        private const decimal PointsPerUsd = 100m;

        public async Task<ResultData<ListDataSource<ContentOwnerCommissionDto>>> GetContentOwnerCommissionsAsync(ListRequestDto<ContentOwnerCommission>? requestDto = null)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var result = await uow.GetRepository<ContentOwnerCommission>().GetManyQueryable(requestDto?.Specification).FilterListAsync(requestDto?.PagingDto);
                var commissions = await result.List.Select(t => new ContentOwnerCommissionDto
                {
                    Id = t.Id,
                    OwnerUserId = t.OwnerUserId,
                    OwnerFirstName = t.Owner!.FirstName,
                    OwnerLastName = t.Owner.LastName,
                    DownloaderUserId = t.DownloaderUserId,
                    Reason = t.Reason,
                    Source = t.Source,
                    ContentType = t.ContentType,
                    ExternalContentId = t.ExternalContentId,
                    ExternalFileType = t.ExternalFileType,
                    ExternalExtraId = t.ExternalExtraId,
                    Points = t.Points,
                    CommissionPercent = t.CommissionPercent,
                    AmountUsd = t.AmountUsd,
                    CreationDate = t.CreationDate,
                }).ToListAsync();
                return new(OperationResult.Succeeded) { Data = new() { List = commissions, TotalRecordsCount = result.TotalRecordsCount } };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message, }] };
            }
        }

        // Same range-vs-Period validation as TransactionService.GetStatisticsAsync - bounds how many
        // buckets a single request can ask for (7 days / 12 months), so a caller can't force an
        // unbounded loop below or an unreasonably wide range scan.
        public async Task<ResultData<GetCommissionStatisticsResponseDto>> GetCommissionStatisticsAsync([NotNull] GetCommissionStatisticsRequestDto requestDto)
        {
            try
            {
                if (requestDto.Period == Period.DayOfWeek && requestDto.StartDate.AddDays(7) <= requestDto.EndDate)
                {
                    return new(OperationResult.Failed) { Errors = [new() { Message = "distance of StartDate and EndDate must be smaller than 7 days" }] };
                }

                if (requestDto.Period == Period.MonthOfYear && requestDto.StartDate.AddYears(1) <= requestDto.EndDate)
                {
                    return new(OperationResult.Failed) { Errors = [new() { Message = "distance of StartDate and EndDate must be smaller than 12 months" }] };
                }

                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var startDate = new DateTimeOffset(requestDto.StartDate, TimeOnly.MinValue, TimeSpan.Zero);
                var endDate = new DateTimeOffset(requestDto.EndDate, TimeOnly.MaxValue, TimeSpan.Zero);

                // One indexed range scan (OwnerUserId, CreationDate - see ContentOwnerCommission.Configure)
                // computes every bucket's AmountUsd/Points sums via a single GroupBy query, pushed down to
                // the database as one GROUP BY/SUM(2) - no per-bucket round trip.
                var query = uow.GetRepository<ContentOwnerCommission>()
                    .GetManyQueryable(t => t.OwnerUserId == requestDto.UserId && t.CreationDate >= startDate && t.CreationDate <= endDate);

                List<CommissionStatisticsBucketDto> statistics = [];
                if (requestDto.Period == Period.DayOfWeek)
                {
                    // Confirmed live: EF Core's SQL Server provider cannot translate a server-side
                    // GroupBy(t => t.CreationDate.DayOfWeek) - DayOfWeek has no SQL equivalent independent
                    // of the server's DATEFIRST setting, so this throws "could not be translated" if
                    // attempted as-is (unlike .Month below, which does translate). The 7-day cap above keeps
                    // this bounded to one owner's commissions over at most a week, so materializing just the
                    // three columns needed and grouping client-side is both correct and still cheap - no raw
                    // SQL, no DATEFIRST correction, unlike TransactionService's equivalent branch.
                    var rows = await query.Select(t => new { t.CreationDate, t.AmountUsd, t.Points }).ToListAsync();
                    var sums = rows.GroupBy(t => t.CreationDate.DayOfWeek)
                        .ToDictionary(g => g.Key, g => (AmountUsd: g.Sum(t => t.AmountUsd), Points: g.Sum(t => t.Points)));

                    var current = requestDto.StartDate;
                    while (current <= requestDto.EndDate)
                    {
                        var dayOfWeek = current.DayOfWeek;
                        var (amountUsd, points) = sums.GetValueOrDefault(dayOfWeek);
                        statistics.Add(new() { Name = dayOfWeek.ToString(), AmountUsd = amountUsd, Points = points });
                        current = current.AddDays(1);
                    }
                }
                else
                {
                    var sums = await query.GroupBy(t => t.CreationDate.Month)
                        .Select(t => new { t.Key, AmountUsd = t.Sum(s => s.AmountUsd), Points = t.Sum(s => s.Points) })
                        .ToListAsync();

                    var current = requestDto.StartDate;
                    while (current <= requestDto.EndDate)
                    {
                        var sum = sums.Find(t => t.Key == current.Month);
                        statistics.Add(new() { Name = current.ToString("MMM"), AmountUsd = sum?.AmountUsd ?? 0m, Points = sum?.Points ?? 0 });
                        current = current.AddMonths(1);
                    }
                }

                // TotalAmountUsd/TotalPoints are the owner's lifetime balance, deliberately NOT scoped by
                // StartDate/EndDate/Period like Statistics above - one targeted query (indexed on
                // OwnerUserId, the composite index's leading column, so this is an index seek + aggregate,
                // not a table/date-range scan) computing both sums together via GroupBy(_ => 1), run after
                // the bucketed query above, not in parallel with it: IUnitOfWorkProvider.CreateUnitOfWork()
                // calls in this request share one DbContext, and EF Core does not support concurrent
                // operations against the same context. FirstOrDefaultAsync returns null when the owner has
                // no rows at all (GroupBy produces no groups over an empty source), handled via the
                // null-coalescing defaults below rather than a second round trip to check existence first.
                var lifetimeTotals = await uow.GetRepository<ContentOwnerCommission>()
                    .GetManyQueryable(t => t.OwnerUserId == requestDto.UserId)
                    .GroupBy(t => 1)
                    .Select(g => new { AmountUsd = g.Sum(t => t.AmountUsd), Points = g.Sum(t => t.Points) })
                    .FirstOrDefaultAsync();

                return new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        Statistics = statistics,
                        TotalAmountUsd = lifetimeTotals?.AmountUsd ?? 0m,
                        TotalPoints = lifetimeTotals?.Points ?? 0,
                    },
                };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message, }] };
            }
        }

        public async Task<ResultData<DownloadContentResponseDto>> DownloadContentAsync([NotNull] DownloadContentRequestDto requestDto)
        {
            try
            {
                if (requestDto.ContentType == DownloadContentType.PastPaper)
                {
                    if (requestDto.FileId is not long fileId)
                    {
                        return new(OperationResult.NotValid) { Errors = [new() { Message = "fileId is required." }] };
                    }

                    // The file's old name (its type, an extra file's id): what a commission records (ExternalFileType/ExternalExtraId).
                    if (await pastPaperDownloadService.Value.GetLegacyNameAsync(requestDto.Id, fileId) is not { } legacy)
                    {
                        return new(OperationResult.Failed) { Errors = [new() { Message = "fileNotExist" }] };
                    }

                    (requestDto.FileType, requestDto.ExtraId) = legacy;
                    return await DownloadOwnPaperAsync(requestDto, fileId);
                }

                // Exam files were served by gama-api, which is gone; only past paper files are delivered here.
                return new(OperationResult.NotValid) { Errors = [new() { Message = "This content can't be downloaded." }] };
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message, }] };
            }
        }

        public async Task<ResultData<Uri>> GetAvailablePaperLinkAsync(long userId, long paperId, long fileId, DownloadChannel channel)
        {
            try
            {
                var file = await pastPaperDownloadService.Value.GetFileAsync(userId, paperId, fileId);
                if (file.OperationResult is not OperationResult.Succeeded || file.Data is null)
                {
                    return new(file.OperationResult) { Errors = file.Errors };
                }

                var paymentSource = DownloadPaymentSource.Free;
                if (!file.Data.Privileged && file.Data.Points != 0)
                {
                    if (userId <= 0 || !await OwnsPaperFileAsync(userId, file.Data))
                    {
                        return new(OperationResult.Failed) { Errors = [new() { Message = "This file must be bought on Gamatrain first.", Reference = "notPaid" }] };
                    }
                    paymentSource = DownloadPaymentSource.Owned;
                }

                return await DeliverUnchargedPaperAsync(file.Data, paymentSource, channel);
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
            }
        }

        public async Task<ResultData<GetPaperOwnershipResponseDto>> GetPaperOwnershipAsync(long userId, long paperId)
        {
            try
            {
                return await pastPaperDownloadService.Value.GetOwnershipAsync(userId, paperId);
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message, }] };
            }
        }


        /// <summary>
        /// A past paper file from this backend: its price (gama-api's rule), charged once through <c>IContentPurchaseService</c>
        /// (a file already bought here or on gama-api is free again; the paper's owner and admins never pay), a signed link to
        /// the private bucket, and the owner's commission. The link is made only after the charge, and a failed link refunds it.
        /// </summary>
        private async Task<ResultData<DownloadContentResponseDto>> DownloadOwnPaperAsync(DownloadContentRequestDto requestDto, long fileId)
        {
            var file = await pastPaperDownloadService.Value.GetFileAsync(requestDto.UserId, requestDto.Id, fileId);
            if (file.OperationResult is not OperationResult.Succeeded || file.Data is null)
            {
                return new(file.OperationResult) { Errors = file.Errors };
            }

            if (file.Data.Privileged || file.Data.Points <= 0)
            {
                var freeLink = await DeliverUnchargedPaperAsync(file.Data, DownloadPaymentSource.Free, DownloadChannel.Website);
                return ToDownloadResponse(freeLink, file.Data, paidBy: null);
            }

            ContentPurchaseRequestDto purchase = new()
            {
                UserId = requestDto.UserId,
                ContentType = PurchasableContentType.PastPaper,
                ContentId = file.Data.PaperId,
                Variant = file.Data.Variant,
                Points = file.Data.Points,
                SpendContentType = ContentType.PastPaper,
            };
            var charge = await contentPurchaseService.Value.ChargeAsync(purchase);
            if (charge.OperationResult is not OperationResult.Succeeded || charge.Data is null)
            {
                var refused = charge.Data?.Refused;
                return new(charge.OperationResult)
                {
                    Errors = charge.Errors,
                    Data = new()
                    {
                        Reason = refused?.Reason,
                        CurrentSubscriptionId = refused?.CurrentSubscriptionId,
                        CurrentPlanId = refused?.CurrentPlanId,
                        CurrentPlanTitle = refused?.CurrentPlanTitle,
                        UpgradeSuggestions = refused?.UpgradeSuggestions,
                        AvailableBillingIntervals = refused?.AvailableBillingIntervals,
                    },
                };
            }

            if (charge.Data.Spend is null)
            {
                var source = charge.Data.AlreadyPurchased ? DownloadPaymentSource.Owned : DownloadPaymentSource.Free;
                var unchargedLink = await DeliverUnchargedPaperAsync(file.Data, source, DownloadChannel.Website);
                return ToDownloadResponse(unchargedLink, file.Data, paidBy: null);
            }

            var link = await pastPaperDownloadService.Value.GetLinkAsync(file.Data);
            if (link.OperationResult is not OperationResult.Succeeded || link.Data is null)
            {
                await contentPurchaseService.Value.RefundAsync(purchase, charge.Data);
                return ToDownloadResponse(link, file.Data, paidBy: null);
            }

            var labels = await downloadEvents.Value.GetPaperLabelsAsync(file.Data);
            purchase.BoardId = labels.BoardId;
            purchase.ClassificationId = labels.ClassificationId;
            purchase.FileType = labels.FileType;
            var purchaseId = await contentPurchaseService.Value.CompletePurchaseAsync(purchase, charge.Data);
            if (purchaseId is null)
            {
                await RecordPaperDownloadAsync(file.Data, labels, DownloadPaymentSource.Unknown, DownloadChannel.Website);
                return ToDownloadResponse(link, file.Data, paidBy: null);
            }

            var paidBy = charge.Data.Spend.PaidBy;
            var paymentSource = paidBy switch
            {
                _ when paidBy == SpendSource.Points => DownloadPaymentSource.Points,
                _ when paidBy == SpendSource.SubscriptionQuota => DownloadPaymentSource.SubscriptionQuota,
                _ => DownloadPaymentSource.Unknown,
            };
            await RecordPaperDownloadAsync(file.Data, labels, paymentSource, DownloadChannel.Website, purchaseId);

            if (file.Data.OwnerUserId is long owner && owner != requestDto.UserId)
            {
                await AccrueCommissionAsync(requestDto, owner, file.Data.Points, ContentSource.Native);
            }

            return ToDownloadResponse(link, file.Data, paidBy);
        }

        private async Task<bool> OwnsPaperFileAsync(long userId, PastPaperDownloadDto file)
        {
            var bought = await contentPurchaseService.Value.GetPurchasedVariantsAsync(userId, PurchasableContentType.PastPaper, file.PaperId);
            return bought.Data?.Contains(file.Variant) == true;
        }

        private async Task<ResultData<Uri>> DeliverUnchargedPaperAsync(PastPaperDownloadDto file, DownloadPaymentSource paymentSource, DownloadChannel channel)
        {
            var link = await pastPaperDownloadService.Value.GetLinkAsync(file);
            if (link.OperationResult is OperationResult.Succeeded && link.Data is not null && !file.Privileged)
            {
                var labels = await downloadEvents.Value.GetPaperLabelsAsync(file);
                await RecordPaperDownloadAsync(file, labels, paymentSource, channel);
            }

            return link;
        }

        private Task RecordPaperDownloadAsync(PastPaperDownloadDto file, PaperDownloadLabelsDto labels, DownloadPaymentSource paymentSource,
            DownloadChannel channel, long? purchaseId = null) => downloadEvents.Value.RecordAsync(new()
            {
                ContentType = PurchasableContentType.PastPaper,
                ContentId = file.PaperId,
                Variant = file.Variant,
                ContentTitle = DownloadReportTaxonomy.Truncate(file.PaperTitle ?? $"Paper #{file.PaperId.ToString(CultureInfo.InvariantCulture)}", 512),
                BoardId = labels.BoardId,
                ClassificationId = labels.ClassificationId,
                Classification = labels.Classification,
                FileType = labels.FileType,
                FileTypeName = labels.FileTypeName,
                FileName = DownloadReportTaxonomy.Truncate(file.DownloadName, 512),
                PaymentSource = paymentSource,
                Channel = channel,
                PurchaseId = purchaseId,
                CreationDate = DateTimeOffset.UtcNow,
            });

        private static ResultData<DownloadContentResponseDto> ToDownloadResponse(ResultData<Uri> link, PastPaperDownloadDto file, SpendSource? paidBy) =>
            link.OperationResult is OperationResult.Succeeded && link.Data is not null
                ? new(OperationResult.Succeeded)
                {
                    Data = new()
                    {
                        Url = link.Data.ToString(),
                        Name = file.DownloadName,
                        Spent = paidBy is not null,
                        PaidBy = paidBy,
                    },
                }
                : new(OperationResult.Failed) { Errors = link.Errors };

        // Hardcoded, provably-correct mapping - DownloadContentType is this feature's own small
        // enum, ContentType is the broader, unrelated enum
        // GameService.SpendPointsAsync/ContentOwnerCommission use (which also has a Test member,
        // relevant only to the unrelated games/spends endpoint).
        private static ContentType MapContentType(DownloadContentType downloadContentType) => downloadContentType switch
        {
            _ when downloadContentType == DownloadContentType.Exam => ContentType.Exam,
            _ => ContentType.PastPaper,
        };

        /// <summary>Best-effort, like the charge's own record: a failed accrual never fails the download.</summary>
        private async Task AccrueCommissionAsync(DownloadContentRequestDto requestDto, long ownerId, long points, ContentSource source)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var settings = await applicationSettingsService.Value.GetApplicationSettingsAsync();
                var percent = settings.Data?.ContentOwnerCommissionPercent ?? 0;
                if (percent <= 0)
                {
                    return;
                }

                var amountUsd = points * percent / 100m / PointsPerUsd;

                uow.GetRepository<ContentOwnerCommission>().Add(new()
                {
                    OwnerUserId = ownerId,
                    DownloaderUserId = requestDto.UserId,
                    Reason = CommissionReason.ContentDownload,
                    Source = source,
                    ContentType = MapContentType(requestDto.ContentType),
                    ExternalContentId = requestDto.Id,
                    ExternalFileType = requestDto.FileType,
                    ExternalExtraId = requestDto.ExtraId,
                    Points = points,
                    CommissionPercent = percent,
                    AmountUsd = amountUsd,
                    CreationDate = DateTimeOffset.UtcNow,
                });
                _ = await uow.SaveChangesAsync();
            }
            catch (Exception exc)
            {
                // Commission accrual is not allowed to fail the download - the downloader has already been charged.
                Logger.Value.LogException(exc);
            }
        }
    }
}
