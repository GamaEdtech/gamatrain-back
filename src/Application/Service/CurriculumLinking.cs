namespace GamaEdtech.Application.Service
{
    using System.Linq;
    using System.Linq.Expressions;

    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.Curriculum;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;

    /// <summary>
    /// The content lists' topic links from the curriculum model: one hop through GAMA, exact links only, each board's tab
    /// scope, ordered own → GAMA → the other boards. What the links bring in is stored (<c>CurriculumContentPlacements</c>,
    /// <see cref="CurriculumPlacementSync"/>), so a list reads it with one indexed lookup; until 2026-12-04 each request worked
    /// it out into lists of hundreds of topic ids, and a big board's list took over a minute. See docs/business/curriculum.md,
    /// "Linked lists".
    /// </summary>
    internal static class CurriculumLinking
    {
        /// <summary>
        /// A content list filtered by place or topic: <see cref="Own"/>, the board's own (on the content's keys, or tagged with the
        /// topic or its chapters), and <see cref="Other"/>, what the topics' exact links bring in from GAMA and the other boards
        /// (read from <c>CurriculumContentPlacements</c>), never the same row twice. <see cref="Query"/> is both, as one
        /// <c>UNION ALL</c>: each side keeps its own index, where an <c>OR</c> made SQL Server read every row.
        /// </summary>
        internal sealed class Linked<T>
            where T : class
        {
            private readonly IQueryable<CurriculumContentPlacement>? placements;
            private readonly Func<CurriculumPlacementSource, int, int>? rankOf;

            internal Linked(IQueryable<T> own, IQueryable<T>? other = null, bool isLinked = false, Expression<Func<T, int>>? rank = null,
                IQueryable<CurriculumContentPlacement>? placements = null, Func<CurriculumPlacementSource, int, int>? rankOf = null)
            {
                Own = own;
                Other = other;
                IsLinked = isLinked;
                Rank = rank;
                this.placements = placements;
                this.rankOf = rankOf;
            }

            internal IQueryable<T> Own { get; }

            internal IQueryable<T>? Other { get; }

            internal IQueryable<T> Query => Other is null ? Own : Own.Concat(Other);

            /// <summary>The list is a board's (its items are labelled own, GAMA or another board), whatever its scope.</summary>
            internal bool IsLinked { get; }

            /// <summary>A row's place, for ordering in SQL: 0 for own, 1 for GAMA's, then 2, 3... for each other board in the
            /// board's order; null when nothing is linked in.</summary>
            internal Expression<Func<T, int>>? Rank { get; }

            /// <summary>The place of each linked-in row (of these ids, or all): one query; own rows are not in it.</summary>
            internal async Task<Dictionary<long, int>> RanksAsync(IReadOnlyCollection<long>? ids = null)
            {
                if (Other is null || placements is null || rankOf is null)
                {
                    return [];
                }

                var other = Other.Select(IdOf<T>());
                var rows = placements.Where(t => other.Contains(t.ContentId));
                if (ids is not null)
                {
                    List<long> wanted = [.. ids];
                    rows = rows.Where(t => wanted.Contains(t.ContentId));
                }

                var found = await rows.Select(t => new { t.ContentId, t.Source, t.SourceBoardId }).ToListAsync();
                return found.GroupBy(t => t.ContentId).ToDictionary(t => t.Key, t => t.Min(r => rankOf(r.Source, r.SourceBoardId)));
            }

            /// <summary>The label of a place (<see cref="Rank"/>).</summary>
            internal static string Source(int rank) => rank switch
            {
                0 => CurriculumLinkSource.Own,
                1 => CurriculumLinkSource.Master,
                _ => CurriculumLinkSource.OtherBoard,
            };
        }

        /// <summary>
        /// Splits a list into the board's own and what links bring in, for the deepest of a topic, else the place's syllabus,
        /// level or board (<paramref name="place"/>, the request's ids already translated), following the board's scope for
        /// the tab. A topic or place the curriculum doesn't know matches nothing; with no place, the list is unfiltered.
        /// </summary>
        internal static async Task<Linked<T>> LinkAsync<T>(IUnitOfWork uow, IQueryable<T> query, CurriculumContentKind kind, CurriculumContentTab tab,
            Place place, long? topic, Expression<Func<T, bool>> ownPlace)
            where T : class
        {
            ArgumentNullException.ThrowIfNull(uow);
            ArgumentNullException.ThrowIfNull(query);
            ArgumentNullException.ThrowIfNull(place);
            ArgumentNullException.ThrowIfNull(ownPlace);
            if (place.None)
            {
                return new(query.Where(t => false));
            }

            var topics = uow.GetRepository<CurriculumTopic, int>().GetManyQueryable();
            var syllabi = uow.GetRepository<CurriculumSyllabus, int>().GetManyQueryable();
            var qualifications = uow.GetRepository<CurriculumQualification, int>().GetManyQueryable();

            // The topics whose lists are asked for (a whole board's are read by board, without them), the board, and the
            // board's own rows.
            IQueryable<int>? viewTopics = null;
            int? boardId;
            var own = ownPlace;
            if (topic is long topicLegacy)
            {
                var row = await topics.Where(t => t.LegacyId == topicLegacy).Select(t => new { t.Id, t.SyllabusId }).FirstOrDefaultAsync();
                if (row is null)
                {
                    return new(query.Where(t => false));
                }

                var topicId = row.Id;
                viewTopics = topics.Where(t => t.Id == topicId || t.ParentTopicId == topicId).Select(t => t.Id);
                boardId = await (from s in syllabi where s.Id == row.SyllabusId join q in qualifications on s.QualificationId equals q.Id select (int?)q.BoardId).FirstOrDefaultAsync();
                var tagged = viewTopics;
                var contentTopics = uow.GetRepository<CurriculumContentTopic, long>().GetManyQueryable();
                own = OnId<T>(id => contentTopics.Any(c => c.ContentKind == kind && c.ContentId == id && tagged.Contains(c.TopicId)));
            }
            else if (place.Syllabus is int syllabus)
            {
                viewTopics = topics.Where(t => t.SyllabusId == syllabus).Select(t => t.Id);
                boardId = await (from s in syllabi where s.Id == syllabus join q in qualifications on s.QualificationId equals q.Id select (int?)q.BoardId).FirstOrDefaultAsync();
            }
            else if (place.Level is int level)
            {
                viewTopics = from t in topics join s in syllabi on t.SyllabusId equals s.Id where s.QualificationId == level select t.Id;
                boardId = await qualifications.Where(t => t.Id == level).Select(t => (int?)t.BoardId).FirstOrDefaultAsync();
            }
            else if (place.Board is int board)
            {
                boardId = board;
            }
            else
            {
                return new(query.Where(ownPlace));
            }

            var viewBoard = boardId is int b ? await uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => t.Id == b).Select(t => new { t.Id, t.IsMaster }).FirstOrDefaultAsync() : null;
            if (viewBoard is null)
            {
                return new(query.Where(topic is null ? ownPlace : t => false));
            }

            var scope = await uow.GetRepository<CurriculumBoardTab, int>().GetManyQueryable(t => t.BoardId == viewBoard.Id && t.Tab == tab)
                .Select(t => t.Scope).FirstOrDefaultAsync() ?? CurriculumLinkRules.DefaultScope(tab);
            if (scope == CurriculumLinkScope.Own)
            {
                return new(query.Where(own), isLinked: true);
            }

            // GAMA's list has only other boards' rows; another board's has GAMA's, and the other boards' when its scope is All.
            var placements = uow.GetRepository<CurriculumContentPlacement, long>().GetManyQueryable(t => t.ContentKind == kind);
            placements = viewTopics is null ? placements.Where(t => t.ViewBoardId == viewBoard.Id) : placements.Where(t => viewTopics.Contains(t.ViewTopicId));
            if (scope != CurriculumLinkScope.All && !viewBoard.IsMaster)
            {
                placements = placements.Where(t => t.Source == CurriculumPlacementSource.Master);
            }

            // The other boards in the board's order: those it lists first, then by their list order.
            var preferred = await uow.GetRepository<CurriculumBoardLinkOrder, int>().GetManyQueryable(t => t.BoardId == viewBoard.Id)
                .OrderBy(t => t.ListOrder).Select(t => t.OtherBoardId).ToListAsync();
            var boards = await uow.GetRepository<CurriculumBoard, int>().GetManyQueryable().Select(t => new { t.Id, t.ListOrder }).ToListAsync();
            List<int> order = [.. boards.OrderBy(t => Position(preferred, t.Id)).ThenBy(t => t.ListOrder).ThenBy(t => t.Id).Select(t => t.Id)];

            var linkedIds = placements.Select(t => t.ContentId);
            var other = query.Where(Not(own)).Where(OnId<T>(id => linkedIds.Contains(id)));
            return new(query.Where(own), other, true, RankOf(own, placements, order), placements,
                (source, sourceBoard) => source == CurriculumPlacementSource.Master ? 1 : 2 + Position(order, sourceBoard));
        }

        // An id's place in a list, after the list when it isn't in it.
        private static int Position(List<int> list, int id) => list.IndexOf(id) is var i and >= 0 ? i : list.Count;

        // own ? 0 : the smallest place of the row's placements (GAMA 1, then each board in order from 2).
        private static Expression<Func<T, int>> RankOf<T>(Expression<Func<T, bool>> own, IQueryable<CurriculumContentPlacement> placements, List<int> order)
        {
            var p = Expression.Parameter(typeof(CurriculumContentPlacement), "p");
            Expression boardPlace = Expression.Constant(2 + order.Count);
            for (var i = order.Count - 1; i >= 0; i--)
            {
                boardPlace = Expression.Condition(Expression.Equal(Expression.Property(p, nameof(CurriculumContentPlacement.SourceBoardId)), Expression.Constant(order[i])),
                    Expression.Constant(2 + i), boardPlace);
            }

            Expression<Func<CurriculumContentPlacement, bool>> fromMaster = t => t.Source == CurriculumPlacementSource.Master;
            var placeOf = Expression.Lambda<Func<CurriculumContentPlacement, int?>>(
                Expression.Convert(Expression.Condition(new ParameterSwap(fromMaster.Parameters[0], p).Visit(fromMaster.Body), Expression.Constant(1), boardPlace), typeof(int?)), p);
            var last = 2 + order.Count;
            var linked = OnRank<T>(id => placements.Where(t => t.ContentId == id).Min(placeOf) ?? last, own.Parameters[0]);
            return Expression.Lambda<Func<T, int>>(Expression.Condition(own.Body, Expression.Constant(0), linked), own.Parameters[0]);
        }

        // t => template(t.Id)
        private static Expression<Func<T, bool>> OnId<T>(Expression<Func<long, bool>> template)
        {
            var content = Expression.Parameter(typeof(T), "t");
            return Expression.Lambda<Func<T, bool>>(new ParameterSwap(template.Parameters[0], Expression.Property(content, "Id")).Visit(template.Body), content);
        }

        private static Expression OnRank<T>(Expression<Func<long, int>> template, ParameterExpression content) =>
            new ParameterSwap(template.Parameters[0], Expression.Property(content, "Id")).Visit(template.Body);

        private static Expression<Func<T, long>> IdOf<T>()
        {
            var content = Expression.Parameter(typeof(T), "t");
            return Expression.Lambda<Func<T, long>>(Expression.Property(content, "Id"), content);
        }

        private static Expression<Func<T, bool>> Not<T>(Expression<Func<T, bool>> predicate) =>
            Expression.Lambda<Func<T, bool>>(Expression.Not(predicate.Body), predicate.Parameters);

        /// <summary>A place filter's curriculum rows: the board, level and syllabus the request's old ids name. <c>None</c> when
        /// one it names doesn't exist (or a course is asked for: there are none), so nothing matches.</summary>
        internal sealed record Place(int? Board, int? Level, int? Syllabus, bool None);

        /// <summary>Content on the place's own keys: its board, level and syllabus, each when the filter names it; nothing when
        /// <see cref="Place.None"/>.</summary>
        internal static IQueryable<T> InPlace<T>(IQueryable<T> query, Place place)
            where T : class, ICurriculumPlaced
        {
            if (place.None)
            {
                return query.Where(t => false);
            }

            if (place.Board is int board)
            {
                query = query.Where(t => t.CurriculumBoardId == board);
            }

            if (place.Level is int level)
            {
                query = query.Where(t => t.CurriculumQualificationId == level);
            }

            return place.Syllabus is int syllabus ? query.Where(t => t.CurriculumSyllabusId == syllabus) : query;
        }

        /// <summary>The old ids of a place filter (the API's <c>section</c>, <c>base</c>, <c>lesson</c>, <c>course</c>) as
        /// curriculum rows; the API edge's translation, so content is filtered on its curriculum keys.</summary>
        internal static async Task<Place> PlaceAsync(IUnitOfWork uow, long? section, long? grade, long? lesson, long? course)
        {
            static int? Legacy(long? id) => id is > 0 and <= int.MaxValue ? (int)id.Value : null;
            int? board = null, level = null, syllabus = null;
            var none = course is > 0;
            if (Legacy(lesson) is int s)
            {
                syllabus = await uow.GetRepository<CurriculumSyllabus, int>().GetManyQueryable(t => t.LegacyId == s).OrderBy(t => t.Id).Select(t => (int?)t.Id).FirstOrDefaultAsync();
                none |= syllabus is null;
            }

            if (Legacy(grade) is int g)
            {
                level = await uow.GetRepository<CurriculumQualification, int>().GetManyQueryable(t => t.LegacyId == g).OrderBy(t => t.Id).Select(t => (int?)t.Id).FirstOrDefaultAsync();
                none |= level is null;
            }

            if (Legacy(section) is int b)
            {
                board = await uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => t.LegacyId == b).OrderBy(t => t.Id).Select(t => (int?)t.Id).FirstOrDefaultAsync();
                none |= board is null;
            }

            return new(board, level, syllabus, none);
        }

        /// <summary>The curriculum rows of an old id in a list whose rows each keep it (a paper type is one row per syllabus, a
        /// variant one option per board): every one of them, empty when there is none.</summary>
        internal static async Task<List<int>> RowsOfAsync<T>(IUnitOfWork uow, long legacyId, Expression<Func<T, bool>> byLegacyId, Expression<Func<T, int>> id)
            where T : class, Common.DataAccess.Entities.IEntity<T, int> =>
            legacyId is > 0 and <= int.MaxValue ? await uow.GetRepository<T, int>().GetManyQueryable(byLegacyId).Select(id).ToListAsync() : [];

        /// <summary>Orders by rank first (when ranked), then by <paramref name="key"/>.</summary>
        internal static IOrderedQueryable<T> OrderFirst<T, TKey>(IQueryable<T> query, Expression<Func<T, int>>? rank, Expression<Func<T, TKey>> key, bool descending)
        {
            ArgumentNullException.ThrowIfNull(query);
            if (rank is null)
            {
                return descending ? query.OrderByDescending(key) : query.OrderBy(key);
            }

            var ranked = query.OrderBy(rank);
            return descending ? ranked.ThenByDescending(key) : ranked.ThenBy(key);
        }

        private sealed class ParameterSwap(ParameterExpression from, Expression to) : ExpressionVisitor
        {
            protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
        }
    }
}
