namespace GamaEdtech.Application.Interface
{
    using System.Diagnostics.CodeAnalysis;

    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAnnotation;
    using GamaEdtech.Data.Dto.Bookmark;
    using GamaEdtech.Domain.Enumeration;

    /// <summary>
    /// A signed-in user's saved papers and exams (2026-12-05; gama-api's <c>bookmarks</c> before). See
    /// docs/business/support-and-social.md, "Bookmarks".
    /// </summary>
    [Injectable]
    public interface IBookmarkService
    {
        /// <summary>Saves the item for the user (an existing, not deleted paper or exam; <c>notFound</c> otherwise). Saving it
        /// again changes nothing. Answers true.</summary>
        Task<ResultData<bool>> AddAsync(long userId, [NotNull] BookmarkContentType contentType, long contentId);

        /// <summary>Removes the user's bookmark of the item, if any. Answers whether one was removed.</summary>
        Task<ResultData<bool>> RemoveAsync(long userId, [NotNull] BookmarkContentType contentType, long contentId);

        /// <summary>Whether the user saved the item.</summary>
        Task<ResultData<bool>> IsBookmarkedAsync(long userId, [NotNull] BookmarkContentType contentType, long contentId);

        /// <summary>The user's bookmarks, newest first, with each item's title (null once deleted).</summary>
        Task<ResultData<BookmarkListDto>> GetBookmarksAsync([NotNull] BookmarkListRequestDto requestDto);
    }
}
