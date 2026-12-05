namespace GamaEdtech.Application.Service
{
    using System.Diagnostics.CodeAnalysis;
    using System.Linq;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.Core;
    using GamaEdtech.Common.Data;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Common.Service;
    using GamaEdtech.Data.Dto.Bookmark;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;
    using GamaEdtech.Domain.Specification.Exam;
    using GamaEdtech.Domain.Specification.PastPaper;

    using Microsoft.AspNetCore.Http;
    using Microsoft.EntityFrameworkCore;
    using Microsoft.Extensions.Logging;

    using static GamaEdtech.Common.Core.Constants;

    /// <inheritdoc cref="IBookmarkService"/>
    public sealed class BookmarkService(Lazy<IUnitOfWorkProvider> unitOfWorkProvider, Lazy<IHttpContextAccessor> httpContextAccessor,
        Lazy<ILogger<BookmarkService>> logger)
        : ServiceBase<BookmarkService>(unitOfWorkProvider, httpContextAccessor, logger), IBookmarkService
    {
        private const int MaxPageSize = 100;

        public async Task<ResultData<bool>> AddAsync(long userId, [NotNull] BookmarkContentType contentType, long contentId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();

                // Only what the website shows: a draft or deleted item can't be saved (and its title never reaches the list).
                if (!await IsPublishedAsync(uow, contentType, contentId))
                {
                    return Invalid<bool>("notFound", "No such item.");
                }

                var repository = uow.GetRepository<Bookmark>();
                if (await repository.AnyAsync(t => t.UserId == userId && t.ContentType == contentType && t.ContentId == contentId))
                {
                    return new(OperationResult.Succeeded) { Data = true };
                }

                repository.Add(new Bookmark { UserId = userId, ContentType = contentType, ContentId = contentId, CreationDate = DateTimeOffset.UtcNow });
                try
                {
                    _ = await uow.SaveChangesAsync();
                }
                catch (DbUpdateException)
                {
                    // A double click raced past the check above: the unique index kept one row, which is all we want.
                    var other = UnitOfWorkProvider.Value.CreateUnitOfWork();
                    if (!await other.GetRepository<Bookmark>().AnyAsync(t => t.UserId == userId && t.ContentType == contentType && t.ContentId == contentId))
                    {
                        throw;
                    }
                }

                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                return Error<bool>(exc);
            }
        }

        public async Task<ResultData<bool>> RemoveAsync(long userId, [NotNull] BookmarkContentType contentType, long contentId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var repository = uow.GetRepository<Bookmark>();
                var bookmark = await repository.GetManyQueryable(t => t.UserId == userId && t.ContentType == contentType && t.ContentId == contentId, tracking: true)
                    .FirstOrDefaultAsync();
                if (bookmark is null)
                {
                    return new(OperationResult.Succeeded) { Data = false };
                }

                repository.Remove(bookmark);
                _ = await uow.SaveChangesAsync();
                return new(OperationResult.Succeeded) { Data = true };
            }
            catch (Exception exc)
            {
                return Error<bool>(exc);
            }
        }

        public async Task<ResultData<bool>> IsBookmarkedAsync(long userId, [NotNull] BookmarkContentType contentType, long contentId)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var found = await uow.GetRepository<Bookmark>().AnyAsync(t => t.UserId == userId && t.ContentType == contentType && t.ContentId == contentId);
                return new(OperationResult.Succeeded) { Data = found };
            }
            catch (Exception exc)
            {
                return Error<bool>(exc);
            }
        }

        public async Task<ResultData<BookmarkListDto>> GetBookmarksAsync([NotNull] BookmarkListRequestDto requestDto)
        {
            try
            {
                var uow = UnitOfWorkProvider.Value.CreateUnitOfWork();
                var userId = requestDto.UserId;
                var query = uow.GetRepository<Bookmark>().GetManyQueryable(t => t.UserId == userId);
                if (requestDto.ContentType is { } type)
                {
                    query = query.Where(t => t.ContentType == type);
                }

                var size = Math.Clamp(requestDto.PageSize, 1, MaxPageSize);
                var total = await query.CountAsync();
                var rows = await query.OrderByDescending(t => t.CreationDate).ThenByDescending(t => t.Id)
                    .Skip((Math.Max(requestDto.Page, 1) - 1) * size).Take(size)
                    .Select(t => new { t.ContentType, t.ContentId, t.CreationDate })
                    .ToListAsync();

                // Titles only of what is still published: one query per kind.
                List<long> paperIds = [.. rows.Where(t => t.ContentType == BookmarkContentType.Paper).Select(t => t.ContentId)];
                List<long> examIds = [.. rows.Where(t => t.ContentType == BookmarkContentType.Exam).Select(t => t.ContentId)];
                var papers = paperIds.Count == 0 ? [] : await uow.GetRepository<PastPaper>().GetManyQueryable(new PublishedPastPaperSpecification())
                    .Where(t => paperIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Title);
                var exams = examIds.Count == 0 ? [] : await uow.GetRepository<Exam>().GetManyQueryable(new PublishedExamSpecification())
                    .Where(t => examIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Title);

                List<BookmarkItemDto> items = [.. rows.Select(t => new BookmarkItemDto
                {
                    ContentType = t.ContentType.Name,
                    ContentId = t.ContentId,
                    Title = (t.ContentType == BookmarkContentType.Paper ? papers : exams).GetValueOrDefault(t.ContentId),
                    CreationDate = t.CreationDate,
                })];
                return new(OperationResult.Succeeded) { Data = new() { Total = total, Items = items } };
            }
            catch (Exception exc)
            {
                return Error<BookmarkListDto>(exc);
            }
        }

        private static Task<bool> IsPublishedAsync(IUnitOfWork uow, BookmarkContentType contentType, long contentId) => contentType == BookmarkContentType.Paper
            ? uow.GetRepository<PastPaper>().GetManyQueryable(new PublishedPastPaperSpecification()).AnyAsync(t => t.Id == contentId)
            : uow.GetRepository<Exam>().GetManyQueryable(new PublishedExamSpecification()).AnyAsync(t => t.Id == contentId);

        private static ResultData<T> Invalid<T>(string reference, string message) => new(OperationResult.NotValid) { Errors = [new() { Message = message, Reference = reference }] };

        private ResultData<T> Error<T>(Exception exc)
        {
            Logger.Value.LogException(exc);
            return new(OperationResult.Failed) { Errors = [new() { Message = exc.Message }] };
        }
    }
}
