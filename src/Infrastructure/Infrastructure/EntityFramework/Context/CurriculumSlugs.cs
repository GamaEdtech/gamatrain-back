namespace GamaEdtech.Infrastructure.EntityFramework.Context
{
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;

    /// <summary>
    /// Keeps <see cref="CurriculumSlugHistory"/> on save: a board's, qualification's or syllabus's slug that a save changes is
    /// kept as an earlier slug of it (so URLs made with it still find it), and an earlier slug it gets back is no longer one.
    /// Written in the same save as the change, from wherever the change comes (the admin, a bot).
    /// </summary>
    internal static class CurriculumSlugs
    {
        /// <summary>Adds the history rows of the slugs the save changes, before it.</summary>
        internal static void Record(DbContext context)
        {
            List<(CurriculumSlugKind Kind, int Id, string Old, string New)> changes = [];
            foreach (var entry in context.ChangeTracker.Entries().Where(t => t.State == EntityState.Modified))
            {
                var kind = entry.Entity switch
                {
                    CurriculumBoard => CurriculumSlugKind.Board,
                    CurriculumQualification => CurriculumSlugKind.Level,
                    CurriculumSyllabus => CurriculumSlugKind.Subject,
                    _ => null,
                };
                if (kind is null)
                {
                    continue;
                }

                var slug = entry.Property(nameof(CurriculumBoard.Slug));
                var (old, current) = (slug.OriginalValue as string, slug.CurrentValue as string);
                if (slug.IsModified && !string.IsNullOrWhiteSpace(old) && !string.IsNullOrWhiteSpace(current) && !string.Equals(old, current, StringComparison.Ordinal))
                {
                    changes.Add((kind, (int)entry.Property(nameof(CurriculumBoard.Id)).CurrentValue!, old, current));
                }
            }

            if (changes.Count == 0)
            {
                return;
            }

            var history = context.Set<CurriculumSlugHistory>();
            List<int> ids = [.. changes.Select(t => t.Id).Distinct()];
            var kept = history.Where(t => ids.Contains(t.EntityId)).ToList();
            foreach (var (kind, id, old, current) in changes)
            {
                // Back to a slug it had: that one is current again, not an earlier one.
                history.RemoveRange(kept.Where(t => t.Kind == kind && t.EntityId == id && t.Slug == current));
                if (!kept.Any(t => t.Kind == kind && t.EntityId == id && t.Slug == old))
                {
                    _ = history.Add(new() { Kind = kind, EntityId = id, Slug = old, CreationDate = DateTimeOffset.UtcNow });
                }
            }
        }
    }
}
