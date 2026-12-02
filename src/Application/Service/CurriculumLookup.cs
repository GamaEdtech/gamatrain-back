namespace GamaEdtech.Application.Service
{
    using GamaEdtech.Common.DataAccess.UnitOfWork;
    using GamaEdtech.Data.Dto.Taxonomy;
    using GamaEdtech.Domain.Entity.Curriculum;

    using Microsoft.EntityFrameworkCore;

    /// <summary>
    /// What a page shows for a lookup id that content stores (a board, grade, subject, topic, paper type, extra file type,
    /// variant or exam type), read from the curriculum row that keeps that id in its <c>LegacyId</c>. Content still stores
    /// the old ids; the lookup lists they came from are dropped once nothing reads them. See
    /// docs/architecture/legacy-migration.md.
    /// </summary>
    internal static class CurriculumLookup
    {
        /// <summary>The rows of these ids that the curriculum has; an id it doesn't have is left out.</summary>
        internal static async Task<Dictionary<int, LookupItem>> LoadAsync(IUnitOfWork uow, IEnumerable<int> ids)
        {
            List<int?> wanted = [.. ids.Where(t => t > 0).Distinct().Select(t => (int?)t)];
            Dictionary<int, LookupItem> items = [];
            if (wanted.Count == 0)
            {
                return items;
            }

            void Add(IEnumerable<LookupItem> rows)
            {
                foreach (var row in rows)
                {
                    _ = items.TryAdd(row.Id, row);
                }
            }

            Add(await uow.GetRepository<CurriculumBoard, int>().GetManyQueryable(t => wanted.Contains(t.LegacyId))
                .Select(t => new LookupItem(t.LegacyId!.Value, t.Name, null, false, null, t.ListOrder, LegacyTaxonomyKinds.Board)).ToListAsync());
            Add(await uow.GetRepository<CurriculumQualification, int>().GetManyQueryable(t => wanted.Contains(t.LegacyId))
                .Select(t => new LookupItem(t.LegacyId!.Value, t.Name, null, false, null, t.ListOrder, LegacyTaxonomyKinds.Grade)).ToListAsync());
            Add((await uow.GetRepository<CurriculumSyllabus, int>().GetManyQueryable(t => wanted.Contains(t.LegacyId))
                .Select(t => new { t.LegacyId, t.Name, t.Code, t.Picture, t.ListOrder }).ToListAsync())
                .Select(t => new LookupItem(t.LegacyId!.Value, SubjectTitle(t.Name, t.Code), t.Picture, false, null, t.ListOrder, LegacyTaxonomyKinds.Subject)));
            Add(await uow.GetRepository<CurriculumTopic, int>().GetManyQueryable(t => wanted.Contains(t.LegacyId))
                .Select(t => new LookupItem(t.LegacyId!.Value, t.Name, null, t.IsUnit, null, t.ListOrder, LegacyTaxonomyKinds.Topic)).ToListAsync());

            // A paper type is one row per syllabus that uses it, all with its name: the first one stands for it.
            Add((await uow.GetRepository<CurriculumPaper, int>().GetManyQueryable(t => wanted.Contains(t.LegacyId))
                .Select(t => new { t.Id, t.LegacyId, t.Name, t.ListOrder }).ToListAsync())
                .OrderBy(t => t.Id).Select(t => new LookupItem(t.LegacyId!.Value, t.Name, null, false, true, t.ListOrder, LegacyTaxonomyKinds.Classification)));
            Add(await uow.GetRepository<CurriculumResourceType, int>().GetManyQueryable(t => wanted.Contains(t.LegacyId))
                .Select(t => new LookupItem(t.LegacyId!.Value, t.Name, null, false, false, t.ListOrder, LegacyTaxonomyKinds.Classification)).ToListAsync());
            Add(await uow.GetRepository<CurriculumDocumentType, int>().GetManyQueryable(t => wanted.Contains(t.LegacyId))
                .Select(t => new LookupItem(t.LegacyId!.Value, t.Name, null, false, null, t.ListOrder, LegacyTaxonomyKinds.ExtraFileType)).ToListAsync());

            // A variant is one option per board, all with its label: the first one stands for it.
            Add((await uow.GetRepository<CurriculumVariantOption, int>().GetManyQueryable(t => wanted.Contains(t.LegacyId))
                .Select(t => new { t.Id, t.LegacyId, t.Label, t.ListOrder }).ToListAsync())
                .OrderBy(t => t.Id).Select(t => new LookupItem(t.LegacyId!.Value, t.Label, null, false, null, t.ListOrder, LegacyTaxonomyKinds.Variant)));
            Add(await uow.GetRepository<CurriculumExamType, int>().GetManyQueryable(t => wanted.Contains(t.LegacyId))
                .Select(t => new LookupItem(t.LegacyId!.Value, t.Name, null, false, null, t.ListOrder, LegacyTaxonomyKinds.Paper)).ToListAsync());
            return items;
        }

        /// <summary>A subject as the lookup lists named it: "Physics (0625)", or the name alone when it has no code.</summary>
        internal static string? SubjectTitle(string? name, string? code) => string.IsNullOrWhiteSpace(code) ? name : $"{name} ({code})";
    }

    /// <summary>One lookup id's curriculum row: its title, a subject's picture, whether a topic is a unit, whether a paper
    /// type is a paper (null for other kinds), its list order and which list it is (<see cref="LegacyTaxonomyKinds"/>).</summary>
    internal sealed record LookupItem(int Id, string? Title, string? Picture, bool IsUnit, bool? IsPaper, int ListOrder, short Kind);
}
