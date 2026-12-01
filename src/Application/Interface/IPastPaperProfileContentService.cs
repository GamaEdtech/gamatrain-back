namespace GamaEdtech.Application.Interface
{
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.Identity;

    /// <summary>A user's published past papers (confirmed, not deleted), for the preview on their public profile (implemented by NativePastPaperSource).</summary>
    [Injectable]
    public interface IPastPaperProfileContentService
    {
        /// <summary>The newest <paramref name="limit"/> items owned by <paramref name="ownerUserId"/> (OwnerUserId only, never a
        /// fallback display owner), newest first, and the total count.</summary>
        Task<ResultData<ListDataSource<PublicProfilePastPaperDto>>> GetPublishedByOwnerAsync(long ownerUserId, int limit);
    }
}
