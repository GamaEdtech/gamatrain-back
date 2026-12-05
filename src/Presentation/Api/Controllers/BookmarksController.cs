namespace GamaEdtech.Presentation.Api.Controllers
{
    using System.Diagnostics.CodeAnalysis;

    using Asp.Versioning;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.Identity;
    using GamaEdtech.Data.Dto.Bookmark;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Presentation.ViewModel.Bookmark;

    using Microsoft.AspNetCore.Mvc;

    /// <summary>
    /// A signed-in user's saved papers and exams (2026-12-05; gama-api's <c>bookmarks</c> before). Always the caller's own.
    /// See docs/business/support-and-social.md, "Bookmarks".
    /// </summary>
    [Route("api/v{version:apiVersion}/[controller]")]
    [ApiController]
    [ApiVersion("1.0")]
    [Permission(policy: null)]
    public class BookmarksController(Lazy<ILogger<BookmarksController>> logger, Lazy<IBookmarkService> bookmarkService)
        : ApiControllerBase<BookmarksController>(logger)
    {
        /// <summary>The caller's bookmarks, newest first; <c>title</c> is null for an item no longer published.</summary>
        [HttpGet(""), Produces<ApiResponse<BookmarkListDto>>()]
        public async Task<IActionResult<BookmarkListDto>> GetBookmarks([NotNull, FromQuery] BookmarkListRequestViewModel request)
        {
            try
            {
                BookmarkContentType? type = null;
                if (!string.IsNullOrWhiteSpace(request.Type) && (type = BookmarkContentType.FromRouteName(request.Type)) is null)
                {
                    return Ok<BookmarkListDto>(new(UnknownType));
                }

                var result = await bookmarkService.Value.GetBookmarksAsync(new()
                {
                    UserId = User.UserId(),
                    ContentType = type,
                    Page = request.Page ?? 1,
                    PageSize = request.PageSize ?? 20,
                });
                return Ok<BookmarkListDto>(new(result.Errors) { Data = result.Data });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return Ok<BookmarkListDto>(new(new Error { Message = exc.Message }));
            }
        }

        /// <summary>Whether the caller saved the item. <c>type</c>: paper or exam.</summary>
        [HttpGet("{type}/{id:long}"), Produces<ApiResponse<BookmarkStateViewModel>>()]
        public async Task<IActionResult<BookmarkStateViewModel>> GetState(string type, long id)
        {
            try
            {
                if (BookmarkContentType.FromRouteName(type) is not { } contentType)
                {
                    return Ok<BookmarkStateViewModel>(new(UnknownType));
                }

                var result = await bookmarkService.Value.IsBookmarkedAsync(User.UserId(), contentType, id);
                return Ok<BookmarkStateViewModel>(new(result.Errors) { Data = result.OperationResult == Constants.OperationResult.Succeeded ? new() { Bookmarked = result.Data } : null });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return Ok<BookmarkStateViewModel>(new(new Error { Message = exc.Message }));
            }
        }

        /// <summary>Saves a published paper or exam (<c>notFound</c> otherwise). Saving it again changes nothing.</summary>
        [HttpPut("{type}/{id:long}"), Produces<ApiResponse<bool>>()]
        public async Task<IActionResult<bool>> Add(string type, long id)
        {
            try
            {
                if (BookmarkContentType.FromRouteName(type) is not { } contentType)
                {
                    return Ok<bool>(new(UnknownType));
                }

                var result = await bookmarkService.Value.AddAsync(User.UserId(), contentType, id);
                return Ok<bool>(new(result.Errors) { Data = result.Data });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return Ok<bool>(new(new Error { Message = exc.Message }));
            }
        }

        /// <summary>Removes the caller's bookmark of the item. Answers whether there was one.</summary>
        [HttpDelete("{type}/{id:long}"), Produces<ApiResponse<bool>>()]
        public async Task<IActionResult<bool>> Remove(string type, long id)
        {
            try
            {
                if (BookmarkContentType.FromRouteName(type) is not { } contentType)
                {
                    return Ok<bool>(new(UnknownType));
                }

                var result = await bookmarkService.Value.RemoveAsync(User.UserId(), contentType, id);
                return Ok<bool>(new(result.Errors) { Data = result.Data });
            }
            catch (Exception exc)
            {
                Logger.Value.LogException(exc);
                return Ok<bool>(new(new Error { Message = exc.Message }));
            }
        }

        private static Error UnknownType => new() { Message = "Unknown content type: paper or exam.", Reference = "type" };
    }
}
