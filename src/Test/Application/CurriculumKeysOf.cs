namespace GamaEdtech.Test.Application
{
    using System.Globalization;

    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    /// <summary>What a save wrote, read back as the old ids the API speaks: a content's curriculum rows' <c>LegacyId</c>s and its
    /// topic rows in their saved order.</summary>
    internal static class CurriculumKeysOf
    {
        internal static int? Board(TestApplicationDBContext context, int? key) => context.Set<CurriculumBoard>().Where(t => t.Id == key).Select(t => t.LegacyId).FirstOrDefault();

        internal static int? Level(TestApplicationDBContext context, int? key) => context.Set<CurriculumQualification>().Where(t => t.Id == key).Select(t => t.LegacyId).FirstOrDefault();

        internal static int? Syllabus(TestApplicationDBContext context, int? key) => context.Set<CurriculumSyllabus>().Where(t => t.Id == key).Select(t => t.LegacyId).FirstOrDefault();

        internal static int? Paper(TestApplicationDBContext context, int? key) => context.Set<CurriculumPaper>().Where(t => t.Id == key).Select(t => t.LegacyId).FirstOrDefault();

        /// <summary>The content's topics as old ids joined by "+" in saved order; null when it has none.</summary>
        internal static string? Topics(TestApplicationDBContext context, CurriculumContentKind kind, long id)
        {
            var rows = (from c in context.Set<CurriculumContentTopic>().Where(t => t.ContentKind == kind && t.ContentId == id)
                        join t in context.Set<CurriculumTopic>() on c.TopicId equals t.Id
                        orderby c.Position
                        select t.LegacyId).ToList();
            return rows.Count == 0 ? null : string.Join('+', rows.Select(t => t!.Value.ToString(CultureInfo.InvariantCulture)));
        }
    }
}
