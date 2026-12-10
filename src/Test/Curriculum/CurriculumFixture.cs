namespace GamaEdtech.Test.Curriculum
{
    using GamaEdtech.Domain.Entity.Curriculum;

    using Microsoft.EntityFrameworkCore;

    /// <summary>
    /// Seeds curriculum rows into a test context by the old ids the API speaks. A board, level, syllabus, topic, resource,
    /// document or exam type row's own id is its old id, so a parent is named by its old id too. A paper type is one row per
    /// syllabus and a variant one option per board (as the curriculum keeps them), so those rows get made-up ids.
    /// </summary>
    internal sealed class CurriculumFixture(DbContext context)
    {
        private readonly DateTimeOffset now = DateTimeOffset.UtcNow;
        private readonly Dictionary<int, CurriculumVariantKind> kinds = [];
        private int nextId = 900_000;

        public CurriculumFixture Board(int id, string name, int order = 0, string? logo = null)
        {
            _ = context.Set<CurriculumBoard>().Add(new() { Id = id, LegacyId = id, Name = name, Slug = $"board-{id}", Logo = logo, IsEnabled = true, ListOrder = order, CreationDate = now });
            return this;
        }

        public CurriculumFixture Level(int id, string name, int board, int order = 0)
        {
            _ = context.Set<CurriculumQualification>().Add(new() { Id = id, LegacyId = id, BoardId = board, Name = name, Slug = $"level-{id}", ListOrder = order, CreationDate = now });
            return this;
        }

        public CurriculumFixture Syllabus(int id, string name, int level, string? code = null, int order = 0, string? picture = null)
        {
            _ = context.Set<CurriculumSyllabus>().Add(new()
            {
                Id = id,
                LegacyId = id,
                QualificationId = level,
                Name = name,
                Code = code,
                Picture = picture,
                Slug = $"syllabus-{id}",
                ListOrder = order,
                CreationDate = now,
            });
            return this;
        }

        public CurriculumFixture Topic(int id, string name, int syllabus, int order = 0, bool unit = false, int? parent = null)
        {
            _ = context.Set<CurriculumTopic>().Add(new() { Id = id, LegacyId = id, SyllabusId = syllabus, ParentTopicId = parent, Name = name, IsUnit = unit, ListOrder = order, CreationDate = now });
            return this;
        }

        /// <summary>A paper type (old id <paramref name="id"/>) on each of the given syllabi.</summary>
        public CurriculumFixture Paper(int id, string name, int order, params int[] syllabi)
        {
            foreach (var syllabus in syllabi)
            {
                _ = context.Set<CurriculumPaper>().Add(new() { Id = ++nextId, LegacyId = id, SyllabusId = syllabus, Name = name, ShortLabel = name, ListOrder = order });
            }

            return this;
        }

        /// <summary>A resource type (worksheets, coursebooks...) offered by the given boards.</summary>
        public CurriculumFixture Resource(int id, string name, int order, params int[] boards)
        {
            _ = context.Set<CurriculumResourceType>().Add(new() { Id = id, LegacyId = id, Name = name, Slug = $"resource-{id}", ListOrder = order });
            foreach (var board in boards)
            {
                _ = context.Set<CurriculumBoardResourceType>().Add(new() { Id = ++nextId, BoardId = board, ResourceTypeId = id });
            }

            return this;
        }

        public CurriculumFixture DocumentType(int id, string name, decimal? multiplier = null, int order = 0, int basePrice = 0)
        {
            _ = context.Set<CurriculumDocumentType>().Add(new() { Id = id, LegacyId = id, Code = $"type-{id}", Name = name, PriceMultiplier = multiplier, BasePrice = basePrice, ListOrder = order });
            return this;
        }

        /// <summary>The question paper, its Word file and the mark scheme as document types, at the base prices the migration
        /// gave them from gama-api's old list (PDF 50, Word 100).</summary>
        public CurriculumFixture PaperFileTypes(int firstId = 900)
        {
            context.Set<CurriculumDocumentType>().AddRange(
                new CurriculumDocumentType { Id = firstId, Code = "qp", Name = "Question paper", BasePrice = 50, ListOrder = -3 },
                new CurriculumDocumentType { Id = firstId + 1, Code = "qpw", Name = "Question paper (Word)", BasePrice = 100, ListOrder = -2 },
                new CurriculumDocumentType { Id = firstId + 2, Code = "ms", Name = "Mark scheme", BasePrice = 50, ListOrder = -1 });
            return this;
        }

        public CurriculumFixture ExamType(int id, string name, int order = 0)
        {
            _ = context.Set<CurriculumExamType>().Add(new() { Id = id, LegacyId = id, Name = name, ListOrder = order });
            return this;
        }

        /// <summary>A variant option (old id <paramref name="id"/>) on each of the given boards' variant kind.</summary>
        public CurriculumFixture Variant(int id, string label, int order, params int[] boards)
        {
            foreach (var board in boards)
            {
                if (!kinds.TryGetValue(board, out var kind))
                {
                    kinds[board] = kind = new() { Id = ++nextId, BoardId = board, Key = "variant", Label = "Variant" };
                    _ = context.Set<CurriculumVariantKind>().Add(kind);
                }

                _ = context.Set<CurriculumVariantOption>().Add(new() { Id = ++nextId, LegacyId = id, VariantKindId = kind.Id, Label = label, Code = label, ListOrder = order });
            }

            return this;
        }

        /// <summary>Links a topic to a master-board topic (the topic match).</summary>
        public CurriculumFixture Link(int masterTopic, int topic)
        {
            _ = context.Set<CurriculumTopicLink>().Add(new() { Id = ++nextId, MasterTopicId = masterTopic, TopicId = topic, CreationDate = now });
            return this;
        }

        public void Save() => _ = context.SaveChanges();
    }
}
