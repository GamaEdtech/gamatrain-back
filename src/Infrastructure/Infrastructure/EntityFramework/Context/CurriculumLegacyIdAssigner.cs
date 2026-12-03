namespace GamaEdtech.Infrastructure.EntityFramework.Context
{
    using GamaEdtech.Data.Dto.Curriculum;
    using GamaEdtech.Domain.Entity.Curriculum;

    using Microsoft.EntityFrameworkCore;

    /// <summary>
    /// Gives a new curriculum row its old id (<c>LegacyId</c>) on save: the id the API, URLs and content still use. A paper
    /// type or a variant reuses the old id of one of the same name (a paper type on the same board, a variant on any), as the
    /// lookup lists shared them; any other row gets a fresh id from the <c>CurriculumLegacyIds</c> sequence, which starts
    /// above every id the lookup lists ever gave, so an id is never used twice (a reused id made old links and tags point at
    /// the wrong item). The question paper, its Word file and the mark scheme are columns of a paper, not lookup items, and get
    /// none. Replaced the lookup-list mirror on 2026-12-03. See docs/business/curriculum.md, "After the write switch".
    /// </summary>
    internal static class CurriculumLegacyIdAssigner
    {
        /// <summary>The database sequence new old ids come from (created by the migration that dropped the mirror).</summary>
        internal const string Sequence = "CurriculumLegacyIds";

        private const string NextSql = "SELECT NEXT VALUE FOR [dbo].[CurriculumLegacyIds] AS [Value]";

        internal static void Assign(DbContext context)
        {
            var added = context.ChangeTracker.Entries().Where(t => t.State == EntityState.Added).Select(t => t.Entity).ToList();
            if (added.Count == 0)
            {
                return;
            }

            Ids? ids = null;
            Ids Load() => ids ??= new(context);
            foreach (var entity in added)
            {
                switch (entity)
                {
                    case CurriculumBoard { LegacyId: null } board:
                        board.LegacyId = Load().Next();
                        break;
                    case CurriculumQualification { LegacyId: null } level:
                        level.LegacyId = Load().Next();
                        break;
                    case CurriculumSyllabus { LegacyId: null } syllabus:
                        syllabus.LegacyId = Load().Next();
                        break;
                    case CurriculumTopic { LegacyId: null } topic:
                        topic.LegacyId = Load().Next();
                        break;
                    case CurriculumResourceType { LegacyId: null } resource:
                        resource.LegacyId = Load().Next();
                        break;
                    case CurriculumExamType { LegacyId: null } examType:
                        examType.LegacyId = Load().Next();
                        break;
                    case CurriculumDocumentType { LegacyId: null } documentType when !CurriculumDocumentCodes.IsPaperFile(documentType.Code):
                        documentType.LegacyId = Load().Next();
                        break;
                    case CurriculumPaper { LegacyId: null } paper:
                        paper.LegacyId = Load().Paper(paper);
                        break;
                    case CurriculumVariantOption { LegacyId: null } option:
                        option.LegacyId = Load().Variant(option);
                        break;
                    default:
                        break;
                }
            }
        }

        private sealed class Ids(DbContext context)
        {
            private readonly Dictionary<(int Board, string Name), int> papers = [];
            private readonly Dictionary<string, int> variants = new(StringComparer.Ordinal);
            private int? next;

            /// <summary>A fresh old id: the sequence's next on SQL Server; on the test database, one above the highest in use.</summary>
            public int Next()
            {
                if (context.Database.IsSqlServer())
                {
                    return context.Database.SqlQueryRaw<int>(NextSql).AsEnumerable().First();
                }

                // The rows saved before and the ones added in this save that already have one.
                next ??= new[]
                {
                    MaxOf(context.Set<CurriculumBoard>().Select(t => t.LegacyId)),
                    MaxOf(context.Set<CurriculumQualification>().Select(t => t.LegacyId)),
                    MaxOf(context.Set<CurriculumSyllabus>().Select(t => t.LegacyId)),
                    MaxOf(context.Set<CurriculumTopic>().Select(t => t.LegacyId)),
                    MaxOf(context.Set<CurriculumPaper>().Select(t => t.LegacyId)),
                    MaxOf(context.Set<CurriculumResourceType>().Select(t => t.LegacyId)),
                    MaxOf(context.Set<CurriculumDocumentType>().Select(t => t.LegacyId)),
                    MaxOf(context.Set<CurriculumVariantOption>().Select(t => t.LegacyId)),
                    MaxOf(context.Set<CurriculumExamType>().Select(t => t.LegacyId)),
                    context.ChangeTracker.Entries().Where(t => t.State == EntityState.Added && t.Metadata.FindProperty(nameof(CurriculumBoard.LegacyId)) is not null)
                        .Select(t => t.Property(nameof(CurriculumBoard.LegacyId)).CurrentValue as int? ?? 0).DefaultIfEmpty().Max(),
                }.Max();
                next++;
                return next.Value;
            }

            // A paper type's old id is its board's: one of the same name on the board shares it.
            public int Paper(CurriculumPaper paper)
            {
                var board = (from s in context.Set<CurriculumSyllabus>()
                             join q in context.Set<CurriculumQualification>() on s.QualificationId equals q.Id
                             where s.Id == paper.SyllabusId
                             select (int?)q.BoardId).FirstOrDefault() ?? 0;
                var name = (paper.Name ?? string.Empty).Trim();
                if (papers.TryGetValue((board, name), out var known))
                {
                    return known;
                }

                var existing = (from p in context.Set<CurriculumPaper>().Where(t => t.LegacyId != null && t.Name == name)
                                join s in context.Set<CurriculumSyllabus>() on p.SyllabusId equals s.Id
                                join q in context.Set<CurriculumQualification>() on s.QualificationId equals q.Id
                                where q.BoardId == board
                                orderby p.Id
                                select p.LegacyId).FirstOrDefault();
                return papers[(board, name)] = existing ?? Next();
            }

            // A variant's old id is shared by every board: one of the same code (or label) shares it.
            public int Variant(CurriculumVariantOption option)
            {
                var title = (option.Code ?? option.Label ?? string.Empty).Trim();
                if (variants.TryGetValue(title, out var known))
                {
                    return known;
                }

                var existing = context.Set<CurriculumVariantOption>().Where(t => t.LegacyId != null && (t.Code ?? t.Label) == title)
                    .OrderBy(t => t.Id).Select(t => t.LegacyId).FirstOrDefault();
                return variants[title] = existing ?? Next();
            }

            private static int MaxOf(IQueryable<int?> ids) => ids.Max() ?? 0;
        }
    }
}
