namespace GamaEdtech.Application.Interface
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.Identity;

    /// <summary>
    /// What a public profile page shows besides the profile itself: the owner's published content and related teachers.
    /// Kept out of <see cref="IIdentityService"/> on purpose: the content services depend on it, so it must not depend on them.
    /// </summary>
    [Injectable]
    public interface IPublicProfileContentService
    {
        /// <summary>A bounded preview (newest first) and the full counts of the profile owner's published papers, exams and posts.</summary>
        Task<ResultData<PublicProfileContentDto>> GetContentAsync([NotNull] PublicProfileContentRequestDto requestDto);

        /// <summary>Recently active public teachers on the same board; empty unless the profile itself is a teacher with a board.</summary>
        Task<ResultData<PublicProfileRelatedTeachersDto>> GetRelatedTeachersAsync([NotNull] PublicProfileRelatedTeachersRequestDto requestDto);
    }
}
