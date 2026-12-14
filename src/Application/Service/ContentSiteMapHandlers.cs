namespace GamaEdtech.Application.Service
{
    using System.Diagnostics.CodeAnalysis;
    using System.Linq;

    using GamaEdtech.Application.Interface;
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.SiteMap;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Enumeration;

    /// <summary>
    /// The sitemap's past papers, exams and tutorials, from this backend's copy (since 2026-11-23; until then the website served
    /// gama-api's own sitemap files for them, which never list what is made here). Each URL is the page's canonical one,
    /// <c>/{type}/{id}/{title_url}</c>, with gama-api's <c>title_url</c> (<see cref="PastPaperOutput.TitleUrl"/>), so it never
    /// redirects. See docs/architecture/cross-cutting-concerns.md, "Sitemap".
    /// </summary>
    public abstract class ContentSiteMapHandler : ISiteMapHandler
    {
        public abstract ItemType ItemType { get; }

        public abstract IQueryable<SiteMapItemDto> GetSiteMapData([NotNull] IUnitOfWork uow);

        public string? Slug(string? path2)
        {
            var slug = PastPaperOutput.TitleUrl(path2);
            return slug.Length == 0 ? null : Uri.EscapeDataString(slug);
        }
    }

    /// <summary>Published papers.</summary>
    public sealed class PastPaperSiteMapHandler : ContentSiteMapHandler
    {
        public override ItemType ItemType => ItemType.Paper;

        public override IQueryable<SiteMapItemDto> GetSiteMapData([NotNull] IUnitOfWork uow) => uow.GetRepository<PastPaper>()
            .GetManyQueryable(t => t.Status == PastPaperStatus.Confirmed && !t.IsDeleted)
            .Select(t => new SiteMapItemDto { Id = t.Id, Path1 = t.Id.ToString(), Path2 = t.Title, LastModifyDate = t.LastModifyDate ?? t.CreationDate });
    }

    /// <summary>Public exams: confirmed (1), cloned (5) or published by their teacher (7), not deleted.</summary>
    public sealed class ExamSiteMapHandler : ContentSiteMapHandler
    {
        public override ItemType ItemType => ItemType.Exam;

        public override IQueryable<SiteMapItemDto> GetSiteMapData([NotNull] IUnitOfWork uow) => uow.GetRepository<Exam>()
            .GetManyQueryable(t => (t.Status == 1 || t.Status == 5 || t.Status == 7) && !t.IsDeleted)
            .Select(t => new SiteMapItemDto { Id = t.Id, Path1 = t.Id.ToString(), Path2 = t.Title, LastModifyDate = t.LastModifyDate ?? t.CreationDate });
    }

    /// <summary>Confirmed tutorials.</summary>
    public sealed class TutorialSiteMapHandler : ContentSiteMapHandler
    {
        public override ItemType ItemType => ItemType.Tutorial;

        public override IQueryable<SiteMapItemDto> GetSiteMapData([NotNull] IUnitOfWork uow) => uow.GetRepository<Tutorial>()
            .GetManyQueryable(t => t.Status == TutorialStatus.Confirmed)
            .Select(t => new SiteMapItemDto { Id = t.Id, Path1 = t.Id.ToString(), Path2 = t.Title, LastModifyDate = t.LastModifyDate ?? t.CreationDate });
    }

    /// <summary>
    /// The curriculum model's landing pages (<c>/boards/{board}/{level}/{subject}</c>). Ids are offset per level of the page so each URL has its own.
    /// </summary>
    public sealed class CurriculumSiteMapHandler : ISiteMapHandler
    {
        private const string Separator = "/";
        private const long LevelOffset = 1_000_000;
        private const long SubjectOffset = 2_000_000;

        public ItemType ItemType => ItemType.Board;

        public IQueryable<SiteMapItemDto> GetSiteMapData([NotNull] IUnitOfWork uow)
        {
            var boards = uow.GetRepository<Domain.Entity.Curriculum.CurriculumBoard, int>().GetManyQueryable(t => t.IsEnabled);
            var levels = uow.GetRepository<Domain.Entity.Curriculum.CurriculumQualification, int>().GetManyQueryable();
            var subjects = uow.GetRepository<Domain.Entity.Curriculum.CurriculumSyllabus, int>().GetManyQueryable();
            var boardPages = boards.Select(t => new SiteMapItemDto { Id = t.Id, Path1 = t.Slug, LastModifyDate = t.LastModifyDate ?? t.CreationDate });
            var levelPages = from l in levels
                             join b in boards on l.BoardId equals b.Id
                             select new SiteMapItemDto { Id = LevelOffset + l.Id, Path1 = b.Slug + Separator + l.Slug, LastModifyDate = l.LastModifyDate ?? l.CreationDate };
            var subjectPages = from s in subjects
                               join l in levels on s.QualificationId equals l.Id
                               join b in boards on l.BoardId equals b.Id
                               select new SiteMapItemDto { Id = SubjectOffset + s.Id, Path1 = b.Slug + Separator + l.Slug + Separator + s.Slug, LastModifyDate = s.LastModifyDate ?? s.CreationDate };
            return boardPages.Concat(levelPages).Concat(subjectPages);
        }

        /// <summary>The path is already the slugs; nothing is added.</summary>
        public string? Slug(string? path2) => null;
    }

    /// <summary>
    /// The search's lists (since 2026-12-04): <c>/search/{type}/{board}/{level}/{subject}</c> for past papers, study materials,
    /// exams and tutorials, and for past papers of one subject <c>/{year}</c> and <c>/{year}-{session}</c>
    /// (<c>/search/past-papers/cambridge/igcse/0625-physics/2024-may-june</c>), each only when it has content of its own. The
    /// website's URLs are these (its utils/searchPath.ts); a session's name is <see cref="SearchSessionSlugs"/>. Ids are
    /// offset per type and kind of page so each URL has its own. Past papers' segment is <c>past-papers</c> since 2026-12-14
    /// (it was <c>paper</c>; the website redirects the old URLs with a 301).
    /// </summary>
    public sealed class SearchSiteMapHandler : ISiteMapHandler
    {
        private const string Separator = "/";
        private const string PastPapersSegment = "past-papers";
        private const long TypeOffset = 1_000_000_000_000_000;
        private const long PageOffset = 100_000_000_000_000;
        private const long EntityOffset = 1_000_000;

        public ItemType ItemType => ItemType.Search;

        public IQueryable<SiteMapItemDto> GetSiteMapData([NotNull] IUnitOfWork uow)
        {
            var papers = uow.GetRepository<PastPaper>().GetManyQueryable(t => t.Status == PastPaperStatus.Confirmed && !t.IsDeleted && t.CurriculumSyllabusId != null);
            var exams = uow.GetRepository<Exam>().GetManyQueryable(t => (t.Status == 1 || t.Status == 5 || t.Status == 7) && !t.IsDeleted && t.CurriculumSyllabusId != null);
            var tutorials = uow.GetRepository<Tutorial>().GetManyQueryable(t => t.Status == TutorialStatus.Confirmed && t.CurriculumSyllabusId != null);

            var pages = Lists(uow, 1, PastPapersSegment, papers.Where(t => t.IsPaper).Select(t => new Content { SubjectId = t.CurriculumSyllabusId!.Value, Date = t.LastModifyDate ?? t.CreationDate }))
                .Concat(Lists(uow, 2, "study-materials", papers.Where(t => !t.IsPaper).Select(t => new Content { SubjectId = t.CurriculumSyllabusId!.Value, Date = t.LastModifyDate ?? t.CreationDate })))
                .Concat(Lists(uow, 3, "exam", exams.Select(t => new Content { SubjectId = t.CurriculumSyllabusId!.Value, Date = t.LastModifyDate ?? t.CreationDate })))
                .Concat(Lists(uow, 4, "tutorial", tutorials.Select(t => new Content { SubjectId = t.CurriculumSyllabusId!.Value, Date = t.LastModifyDate ?? t.CreationDate })));

            // A subject's papers by year, and by year and session.
            var dated = from p in papers.Where(t => t.IsPaper && t.EduYear > 1900)
                        join s in Subjects(uow) on p.CurriculumSyllabusId equals s.SubjectId
                        select new { s.SubjectId, s.Path, Year = p.EduYear!.Value, p.EduMonth, Date = p.LastModifyDate ?? p.CreationDate };
            var years = dated.GroupBy(t => new { t.SubjectId, t.Path, t.Year }).Select(g => new SiteMapItemDto
            {
                Id = TypeOffset + (4 * PageOffset) + (g.Key.SubjectId * EntityOffset) + ((long)g.Key.Year * 100),
                Path1 = PastPapersSegment + Separator + g.Key.Path,
                Path2 = g.Key.Year.ToString(),
                LastModifyDate = g.Max(t => t.Date),
            });
            var sessions = dated.Where(t => t.EduMonth >= 1 && t.EduMonth <= 12).GroupBy(t => new { t.SubjectId, t.Path, t.Year, Month = t.EduMonth!.Value }).Select(g => new SiteMapItemDto
            {
                Id = TypeOffset + (5 * PageOffset) + (g.Key.SubjectId * EntityOffset) + ((long)g.Key.Year * 100) + g.Key.Month,
                Path1 = PastPapersSegment + Separator + g.Key.Path,
                Path2 = g.Key.Year.ToString() + "-" + g.Key.Month.ToString(),
                LastModifyDate = g.Max(t => t.Date),
            });

            return pages.Concat(years).Concat(sessions);
        }

        /// <summary>The year's segment: <c>2024</c>, or with its session <c>2024-may-june</c> (Path2 is <c>2024-6</c>).</summary>
        public string? Slug(string? path2)
        {
            if (string.IsNullOrEmpty(path2))
            {
                return null;
            }

            var parts = path2.Split('-');
            return parts.Length == 2 && byte.TryParse(parts[1], out var month) && SearchSessionSlugs.Of(month) is { } session ? $"{parts[0]}-{session}" : parts[0];
        }

        // One type's board, level and subject lists, each with content of its own. Every part of the union sets the same members
        // (Path2 too): a set operation takes the first part's shape, and a member it leaves out comes back empty from all parts.
        private static IQueryable<SiteMapItemDto> Lists(IUnitOfWork uow, long type, string segment, IQueryable<Content> content)
        {
            var placed = from c in content
                         join s in Subjects(uow) on c.SubjectId equals s.SubjectId
                         select new { s.BoardId, s.BoardSlug, s.LevelId, s.LevelSlug, s.SubjectId, s.Path, c.Date };
            var boards = placed.GroupBy(t => new { t.BoardId, t.BoardSlug }).Select(g => new SiteMapItemDto
            {
                Id = (type * TypeOffset) + PageOffset + (g.Key.BoardId * EntityOffset),
                Path1 = segment + Separator + g.Key.BoardSlug,
                Path2 = null,
                LastModifyDate = g.Max(t => t.Date),
            });
            var levels = placed.GroupBy(t => new { t.LevelId, t.BoardSlug, t.LevelSlug }).Select(g => new SiteMapItemDto
            {
                Id = (type * TypeOffset) + (2 * PageOffset) + (g.Key.LevelId * EntityOffset),
                Path1 = segment + Separator + g.Key.BoardSlug + Separator + g.Key.LevelSlug,
                Path2 = null,
                LastModifyDate = g.Max(t => t.Date),
            });
            var subjects = placed.GroupBy(t => new { t.SubjectId, t.Path }).Select(g => new SiteMapItemDto
            {
                Id = (type * TypeOffset) + (3 * PageOffset) + (g.Key.SubjectId * EntityOffset),
                Path1 = segment + Separator + g.Key.Path,
                Path2 = null,
                LastModifyDate = g.Max(t => t.Date),
            });
            return boards.Concat(levels).Concat(subjects);
        }

        // Every subject of an enabled board, with its board's, level's and its own slugs.
        private static IQueryable<Subject> Subjects(IUnitOfWork uow) =>
            from s in uow.GetRepository<Domain.Entity.Curriculum.CurriculumSyllabus, int>().GetManyQueryable()
            join l in uow.GetRepository<Domain.Entity.Curriculum.CurriculumQualification, int>().GetManyQueryable() on s.QualificationId equals l.Id
            join b in uow.GetRepository<Domain.Entity.Curriculum.CurriculumBoard, int>().GetManyQueryable(t => t.IsEnabled) on l.BoardId equals b.Id
            select new Subject { BoardId = b.Id, BoardSlug = b.Slug, LevelId = l.Id, LevelSlug = l.Slug, SubjectId = s.Id, Path = b.Slug + Separator + l.Slug + Separator + s.Slug };

        // Member-initialized (not positional), so EF can compose queries on them.
        private sealed class Content
        {
            public int SubjectId { get; init; }
            public DateTimeOffset Date { get; init; }
        }

        private sealed class Subject
        {
            public int BoardId { get; init; }
            public string? BoardSlug { get; init; }
            public int LevelId { get; init; }
            public string? LevelSlug { get; init; }
            public int SubjectId { get; init; }
            public string? Path { get; init; }
        }
    }

    /// <summary>
    /// A paper session's URL name by the month papers store (<c>EduMonth</c>): the words people search with ("may june 2024").
    /// The website's search URLs use the same names (utils/searchPath.ts, <c>SEARCH_SESSION_SLUGS</c>): change both together.
    /// </summary>
    public static class SearchSessionSlugs
    {
        private static readonly string[] Names = ["january", "february", "feb-march", "april", "may", "may-june", "july", "august", "september", "october", "oct-nov", "december"];

        public static string? Of(byte month) => month is >= 1 and <= 12 ? Names[month - 1] : null;
    }
}
