namespace GamaEdtech.Infrastructure.EntityFramework.Context
{
    using System.Globalization;

    using GamaEdtech.Domain.Entity;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;
    using Microsoft.EntityFrameworkCore.ChangeTracking;

    /// <summary>
    /// Writes content's curriculum keys on save, from what the API gave (old lookup ids, the content's <c>PlaceInput</c>,
    /// <c>TopicsInput</c> and an extra file's <c>TypeInput</c>; not stored): a past paper's board, level, syllabus, paper or
    /// resource type, variant and session; a tutorial's, exam's and exam question's board, level and syllabus (and an exam's
    /// type); an extra file's document type; and each one's topics (<c>CurriculumContentTopics</c>). Every write path goes
    /// through the context (admin, teachers, the MCP import, the bots), so this is the one place old ids become curriculum rows
    /// on the way in. An id the curriculum doesn't have gives no key (null), with one exception: a paper type the board has (on
    /// another of its syllabuses) but the paper's syllabus doesn't yet is added to that syllabus, so the paper keeps its type.
    /// Until 2026-12-03 this read the old <c>Core*</c> columns instead. See docs/business/curriculum.md, "Content keys".
    /// </summary>
    internal static class CurriculumKeys
    {
        /// <summary>A content row whose topics are written again once it has its id.</summary>
        internal sealed record PendingTopics(CurriculumContentKind Kind, object Entity, Func<object, long> Id, string? TopicIds);

        /// <summary>A paper whose syllabus gets its paper type in this save: its key is set once the new row has its id.</summary>
        internal sealed record PendingPaper(PastPaper Paper, CurriculumPaper Row);

        /// <summary>What is written after the save: topics, and papers' keys to paper types added in it.</summary>
        internal sealed record Pending(List<PendingTopics> Topics, List<PendingPaper> Papers);

        /// <summary>Sets the keys of the content being saved; answers what is written after the save.</summary>
        internal static Pending Prepare(DbContext context)
        {
            List<PendingTopics> topics = [];
            List<PendingPaper> papers = [];
            // A row given only an input (no stored field changed) is still Unchanged: it is placed too.
            var entries = context.ChangeTracker.Entries().Where(t => t.State is EntityState.Added or EntityState.Modified || (t.State == EntityState.Unchanged && HasInput(t.Entity))).ToList();
            if (entries.Count == 0)
            {
                return new(topics, papers);
            }

            Maps? maps = null;
            Maps Load() => maps ??= new(context);
            foreach (var entry in entries)
            {
                switch (entry.Entity)
                {
                    case PastPaper paper:
                        if (paper.PlaceInput is { } place)
                        {
                            var map = Load();
                            paper.CurriculumBoardId = map.Board(place.Board);
                            paper.CurriculumQualificationId = map.Level(place.Grade);
                            paper.CurriculumSyllabusId = map.Syllabus(place.Subject);
                            paper.CurriculumPaperId = map.Paper(paper.CurriculumSyllabusId, place.PaperType);
                            paper.CurriculumResourceTypeId = paper.CurriculumPaperId is null ? map.ResourceType(place.PaperType) : null;
                            if (paper.CurriculumPaperId is null && paper.CurriculumResourceTypeId is null && map.AddPaper(paper.CurriculumSyllabusId, place.PaperType) is { } row)
                            {
                                papers.Add(new(paper, row));
                            }

                            paper.CurriculumVariantOptionId = map.Variant(paper.CurriculumBoardId, place.Variant);
                        }

                        if (paper.PlaceInput is not null || Changed(entry, nameof(PastPaper.EduMonth)))
                        {
                            paper.CurriculumSeriesTypeId = Load().Series(paper.CurriculumQualificationId, paper.EduMonth);
                        }

                        AddTopics(CurriculumContentKind.PastPaper, paper, paper.TopicsInput, t => ((PastPaper)t).Id, topics);
                        paper.PlaceInput = null;
                        break;
                    case Tutorial tutorial:
                        if (tutorial.PlaceInput is { } tutorialPlace)
                        {
                            var map = Load();
                            tutorial.CurriculumBoardId = map.Board(tutorialPlace.Board);
                            tutorial.CurriculumQualificationId = map.Level(tutorialPlace.Grade);
                            tutorial.CurriculumSyllabusId = map.Syllabus(tutorialPlace.Subject);
                            tutorial.PlaceInput = null;
                        }

                        AddTopics(CurriculumContentKind.Tutorial, tutorial, tutorial.TopicsInput, t => ((Tutorial)t).Id, topics);
                        break;
                    case Exam exam:
                        if (exam.PlaceInput is { } examPlace)
                        {
                            var map = Load();
                            exam.CurriculumBoardId = map.Board(examPlace.Board);
                            exam.CurriculumQualificationId = map.Level(examPlace.Grade);
                            exam.CurriculumSyllabusId = map.Syllabus(examPlace.Subject);
                            exam.CurriculumExamTypeId = map.ExamType(examPlace.ExamType);
                            exam.PlaceInput = null;
                        }

                        AddTopics(CurriculumContentKind.Exam, exam, exam.TopicsInput, t => ((Exam)t).Id, topics);
                        break;
                    case ExamQuestion question:
                        if (question.PlaceInput is { } questionPlace)
                        {
                            var map = Load();
                            question.CurriculumBoardId = map.Board(questionPlace.Board);
                            question.CurriculumQualificationId = map.Level(questionPlace.Grade);
                            question.CurriculumSyllabusId = map.Syllabus(questionPlace.Subject);
                            question.PlaceInput = null;
                        }

                        AddTopics(CurriculumContentKind.ExamQuestion, question, question.TopicsInput, t => ((ExamQuestion)t).Id, topics);
                        break;
                    case PastPaperFile file when file.TypeInput is { } type:
                        file.CurriculumDocumentTypeId = Load().DocumentType(type.Type);
                        file.TypeInput = null;
                        break;
                    default:
                        break;
                }
            }

            return new(topics, papers);
        }

        /// <summary>Sets the keys of papers to the paper types added in the save (they have their ids now); true when there is
        /// anything to save.</summary>
        internal static bool WritePapers(List<PendingPaper> pending)
        {
            foreach (var (paper, row) in pending)
            {
                paper.CurriculumPaperId = row.Id;
            }

            return pending.Count > 0;
        }

        /// <summary>Writes the topics of the saved rows (they have their ids now); true when there is anything to save.</summary>
        internal static bool WriteTopics(DbContext context, List<PendingTopics> pending)
        {
            if (pending.Count == 0)
            {
                return false;
            }

            var keys = pending.SelectMany(t => Ids(t.TopicIds)).Distinct().ToList();
            var topics = context.Set<CurriculumTopic>().AsNoTracking().Where(t => t.LegacyId != null && keys.Contains(t.LegacyId.Value))
                .Select(t => new { t.Id, t.LegacyId }).AsEnumerable().GroupBy(t => t.LegacyId!.Value).ToDictionary(t => t.Key, t => t.First().Id);
            var set = context.Set<CurriculumContentTopic>();
            foreach (var group in pending.GroupBy(t => t.Kind))
            {
                var kind = group.Key;
                List<long> ids = [.. group.Select(t => t.Id(t.Entity))];
                set.RemoveRange(set.Where(t => t.ContentKind == kind && ids.Contains(t.ContentId)).ToList());
                foreach (var row in group)
                {
                    var id = row.Id(row.Entity);
                    var position = 0;
                    foreach (var topic in Ids(row.TopicIds).Select(t => topics.TryGetValue(t, out var topic) ? topic : 0).Where(t => t > 0).Distinct())
                    {
                        _ = set.Add(new() { ContentKind = kind, ContentId = id, TopicId = topic, Position = ++position });
                    }
                }
            }

            return true;
        }

        /// <summary>The lookup topic ids of a "+"-joined field (commas too, as some old rows have); anything else is skipped.</summary>
        internal static IEnumerable<int> Ids(string? topicIds) => (topicIds ?? string.Empty)
            .Split(['+', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0)
            .Where(t => t > 0);

        private static bool HasInput(object entity) => entity switch
        {
            PastPaper paper => paper.PlaceInput is not null || paper.TopicsInput is not null,
            Tutorial tutorial => tutorial.PlaceInput is not null || tutorial.TopicsInput is not null,
            Exam exam => exam.PlaceInput is not null || exam.TopicsInput is not null,
            ExamQuestion question => question.PlaceInput is not null || question.TopicsInput is not null,
            PastPaperFile file => file.TypeInput is not null,
            _ => false,
        };

        private static bool Changed(EntityEntry entry, string field) => entry.State == EntityState.Added || entry.Property(field).IsModified;

        // The topics a save gave are written once the row has its id; the input is used once.
        private static void AddTopics<T>(CurriculumContentKind kind, T entity, CurriculumTopicsInput? input, Func<object, long> id, List<PendingTopics> topics)
            where T : class
        {
            if (input is null)
            {
                return;
            }

            topics.Add(new(kind, entity, id, input.Ids));
            switch (entity)
            {
                case PastPaper paper:
                    paper.TopicsInput = null;
                    break;
                case Tutorial tutorial:
                    tutorial.TopicsInput = null;
                    break;
                case Exam exam:
                    exam.TopicsInput = null;
                    break;
                case ExamQuestion question:
                    question.TopicsInput = null;
                    break;
                default:
                    break;
            }
        }

        /// <summary>The curriculum rows by old id, read once per save and only when content is saved.</summary>
        private sealed class Maps(DbContext context)
        {
            private Dictionary<int, int>? boards;
            private Dictionary<int, int>? levels;
            private Dictionary<int, int>? syllabi;
            private Dictionary<(int Syllabus, int Type), int>? papers;
            private Dictionary<int, int>? resourceTypes;
            private Dictionary<(int Board, int Variant), int>? variants;
            private Dictionary<(int Level, byte Month), int>? series;
            private Dictionary<int, int>? examTypes;
            private Dictionary<int, int>? documentTypes;

            public int? Board(int? id) => Find(boards ??= ByLegacyId(context.Set<CurriculumBoard>().Where(t => t.LegacyId != null).Select(t => new Row(t.Id, t.LegacyId))), id);

            public int? Level(int? id) => Find(levels ??= ByLegacyId(context.Set<CurriculumQualification>().Where(t => t.LegacyId != null).Select(t => new Row(t.Id, t.LegacyId))), id);

            public int? Syllabus(int? id) => Find(syllabi ??= ByLegacyId(context.Set<CurriculumSyllabus>().Where(t => t.LegacyId != null).Select(t => new Row(t.Id, t.LegacyId))), id);

            public int? ResourceType(int? id) => Find(resourceTypes ??= ByLegacyId(context.Set<CurriculumResourceType>().Where(t => t.LegacyId != null).Select(t => new Row(t.Id, t.LegacyId))), id);

            public int? ExamType(int? id) => Find(examTypes ??= ByLegacyId(context.Set<CurriculumExamType>().Where(t => t.LegacyId != null).Select(t => new Row(t.Id, t.LegacyId))), id);

            public int? DocumentType(int? id) => Find(documentTypes ??= ByLegacyId(context.Set<CurriculumDocumentType>().Where(t => t.LegacyId != null).Select(t => new Row(t.Id, t.LegacyId))), id);

            // A paper type is one row per syllabus that uses it.
            public int? Paper(int? syllabus, int? type)
            {
                papers ??= context.Set<CurriculumPaper>().AsNoTracking().Where(t => t.LegacyId != null).Select(t => new { t.Id, t.SyllabusId, t.LegacyId }).AsEnumerable()
                    .GroupBy(t => (t.SyllabusId, t.LegacyId!.Value)).ToDictionary(t => t.Key, t => t.Min(r => r.Id));
                return syllabus is int s && type is int y && papers.TryGetValue((s, y), out var id) ? id : null;
            }

            // A paper type the syllabus doesn't have, copied from a row of the same type (old id) on a syllabus of the same board,
            // and added to the context; one per syllabus and type in a save.
            public CurriculumPaper? AddPaper(int? syllabus, int? type)
            {
                if (syllabus is not int s || type is not int y)
                {
                    return null;
                }

                if (added.TryGetValue((s, y), out var made))
                {
                    return made;
                }

                var board = (from x in context.Set<CurriculumSyllabus>().AsNoTracking()
                             join q in context.Set<CurriculumQualification>().AsNoTracking() on x.QualificationId equals q.Id
                             where x.Id == s
                             select (int?)q.BoardId).FirstOrDefault();
                var source = board is null ? null : (from p in context.Set<CurriculumPaper>().AsNoTracking()
                                                     join x in context.Set<CurriculumSyllabus>().AsNoTracking() on p.SyllabusId equals x.Id
                                                     join q in context.Set<CurriculumQualification>().AsNoTracking() on x.QualificationId equals q.Id
                                                     where p.LegacyId == y && q.BoardId == board
                                                     orderby p.Id
                                                     select p).FirstOrDefault();
                if (source is null)
                {
                    return null;
                }

                CurriculumPaper row = new() { SyllabusId = s, LegacyId = y, Name = source.Name, ShortLabel = source.ShortLabel, Tier = source.Tier, ListOrder = source.ListOrder };
                _ = context.Add(row);
                added[(s, y)] = row;
                return row;
            }

            private readonly Dictionary<(int, int), CurriculumPaper> added = [];

            // A variant is one option per board (its board's variant kind).
            public int? Variant(int? board, int? variant)
            {
                variants ??= (from option in context.Set<CurriculumVariantOption>().AsNoTracking().Where(t => t.LegacyId != null)
                              join kind in context.Set<CurriculumVariantKind>().AsNoTracking() on option.VariantKindId equals kind.Id
                              select new { option.Id, kind.BoardId, option.LegacyId }).AsEnumerable()
                    .GroupBy(t => (t.BoardId, t.LegacyId!.Value)).ToDictionary(t => t.Key, t => t.Min(r => r.Id));
                return board is int b && variant is int v && variants.TryGetValue((b, v), out var id) ? id : null;
            }

            // A level's session by month: its own first, then its board's general ones.
            public int? Series(int? level, byte? month)
            {
                if (series is null)
                {
                    series = [];
                    var levelBoards = context.Set<CurriculumQualification>().AsNoTracking().Select(t => new { t.Id, t.BoardId }).ToList();
                    var rows = context.Set<CurriculumSeriesType>().AsNoTracking().OrderBy(t => t.Id).Select(t => new { t.Id, t.BoardId, t.QualificationId, t.Months }).ToList();
                    foreach (var row in levelBoards)
                    {
                        foreach (var type in rows.Where(t => t.QualificationId == row.Id).Concat(rows.Where(t => t.QualificationId == null && t.BoardId == row.BoardId)))
                        {
                            foreach (var part in (type.Months ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                            {
                                if (byte.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var m))
                                {
                                    _ = series.TryAdd((row.Id, m), type.Id);
                                }
                            }
                        }
                    }
                }

                return level is int l && month is byte value && series.TryGetValue((l, value), out var id) ? id : null;
            }

            // The rows are filtered on the entity before they are projected: SQL Server can't filter on a projected record.
            private static Dictionary<int, int> ByLegacyId(IQueryable<Row> rows) =>
                rows.AsNoTracking().AsEnumerable().GroupBy(t => t.LegacyId!.Value).ToDictionary(t => t.Key, t => t.Min(r => r.Id));

            private static int? Find(Dictionary<int, int> map, int? id) => id is int value && map.TryGetValue(value, out var key) ? key : null;

            private sealed record Row(int Id, int? LegacyId);
        }
    }
}
