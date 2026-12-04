namespace GamaEdtech.Infrastructure.EntityFramework.Context
{
    using GamaEdtech.Data.Dto.Curriculum;
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;

    /// <summary>
    /// Keeps <c>CurriculumContentPlacements</c> current on save (<see cref="CurriculumPlacementSync"/>): the rows of the GAMA
    /// topics whose exact links a save changed, of the content whose topics it wrote, and everything when a board becomes or
    /// stops being GAMA or a syllabus or level moves. What changes is read before the save (a removed link's GAMA topic), the
    /// rows are written after it (they are read from the saved links and topics).
    /// </summary>
    internal static class CurriculumPlacements
    {
        /// <summary>What a save changed that the rows depend on.</summary>
        internal sealed record Changes(bool All, HashSet<int> Masters, HashSet<int> MovedTopics)
        {
            public bool IsEmpty => !All && Masters.Count == 0 && MovedTopics.Count == 0;
        }

        /// <summary>Reads the changes before the save.</summary>
        internal static Changes Collect(DbContext context)
        {
            Changes changes = new(false, [], []);
            var all = false;
            foreach (var entry in context.ChangeTracker.Entries())
            {
                if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
                {
                    continue;
                }

                switch (entry.Entity)
                {
                    case CurriculumTopicLink link:
                        _ = changes.Masters.Add(link.MasterTopicId);
                        if (entry.State == EntityState.Modified)
                        {
                            _ = changes.Masters.Add((int)entry.Property(nameof(CurriculumTopicLink.MasterTopicId)).OriginalValue!);
                        }

                        break;
                    case CurriculumTopic topic when entry.State == EntityState.Modified && entry.Property(nameof(CurriculumTopic.SyllabusId)).IsModified:
                        _ = changes.MovedTopics.Add(topic.Id);
                        break;
                    case CurriculumBoard when entry.State == EntityState.Modified && entry.Property(nameof(CurriculumBoard.IsMaster)).IsModified:
                    case CurriculumSyllabus when entry.State == EntityState.Modified && entry.Property(nameof(CurriculumSyllabus.QualificationId)).IsModified:
                    case CurriculumQualification when entry.State == EntityState.Modified && entry.Property(nameof(CurriculumQualification.BoardId)).IsModified:
                        all = true;
                        break;
                    default:
                        break;
                }
            }

            return all ? changes with { All = true } : changes;
        }

        /// <summary>Writes the rows after the save; true when there is anything to save.</summary>
        internal static bool Apply(DbContext context, Changes changes, List<CurriculumKeys.PendingTopics> topics)
        {
            List<(CurriculumContentKind Kind, long Id)> contents = [.. topics.Where(t => CurriculumPlacementSync.Kinds.Contains(t.Kind)).Select(t => (t.Kind, t.Id(t.Entity)))];
            if (changes.IsEmpty && contents.Count == 0)
            {
                return false;
            }

            HashSet<int> masters = [.. changes.Masters];
            if (changes.MovedTopics.Count > 0)
            {
                // A topic moved to another syllabus (maybe another board): the rows of every GAMA topic it is linked to or is.
                List<int> moved = [.. changes.MovedTopics];
                masters.UnionWith(context.Set<CurriculumTopicLink>().AsNoTracking().Where(t => moved.Contains(t.TopicId) || moved.Contains(t.MasterTopicId))
                    .Select(t => t.MasterTopicId).ToList());
            }

            var scope = changes.All ? CurriculumPlacementScope.Everything : new CurriculumPlacementScope(false, masters, contents);
            var (add, remove) = CurriculumPlacementSync.Diff(new(
                context.Set<CurriculumTopicLink>().AsNoTracking(),
                context.Set<CurriculumTopic>().AsNoTracking(),
                context.Set<CurriculumSyllabus>().AsNoTracking(),
                context.Set<CurriculumQualification>().AsNoTracking(),
                context.Set<CurriculumContentTopic>().AsNoTracking(),
                context.Set<CurriculumContentPlacement>()), scope);
            context.Set<CurriculumContentPlacement>().RemoveRange(remove);
            context.Set<CurriculumContentPlacement>().AddRange(add);
            return add.Count > 0 || remove.Count > 0;
        }
    }
}
