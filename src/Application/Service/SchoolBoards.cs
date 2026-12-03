namespace GamaEdtech.Application.Service
{
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.Board;
    using GamaEdtech.Domain.Entity.Curriculum;

    using Microsoft.EntityFrameworkCore;

    /// <summary>
    /// A school's boards: curriculum boards, held in <c>SchoolQualifications</c> (a board-only row per board, plus any row an
    /// admin added with a qualification). The API names a board by its old id (the curriculum board's <c>LegacyId</c>). Until
    /// 2026-12-03 the native <c>Boards</c>/<c>SchoolBoards</c> tables were kept in step too (<c>CurriculumMirror</c>).
    /// See docs/business/schools-directory.md, "Boards".
    /// </summary>
    internal static class SchoolBoards
    {
        /// <summary>The site's board images, where a board's logo points (<c>/images/boards/{icon}.svg</c>).</summary>
        internal const string BoardImages = "/images/boards/";

        /// <summary>Sets a school's boards to these (old ids): rows of other boards go (a qualification's too), each new board
        /// gets its board-only row. A code the curriculum doesn't know is skipped.</summary>
        internal static async Task SetAsync(IUnitOfWork uow, long schoolId, IEnumerable<int> codes, long userId, DateTimeOffset date)
        {
            List<int?> wanted = [.. codes.Distinct().Select(t => (int?)t)];
            var boards = await uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => wanted.Contains(t.LegacyId)).Select(t => t.Id).ToListAsync();
            var repository = uow.GetRepository<SchoolQualification>();
            var rows = await repository.GetManyQueryable(t => t.SchoolId == schoolId, tracking: true).ToListAsync();
            foreach (var gone in rows.Where(t => !boards.Contains(t.BoardId)))
            {
                repository.Remove(gone);
            }

            foreach (var id in boards.Where(id => !rows.Exists(t => t.BoardId == id)))
            {
                repository.Add(new() { SchoolId = schoolId, BoardId = id, CreationDate = date, CreationUserId = userId });
            }

            _ = await uow.SaveChangesAsync();
        }

        /// <summary>A school's boards in the boards' order: id and code are the old id; a hidden board is marked, so the school
        /// page doesn't link its empty search page.</summary>
        internal static async Task<List<BoardDto>> OfAsync(IUnitOfWork uow, long schoolId)
        {
            var boards = await (from link in uow.GetRepository<SchoolQualification>().GetManyQueryable(t => t.SchoolId == schoolId)
                                join board in uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => t.LegacyId != null) on link.BoardId equals board.Id
                                select new { Code = board.LegacyId!.Value, board.Name, board.Logo, board.ListOrder, board.IsEnabled }).Distinct().ToListAsync();
            return [.. boards.OrderBy(t => t.ListOrder).ThenBy(t => t.Name).Select(t => new BoardDto { Id = t.Code, Code = t.Code, Title = t.Name, Icon = IconOf(t.Logo), IsEnabled = t.IsEnabled })];
        }

        /// <summary>The icon name of a logo that is one of the site's board images, or null.</summary>
        internal static string? IconOf(string? logo) =>
            logo is not null && logo.StartsWith(BoardImages, StringComparison.Ordinal) && logo.EndsWith(".svg", StringComparison.Ordinal) && logo.Length > BoardImages.Length + 4
                ? logo[BoardImages.Length..^4]
                : null;
    }
}
