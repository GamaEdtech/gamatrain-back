namespace GamaEdtech.Application.Interface
{
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.Identity;

    /// <summary>A user's published exams (a public status, not deleted), for the preview on their public profile (implemented by NativeExamSource).</summary>
    [Injectable]
    public interface IExamProfileContentService
    {
        /// <summary>The newest <paramref name="limit"/> items owned by <paramref name="ownerUserId"/> (OwnerUserId only, never a
        /// fallback display owner), newest first, and the total count.</summary>
        Task<ResultData<ListDataSource<PublicProfileExamDto>>> GetPublishedByOwnerAsync(long ownerUserId, int limit);
    }
}
