namespace GamaEdtech.Application.Service
{
    using System.Globalization;
    using System.Linq;

    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.Board;
    using GamaEdtech.Data.Dto.Curriculum;
    using GamaEdtech.Data.Dto.Taxonomy;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Curriculum;

    using Microsoft.EntityFrameworkCore;

    /// <summary>
    /// Keeps the old ids working now that the curriculum model is the one edited (phase 7). Every past paper, tutorial, exam,
    /// form and list still speaks the lookup lists' ids, so a row made or renamed in Admin › Curriculum is also written to
    /// <c>LegacyTaxonomyItems</c> (a new id after the highest), and gets that id as its <c>LegacyId</c>. A board created in
    /// the admin can then have papers, exams, tutorials and schools like any other. And a school's boards keep its
    /// <c>SchoolQualifications</c> in step. Goes when content moves onto the curriculum's own ids.
    /// See docs/business/curriculum.md, "After the write switch".
    /// </summary>
    internal static class CurriculumMirror
    {
        /// <summary>Writes one lookup item (new, or the one <paramref name="legacyId"/> names) and answers its id.</summary>
        internal static async Task<int> UpsertAsync(IUnitOfWork uow, int? legacyId, short kind, string title, string parent, int listOrder, string? metadata = null)
        {
            var repository = uow.GetRepository<LegacyTaxonomyItem, int>();
            var item = legacyId is int id
                ? await repository.GetManyQueryable(t => t.Id == id, includes: t => t.Include(p => p.Parents), tracking: true).FirstOrDefaultAsync()
                : null;
            if (item is null)
            {
                item = new()
                {
                    Id = legacyId ?? ((await repository.GetManyQueryable(t => true).MaxAsync(t => (int?)t.Id) ?? 0) + 1),
                    Kind = kind,
                    SyncDate = DateTimeOffset.UtcNow,
                    Parents = [],
                };
                repository.Add(item);
            }

            LegacyTaxonomyAdminService.Apply(item, new TaxonomyItemEditDto { Kind = kind, Title = title, ListOrder = listOrder, Parent = parent, Metadata = metadata });
            item.IsDeleted = false;
            _ = await uow.SaveChangesAsync();
            return item.Id;
        }

        /// <summary>A board's lookup item.</summary>
        internal static async Task MirrorBoardAsync(IUnitOfWork uow, CurriculumBoard board)
        {
            // A save that failed after writing the lookup item (a name too long for the native row, until 2026-12-02) left
            // that item linked to no board: the next save takes it back instead of adding another.
            board.LegacyId ??= await UnlinkedBoardItemAsync(uow, board.Name!);
            board.LegacyId = await UpsertAsync(uow, board.LegacyId, LegacyTaxonomyKinds.Board, board.Name!, string.Empty, board.ListOrder);
            await MirrorNativeBoardAsync(uow, board);
        }

        /// <summary>The newest board lookup item with exactly this title that no curriculum board points at, or null.</summary>
        private static Task<int?> UnlinkedBoardItemAsync(IUnitOfWork uow, string title)
        {
            var linked = uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => t.LegacyId != null).Select(t => t.LegacyId!.Value);
            return uow.GetRepository<LegacyTaxonomyItem, int>()
                .GetManyQueryable(t => t.Kind == LegacyTaxonomyKinds.Board && t.Title == title && !linked.Contains(t.Id))
                .OrderByDescending(t => t.Id).Select(t => (int?)t.Id).FirstOrDefaultAsync();
        }

        /// <summary>The board's row in the native <c>Boards</c> list (by its code, the lookup id), which old school rows and old
        /// clients still point at until the old tables go: made with the board, renamed with it.</summary>
        internal static async Task MirrorNativeBoardAsync(IUnitOfWork uow, CurriculumBoard board)
        {
            if (board.LegacyId is not int code)
            {
                return;
            }

            var repository = uow.GetRepository<Board, int>();
            var row = await repository.GetManyQueryable(t => t.Code == code, tracking: true).FirstOrDefaultAsync();
            if (row is null)
            {
                row = new() { Code = code, CreationDate = DateTimeOffset.UtcNow, CreationUserId = Domain.Entity.Identity.ApplicationUser.DefaultUserId };
                repository.Add(row);
            }

            row.Title = board.Name;
            row.Icon = IconOf(board.Logo) ?? row.Icon;
            _ = await uow.SaveChangesAsync();
        }

        /// <summary>The icon name of a logo that is one of the site's board images (<c>/images/boards/{icon}.svg</c>), the
        /// way the native list names it; null for any other logo.</summary>
        internal static string? IconOf(string? logo) =>
            logo is not null && logo.StartsWith(BoardImages, StringComparison.Ordinal) && logo.EndsWith(".svg", StringComparison.Ordinal) && logo.Length > BoardImages.Length + 4
                ? logo[BoardImages.Length..^4]
                : null;

        /// <summary>The site's board images, where a copied board's logo points (<c>/images/boards/{icon}.svg</c>).</summary>
        internal const string BoardImages = "/images/boards/";

        /// <summary>
        /// Sets a school's boards from their lookup ids (phase 9): the school's <c>SchoolQualifications</c> hold exactly those
        /// boards (rows of other boards go, a qualification's too), and its <c>SchoolBoards</c> the native boards with those
        /// codes, for what still reads them until the old tables go.
        /// </summary>
        internal static async Task SetSchoolBoardsAsync(IUnitOfWork uow, long schoolId, IEnumerable<int> codes, long userId, DateTimeOffset date)
        {
            List<int> wanted = [.. codes.Distinct()];
            var native = await uow.GetRepository<Board, int>().GetManyQueryable(t => t.Code != null && wanted.Contains(t.Code.Value)).Select(t => t.Id).ToListAsync();
            var schoolBoards = uow.GetRepository<SchoolBoard>();
            var old = await schoolBoards.GetManyQueryable(t => t.SchoolId == schoolId, tracking: true).ToListAsync();
            foreach (var gone in old.Where(t => !native.Contains(t.BoardId)))
            {
                schoolBoards.Remove(gone);
            }

            foreach (var id in native.Where(id => !old.Exists(t => t.BoardId == id)))
            {
                schoolBoards.Add(new() { SchoolId = schoolId, BoardId = id, CreationDate = date, CreationUserId = userId });
            }

            _ = await uow.SaveChangesAsync();

            // The copied rows follow the native ones (and keep their link to them); a board with no native row gets its own.
            await SyncSchoolAsync(uow, schoolId);
            var boards = await uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => t.LegacyId != null && wanted.Contains(t.LegacyId.Value)).Select(t => t.Id).ToListAsync();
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

        /// <summary>A school's boards as the curriculum model has them, in the boards' order: the code is the lookup id, the id
        /// the native board's (0 for a board with none); a hidden board is marked, so the school page doesn't link its empty
        /// search page.</summary>
        internal static async Task<List<BoardDto>> SchoolBoardsAsync(IUnitOfWork uow, long schoolId)
        {
            var boards = await (from link in uow.GetRepository<SchoolQualification>().GetManyQueryable(t => t.SchoolId == schoolId)
                                join board in uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => t.LegacyId != null) on link.BoardId equals board.Id
                                select new { Code = board.LegacyId!.Value, board.Name, board.Logo, board.ListOrder, board.IsEnabled }).Distinct().ToListAsync();
            List<int> codes = [.. boards.Select(t => t.Code)];
            var native = await uow.GetRepository<Board, int>().GetManyQueryable(t => t.Code != null && codes.Contains(t.Code.Value)).Select(t => new { t.Id, t.Code, t.Icon }).ToListAsync();
            return [.. boards.OrderBy(t => t.ListOrder).ThenBy(t => t.Name).Select(t =>
            {
                var row = native.Find(n => n.Code == t.Code);
                return new BoardDto { Id = row?.Id ?? 0, Code = t.Code, Title = t.Name, Icon = IconOf(t.Logo) ?? row?.Icon, IsEnabled = t.IsEnabled };
            })];
        }

        /// <summary>A document type's lookup item (an extra file type, which paper files point at), with its price multiplier
        /// in the metadata where pricing reads it; the rest of the item's metadata is kept. The question paper and mark scheme
        /// are columns of a paper, not extra file types, so they get none.</summary>
        internal static async Task MirrorDocumentTypeAsync(IUnitOfWork uow, CurriculumDocumentType documentType)
        {
            if (CurriculumCopyRules.IsPaperFile(documentType.Code))
            {
                return;
            }

            var current = documentType.LegacyId is int id
                ? await uow.GetRepository<LegacyTaxonomyItem, int>().GetManyQueryable(t => t.Id == id).Select(t => t.Metadata).FirstOrDefaultAsync()
                : null;
            documentType.LegacyId = await UpsertAsync(uow, documentType.LegacyId, LegacyTaxonomyKinds.ExtraFileType, documentType.Name!, string.Empty,
                documentType.ListOrder, PriceMetadata(current, documentType.PriceMultiplier));
        }

        /// <summary>A lookup item's metadata with <c>price_multiplier</c> set (or removed for none), the other keys kept.</summary>
        internal static string? PriceMetadata(string? metadata, decimal? multiplier)
        {
            System.Text.Json.Nodes.JsonObject json;
            try
            {
                json = System.Text.Json.Nodes.JsonNode.Parse(string.IsNullOrWhiteSpace(metadata) ? "{}" : metadata) as System.Text.Json.Nodes.JsonObject ?? [];
            }
            catch (System.Text.Json.JsonException)
            {
                json = [];
            }

            _ = json.Remove("price_multiplier");
            if (multiplier is decimal value)
            {
                json["price_multiplier"] = value;
            }

            return json.Count == 0 ? null : json.ToJsonString();
        }

        /// <summary>A qualification's lookup item (a grade, under its board's).</summary>
        internal static async Task MirrorQualificationAsync(IUnitOfWork uow, CurriculumQualification level)
        {
            var board = await uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => t.Id == level.BoardId).Select(t => t.LegacyId).FirstAsync();
            level.LegacyId = await UpsertAsync(uow, level.LegacyId, LegacyTaxonomyKinds.Grade, level.Name!, Key(board), level.ListOrder);
        }

        /// <summary>A syllabus's lookup item (a subject "Name (Code)", under its grade's as <c>0,grade</c>).</summary>
        internal static async Task MirrorSyllabusAsync(IUnitOfWork uow, CurriculumSyllabus syllabus)
        {
            var grade = await uow.GetRepository<CurriculumQualification, int>().GetManyQueryable(t => t.Id == syllabus.QualificationId).Select(t => t.LegacyId).FirstAsync();
            var title = syllabus.Code is null ? syllabus.Name! : $"{syllabus.Name} ({syllabus.Code})";
            syllabus.LegacyId = await UpsertAsync(uow, syllabus.LegacyId, LegacyTaxonomyKinds.Subject, title, $"0,{Key(grade)}", syllabus.ListOrder);
        }

        /// <summary>
        /// A syllabus's topics: gama-api lists them flat (a unit, then its chapters, by list order), so every topic of the
        /// syllabus is numbered again in tree order, and the ones with no lookup item get one.
        /// </summary>
        internal static async Task MirrorTopicsAsync(IUnitOfWork uow, int syllabusId)
        {
            var subject = await uow.GetRepository<CurriculumSyllabus, int>().GetManyQueryable(t => t.Id == syllabusId).Select(t => t.LegacyId).FirstAsync();
            var topics = await uow.GetRepository<CurriculumTopic, int>().GetManyQueryable(t => t.SyllabusId == syllabusId, tracking: true).ToListAsync();
            List<CurriculumTopic> ordered = [];
            foreach (var unit in topics.Where(t => t.ParentTopicId is null).OrderBy(t => t.ListOrder).ThenBy(t => t.Id))
            {
                ordered.Add(unit);
                ordered.AddRange(topics.Where(t => t.ParentTopicId == unit.Id).OrderBy(t => t.ListOrder).ThenBy(t => t.Id));
            }

            for (var i = 0; i < ordered.Count; i++)
            {
                var topic = ordered[i];
                topic.LegacyId = await UpsertAsync(uow, topic.LegacyId, LegacyTaxonomyKinds.Topic, topic.Name!, Key(subject), i + 1,
                    topic.ParentTopicId is null && topic.IsUnit ? "{\"season\":true}" : null);
            }
        }

        /// <summary>A paper's lookup item: its board's classification of that title ("Paper 4", shared by the board's
        /// subjects as on gama-api), made when the board has none.</summary>
        internal static async Task MirrorPaperAsync(IUnitOfWork uow, CurriculumPaper paper)
        {
            var board = await (from s in uow.GetRepository<CurriculumSyllabus, int>().GetManyQueryable(t => t.Id == paper.SyllabusId)
                               join q in uow.GetRepository<CurriculumQualification, int>().GetManyQueryable() on s.QualificationId equals q.Id
                               join b in uow.GetRepository<CurriculumBoard, int>().GetManyQueryable() on q.BoardId equals b.Id
                               select b.LegacyId).FirstAsync();
            var key = Key(board);
            paper.LegacyId ??= await uow.GetRepository<LegacyTaxonomyItem, int>()
                .GetManyQueryable(t => t.Kind == LegacyTaxonomyKinds.Classification && !t.IsDeleted && t.IsPaper == true && t.Title == paper.Name && t.Parents!.Any(p => p.ParentKey == key))
                .Select(t => (int?)t.Id).FirstOrDefaultAsync();
            paper.LegacyId = await UpsertAsync(uow, paper.LegacyId, LegacyTaxonomyKinds.Classification, paper.Name!, key, paper.ListOrder, "{\"is_paper\":true}");
        }

        /// <summary>A variant option's lookup item: the variant of that title, shared by every board as on gama-api.</summary>
        internal static async Task MirrorVariantAsync(IUnitOfWork uow, CurriculumVariantOption option)
        {
            var title = option.Code ?? option.Label!;
            option.LegacyId ??= await uow.GetRepository<LegacyTaxonomyItem, int>()
                .GetManyQueryable(t => t.Kind == LegacyTaxonomyKinds.Variant && !t.IsDeleted && t.Title == title).Select(t => (int?)t.Id).FirstOrDefaultAsync();
            option.LegacyId ??= await UpsertAsync(uow, null, LegacyTaxonomyKinds.Variant, title, string.Empty, option.ListOrder);
        }

        /// <summary>
        /// A school's <c>SchoolQualifications</c> from its <c>SchoolBoards</c>: a board it has gets its board-only row, a board it
        /// no longer has loses the row copied from it. Rows an admin added with a qualification are left alone.
        /// </summary>
        internal static async Task SyncSchoolAsync(IUnitOfWork uow, long schoolId)
        {
            var boards = await (from schoolBoard in uow.GetRepository<SchoolBoard>().GetManyQueryable(t => t.SchoolId == schoolId)
                                join board in uow.GetRepository<Board, int>().GetManyQueryable() on schoolBoard.BoardId equals board.Id
                                join curriculum in uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => t.LegacyId != null) on board.Code equals curriculum.LegacyId
                                select new { schoolBoard.Id, BoardId = curriculum.Id, schoolBoard.CreationDate, schoolBoard.CreationUserId }).ToListAsync();
            var repository = uow.GetRepository<SchoolQualification>();
            var rows = await repository.GetManyQueryable(t => t.SchoolId == schoolId, tracking: true).ToListAsync();

            foreach (var gone in rows.Where(t => t.LegacySchoolBoardId is long id && boards.TrueForAll(b => b.Id != id)).ToList())
            {
                repository.Remove(gone);
                _ = rows.Remove(gone);
            }

            foreach (var board in boards.Where(b => !rows.Exists(t => t.LegacySchoolBoardId == b.Id || (t.BoardId == b.BoardId && t.QualificationId == null))))
            {
                repository.Add(new() { SchoolId = schoolId, BoardId = board.BoardId, LegacySchoolBoardId = board.Id, CreationDate = board.CreationDate, CreationUserId = board.CreationUserId });
            }

            _ = await uow.SaveChangesAsync();
        }

        private static string Key(int? legacyId) => legacyId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
    }
}
