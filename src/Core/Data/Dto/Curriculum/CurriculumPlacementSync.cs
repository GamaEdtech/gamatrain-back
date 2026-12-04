namespace GamaEdtech.Data.Dto.Curriculum
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    /// <summary>One row of <c>CurriculumContentPlacements</c>, as a value (the table's columns but its id).</summary>
    public readonly record struct CurriculumPlacementRow(CurriculumContentKind Kind, long ContentId, int ViewTopicId, int ViewBoardId,
        int MasterTopicId, CurriculumPlacementSource Source, int SourceBoardId);

    /// <summary>What a sync rebuilds: everything, or the rows of these GAMA topics and of this content.</summary>
    public sealed record CurriculumPlacementScope(bool All, IReadOnlyCollection<int> Masters, IReadOnlyCollection<(CurriculumContentKind Kind, long Id)> Contents)
    {
        public static readonly CurriculumPlacementScope Everything = new(true, [], []);

        public bool IsEmpty => !All && Masters.Count == 0 && Contents.Count == 0;
    }

    /// <summary>The tables a sync reads (the placements tracked, so the rows it drops can be removed).</summary>
    public sealed record CurriculumPlacementSources(
        IQueryable<CurriculumTopicLink> Links,
        IQueryable<CurriculumTopic> Topics,
        IQueryable<CurriculumSyllabus> Syllabi,
        IQueryable<CurriculumQualification> Qualifications,
        IQueryable<CurriculumContentTopic> ContentTopics,
        IQueryable<CurriculumContentPlacement> Placements);

    /// <summary>
    /// The linked lists' rows (<c>CurriculumContentPlacements</c>) worked out from the exact topic links and the content's
    /// topics, the same rules as <see cref="CurriculumLinkRules.Resolve"/> (one hop through GAMA, exact links only), stored
    /// so a list reads them instead of working them out per request (until 2026-12-04 it did, and a big board's list took
    /// over a minute). For each GAMA topic M and the topics exactly linked to it:
    /// <list type="bullet">
    /// <item>content on M is in each linked topic's list (<see cref="CurriculumPlacementSource.Master"/>);</item>
    /// <item>content on a linked topic Y is in M's list, and in the list of each other linked topic of another board than
    /// Y's (<see cref="CurriculumPlacementSource.OtherBoard"/>).</item>
    /// </list>
    /// Which of them a list shows (the tab's scope) and in what order is decided when it is read. Written by the save hook
    /// for the links and content a save changed, and by a daily job for everything (it repairs anything a write outside the
    /// context missed).
    /// </summary>
    public static class CurriculumPlacementSync
    {
        /// <summary>The content kinds lists link (exam questions are never listed by board).</summary>
        public static readonly IReadOnlyList<CurriculumContentKind> Kinds = [CurriculumContentKind.PastPaper, CurriculumContentKind.Tutorial, CurriculumContentKind.Exam];

        /// <summary>The rows of these links and content topics.</summary>
        /// <param name="exactLinks">The exact links (GAMA topic, linked topic).</param>
        /// <param name="topicBoards">The board of every topic in <paramref name="exactLinks"/>.</param>
        /// <param name="contentTopics">The content tagged with those topics.</param>
        public static HashSet<CurriculumPlacementRow> Build(IEnumerable<(int Master, int Topic)> exactLinks, IReadOnlyDictionary<int, int> topicBoards,
            IEnumerable<(CurriculumContentKind Kind, long ContentId, int TopicId)> contentTopics)
        {
            ArgumentNullException.ThrowIfNull(exactLinks);
            ArgumentNullException.ThrowIfNull(topicBoards);
            ArgumentNullException.ThrowIfNull(contentTopics);

            var linked = exactLinks.Where(t => topicBoards.ContainsKey(t.Master) && topicBoards.ContainsKey(t.Topic))
                .GroupBy(t => t.Master).ToDictionary(t => t.Key, t => t.Select(l => l.Topic).Distinct().ToList());
            Dictionary<int, List<int>> mastersOf = [];
            foreach (var (master, topics) in linked)
            {
                foreach (var topic in topics)
                {
                    if (!mastersOf.TryGetValue(topic, out var list))
                    {
                        mastersOf[topic] = list = [];
                    }

                    list.Add(master);
                }
            }

            HashSet<CurriculumPlacementRow> rows = [];
            foreach (var (kind, contentId, topicId) in contentTopics)
            {
                // Content on a GAMA topic: in each linked topic's list.
                if (linked.TryGetValue(topicId, out var views))
                {
                    var masterBoard = topicBoards[topicId];
                    foreach (var view in views.Where(t => topicBoards[t] != masterBoard))
                    {
                        _ = rows.Add(new(kind, contentId, view, topicBoards[view], topicId, CurriculumPlacementSource.Master, masterBoard));
                    }
                }

                // Content on a linked topic: in its GAMA topic's list and in the other boards' linked topics' lists.
                if (!mastersOf.TryGetValue(topicId, out var masters))
                {
                    continue;
                }

                var board = topicBoards[topicId];
                foreach (var master in masters)
                {
                    var masterBoard = topicBoards[master];
                    if (masterBoard != board)
                    {
                        _ = rows.Add(new(kind, contentId, master, masterBoard, master, CurriculumPlacementSource.OtherBoard, board));
                    }

                    foreach (var view in linked[master].Where(t => t != topicId && topicBoards[t] != board))
                    {
                        _ = rows.Add(new(kind, contentId, view, topicBoards[view], master, CurriculumPlacementSource.OtherBoard, board));
                    }
                }
            }

            return rows;
        }

        /// <summary>The rows to add and the stored rows to remove so the scope's rows are what the links and content topics
        /// give; reads only what the scope touches.</summary>
        public static (List<CurriculumContentPlacement> Add, List<CurriculumContentPlacement> Remove) Diff(CurriculumPlacementSources sources, CurriculumPlacementScope scope)
        {
            ArgumentNullException.ThrowIfNull(sources);
            ArgumentNullException.ThrowIfNull(scope);
            if (scope.IsEmpty)
            {
                return ([], []);
            }

            var exact = sources.Links.Where(t => t.Kind == CurriculumLinkKind.Exact);
            var kinds = Kinds.ToList();
            var byKind = scope.Contents.Where(t => kinds.Contains(t.Kind)).GroupBy(t => t.Kind).ToDictionary(t => t.Key, t => t.Select(c => c.Id).Distinct().ToList());

            // The GAMA topics whose rows change: those named, and those the content's topics reach.
            HashSet<int> masters = [.. scope.Masters];
            if (!scope.All && byKind.Count > 0)
            {
                List<int> tagged = [];
                foreach (var (kind, ids) in byKind)
                {
                    tagged.AddRange(sources.ContentTopics.Where(t => t.ContentKind == kind && ids.Contains(t.ContentId)).Select(t => t.TopicId).ToList());
                }

                tagged = [.. tagged.Distinct()];
                masters.UnionWith(exact.Where(t => tagged.Contains(t.TopicId) || tagged.Contains(t.MasterTopicId)).Select(t => t.MasterTopicId).ToList());
            }

            var masterIds = masters.ToList();
            var links = (scope.All ? exact : exact.Where(t => masterIds.Contains(t.MasterTopicId)))
                .Select(t => new { t.MasterTopicId, t.TopicId }).ToList();
            List<int> topicIds = [.. links.Select(t => t.MasterTopicId).Concat(links.Select(t => t.TopicId)).Distinct()];
            var boards = (from t in sources.Topics
                          join s in sources.Syllabi on t.SyllabusId equals s.Id
                          join q in sources.Qualifications on s.QualificationId equals q.Id
                          where topicIds.Contains(t.Id)
                          select new { t.Id, q.BoardId }).AsEnumerable().ToDictionary(t => t.Id, t => t.BoardId);
            var contentTopics = sources.ContentTopics.Where(t => kinds.Contains(t.ContentKind) && topicIds.Contains(t.TopicId))
                .Select(t => new { t.ContentKind, t.ContentId, t.TopicId }).ToList();

            var wanted = Build(links.Select(t => (t.MasterTopicId, t.TopicId)), boards, contentTopics.Select(t => (t.ContentKind, t.ContentId, t.TopicId)));
            bool InScope(CurriculumContentKind kind, long contentId, int master) =>
                scope.All || scope.Masters.Contains(master) || (byKind.TryGetValue(kind, out var ids) && ids.Contains(contentId));
            _ = wanted.RemoveWhere(t => !InScope(t.Kind, t.ContentId, t.MasterTopicId));

            // The stored rows of the scope.
            List<CurriculumContentPlacement> stored = [];
            if (scope.All)
            {
                stored.AddRange(sources.Placements.ToList());
            }
            else
            {
                List<int> named = [.. scope.Masters.Distinct()];
                if (named.Count > 0)
                {
                    stored.AddRange(sources.Placements.Where(t => named.Contains(t.MasterTopicId)).ToList());
                }

                foreach (var (kind, ids) in byKind)
                {
                    stored.AddRange(sources.Placements.Where(t => t.ContentKind == kind && ids.Contains(t.ContentId)).ToList());
                }

                stored = [.. stored.DistinctBy(t => t.Id)];
            }

            // A stored row that is wanted stays (and is wanted no more: a stored duplicate of it is removed).
            List<CurriculumContentPlacement> remove = [.. stored.Where(row => !wanted.Remove(new(row.ContentKind, row.ContentId, row.ViewTopicId, row.ViewBoardId,
                row.MasterTopicId, row.Source, row.SourceBoardId)))];

            var add = wanted.Select(t => new CurriculumContentPlacement
            {
                ContentKind = t.Kind,
                ContentId = t.ContentId,
                ViewTopicId = t.ViewTopicId,
                ViewBoardId = t.ViewBoardId,
                MasterTopicId = t.MasterTopicId,
                Source = t.Source,
                SourceBoardId = t.SourceBoardId,
            }).ToList();
            return (add, remove);
        }
    }
}
