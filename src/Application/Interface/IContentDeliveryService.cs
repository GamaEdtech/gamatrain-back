namespace GamaEdtech.Application.Interface
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.Content;
    using GamaEdtech.Data.Dto.Provider.ContentDelivery;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;

    [Injectable]
    public interface IContentDeliveryService
    {
        /// <summary>
        /// Resolves a past paper file's download URL (an Exam request is refused: its files were
        /// gama-api's, which is gone; multimedia was removed in 2026-12). If the file has a price and
        /// isn't paid yet, charges the downloader (quota-then-points, same as
        /// GameService.SpendPointsAsync) and, only if that charge succeeds, accrues a commission to the
        /// paper's owner. Returns the URL once the lookup and any required charge succeed.
        /// </summary>
        Task<ResultData<DownloadContentResponseDto>> DownloadContentAsync([NotNull] DownloadContentRequestDto requestDto);

        /// <summary>Issues a link for an available or previously purchased file without charging. Used by the exam import.</summary>
        Task<ResultData<Uri>> GetAvailablePaperLinkAsync(long userId, long paperId, long fileId, DownloadChannel channel);

        /// <summary>Which of a past paper's files the user already owns, so the paper page can show them as owned before a
        /// click. Per user: never cached.</summary>
        Task<ResultData<GetPaperOwnershipResponseDto>> GetPaperOwnershipAsync(long userId, long paperId);

        /// <summary>
        /// Lists ContentOwnerCommission rows (every accrual; payouts are tracked separately, see
        /// ICommissionPayoutService). Callers are responsible for scoping the specification: a content owner's own
        /// report must include OwnerUserIdEqualsSpecification for the caller, while an admin report
        /// may omit it to see every owner.
        /// </summary>
        Task<ResultData<ListDataSource<ContentOwnerCommissionDto>>> GetContentOwnerCommissionsAsync(ListRequestDto<ContentOwnerCommission>? requestDto = null);

        /// <summary>
        /// Commission accrued to requestDto.UserId, bucketed by day-of-week or month (see Period) and summed as
        /// AmountUsd per bucket, plus the total across the whole [StartDate, EndDate] range. Same
        /// period/range shape and validation as ITransactionService.GetStatisticsAsync.
        /// </summary>
        Task<ResultData<GetCommissionStatisticsResponseDto>> GetCommissionStatisticsAsync([NotNull] GetCommissionStatisticsRequestDto requestDto);
    }
}
