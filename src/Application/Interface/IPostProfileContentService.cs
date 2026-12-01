namespace GamaEdtech.Application.Interface
{
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.Identity;

    /// <summary>A user's published posts (confirmed, already published, not Private; Premium is included and flagged), for the preview on their public profile (implemented by PostService).</summary>
    [Injectable]
    public interface IPostProfileContentService
    {
        /// <summary>The newest <paramref name="limit"/> items owned by <paramref name="ownerUserId"/> (OwnerUserId only, never a
        /// fallback display owner), newest first, and the total count.</summary>
        Task<ResultData<ListDataSource<PublicProfilePostDto>>> GetPublishedByOwnerAsync(long ownerUserId, int limit);
    }
}
