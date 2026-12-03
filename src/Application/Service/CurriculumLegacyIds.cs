namespace GamaEdtech.Application.Service
{
    using System.Globalization;

    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;

    /// <summary>
    /// The API edge for answers: content is kept by its curriculum keys, and the API still speaks the old lookup ids (the
    /// curriculum rows' <c>LegacyId</c>), so an answer turns each row's keys into those ids here, in one read per list. A key
    /// whose curriculum row has no old id (made here, never mirrored) gives none. See docs/architecture/legacy-migration.md.
    /// </summary>
    internal static class CurriculumLegacyIds
    {
        /// <summary>A content row's place as the API prints it: board, grade, subject, paper type (a paper or a resource type),
        /// variant, exam type, and its topics joined by "+" in their saved order (null when none).</summary>
        internal sealed record Place(int? Board, int? Grade, int? Subject, int? PaperType, int? Variant, int? ExamType, string? Topics)
        {
            public static readonly Place None = new(null, null, null, null, null, null, null);
        }

        internal static async Task<Dictionary<long, Place>> PapersAsync(IUnitOfWork uow, IReadOnlyCollection<PastPaper> papers)
        {
            var maps = await Maps.LoadAsync(uow, papers.Select(t => t.CurriculumBoardId), papers.Select(t => t.CurriculumQualificationId), papers.Select(t => t.CurriculumSyllabusId),
                papers.Select(t => t.CurriculumPaperId), papers.Select(t => t.CurriculumResourceTypeId), papers.Select(t => t.CurriculumVariantOptionId), []);
            var topics = await TopicsAsync(uow, CurriculumContentKind.PastPaper, papers.Select(t => t.Id));
            return papers.DistinctBy(t => t.Id).ToDictionary(t => t.Id, t => new Place(maps.Board(t.CurriculumBoardId), maps.Level(t.CurriculumQualificationId),
                maps.Syllabus(t.CurriculumSyllabusId), maps.Paper(t.CurriculumPaperId) ?? maps.Resource(t.CurriculumResourceTypeId), maps.Variant(t.CurriculumVariantOptionId),
                null, topics.GetValueOrDefault(t.Id)));
        }

        internal static async Task<Dictionary<long, Place>> TutorialsAsync(IUnitOfWork uow, IReadOnlyCollection<Tutorial> tutorials)
        {
            var maps = await Maps.LoadAsync(uow, tutorials.Select(t => t.CurriculumBoardId), tutorials.Select(t => t.CurriculumQualificationId),
                tutorials.Select(t => t.CurriculumSyllabusId), [], [], [], []);
            var topics = await TopicsAsync(uow, CurriculumContentKind.Tutorial, tutorials.Select(t => t.Id));
            return tutorials.DistinctBy(t => t.Id).ToDictionary(t => t.Id, t => new Place(maps.Board(t.CurriculumBoardId), maps.Level(t.CurriculumQualificationId),
                maps.Syllabus(t.CurriculumSyllabusId), null, null, null, topics.GetValueOrDefault(t.Id)));
        }

        internal static async Task<Dictionary<long, Place>> ExamsAsync(IUnitOfWork uow, IReadOnlyCollection<Exam> exams)
        {
            var maps = await Maps.LoadAsync(uow, exams.Select(t => t.CurriculumBoardId), exams.Select(t => t.CurriculumQualificationId), exams.Select(t => t.CurriculumSyllabusId),
                [], [], [], exams.Select(t => t.CurriculumExamTypeId));
            var topics = await TopicsAsync(uow, CurriculumContentKind.Exam, exams.Select(t => t.Id));
            return exams.DistinctBy(t => t.Id).ToDictionary(t => t.Id, t => new Place(maps.Board(t.CurriculumBoardId), maps.Level(t.CurriculumQualificationId),
                maps.Syllabus(t.CurriculumSyllabusId), null, null, maps.ExamType(t.CurriculumExamTypeId), topics.GetValueOrDefault(t.Id)));
        }

        internal static async Task<Dictionary<long, Place>> QuestionsAsync(IUnitOfWork uow, IReadOnlyCollection<ExamQuestion> questions)
        {
            var maps = await Maps.LoadAsync(uow, questions.Select(t => t.CurriculumBoardId), questions.Select(t => t.CurriculumQualificationId),
                questions.Select(t => t.CurriculumSyllabusId), [], [], [], []);
            var topics = await TopicsAsync(uow, CurriculumContentKind.ExamQuestion, questions.Select(t => t.Id));
            return questions.DistinctBy(t => t.Id).ToDictionary(t => t.Id, t => new Place(maps.Board(t.CurriculumBoardId), maps.Level(t.CurriculumQualificationId),
                maps.Syllabus(t.CurriculumSyllabusId), null, null, null, topics.GetValueOrDefault(t.Id)));
        }

        /// <summary>Each extra file's type as its old id, by the file's curriculum document type.</summary>
        internal static async Task<Dictionary<int, int>> DocumentTypesAsync(IUnitOfWork uow, IEnumerable<int?> documentTypeIds)
        {
            List<int> ids = [.. documentTypeIds.OfType<int>().Distinct()];
            return ids.Count == 0 ? [] : await uow.GetRepository<CurriculumDocumentType, int>().GetManyQueryable(t => ids.Contains(t.Id) && t.LegacyId != null)
                .ToDictionaryAsync(t => t.Id, t => t.LegacyId!.Value);
        }

        /// <summary>Each content row's topics as old ids joined by "+", in their saved order.</summary>
        internal static async Task<Dictionary<long, string>> TopicsAsync(IUnitOfWork uow, CurriculumContentKind kind, IEnumerable<long> contentIds)
        {
            List<long> ids = [.. contentIds.Distinct()];
            if (ids.Count == 0)
            {
                return [];
            }

            var rows = await (from c in uow.GetRepository<CurriculumContentTopic>().GetManyQueryable(t => t.ContentKind == kind && ids.Contains(t.ContentId))
                              join t in uow.GetRepository<CurriculumTopic, int>().GetManyQueryable(t => t.LegacyId != null) on c.TopicId equals t.Id
                              select new { c.ContentId, c.Position, c.Id, LegacyId = t.LegacyId!.Value }).ToListAsync();
            return rows.GroupBy(t => t.ContentId).ToDictionary(t => t.Key,
                t => string.Join('+', t.OrderBy(r => r.Position).ThenBy(r => r.Id).Select(r => r.LegacyId.ToString(CultureInfo.InvariantCulture))));
        }

        /// <summary>The old ids of the curriculum rows a list's keys point at, read once.</summary>
        internal sealed class Maps
        {
            private Dictionary<int, int> boards = [];
            private Dictionary<int, int> levels = [];
            private Dictionary<int, int> syllabi = [];
            private Dictionary<int, int> papers = [];
            private Dictionary<int, int> resources = [];
            private Dictionary<int, int> variants = [];
            private Dictionary<int, int> examTypes = [];

            public static async Task<Maps> LoadAsync(IUnitOfWork uow, IEnumerable<int?> boards, IEnumerable<int?> levels, IEnumerable<int?> syllabi, IEnumerable<int?> papers,
                IEnumerable<int?> resources, IEnumerable<int?> variants, IEnumerable<int?> examTypes) => new()
                {
                    boards = await LegacyAsync<CurriculumBoard>(uow, boards, t => new(t.Id, t.LegacyId)),
                    levels = await LegacyAsync<CurriculumQualification>(uow, levels, t => new(t.Id, t.LegacyId)),
                    syllabi = await LegacyAsync<CurriculumSyllabus>(uow, syllabi, t => new(t.Id, t.LegacyId)),
                    papers = await LegacyAsync<CurriculumPaper>(uow, papers, t => new(t.Id, t.LegacyId)),
                    resources = await LegacyAsync<CurriculumResourceType>(uow, resources, t => new(t.Id, t.LegacyId)),
                    variants = await LegacyAsync<CurriculumVariantOption>(uow, variants, t => new(t.Id, t.LegacyId)),
                    examTypes = await LegacyAsync<CurriculumExamType>(uow, examTypes, t => new(t.Id, t.LegacyId)),
                };

            public int? Board(int? id) => Find(boards, id);

            public int? Level(int? id) => Find(levels, id);

            public int? Syllabus(int? id) => Find(syllabi, id);

            public int? Paper(int? id) => Find(papers, id);

            public int? Resource(int? id) => Find(resources, id);

            public int? Variant(int? id) => Find(variants, id);

            public int? ExamType(int? id) => Find(examTypes, id);

            private static int? Find(Dictionary<int, int> map, int? id) => id is int key && map.TryGetValue(key, out var legacy) ? legacy : null;

            private static async Task<Dictionary<int, int>> LegacyAsync<T>(IUnitOfWork uow, IEnumerable<int?> keys, System.Linq.Expressions.Expression<Func<T, Row>> row)
                where T : class, Common.DataAccess.Entities.IEntity<T, int>
            {
                List<int> ids = [.. keys.OfType<int>().Distinct()];
                return ids.Count == 0 ? [] : (await uow.GetRepository<T, int>().GetManyQueryable(t => ids.Contains(t.Id)).Select(row).ToListAsync())
                    .Where(t => t.LegacyId != null).ToDictionary(t => t.Id, t => t.LegacyId!.Value);
            }
        }

        private sealed record Row(int Id, int? LegacyId);
    }
}
