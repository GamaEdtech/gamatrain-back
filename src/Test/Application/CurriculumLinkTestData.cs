namespace GamaEdtech.Test.Application
{
    using GamaEdtech.Domain.Entity.Curriculum;
    using GamaEdtech.Domain.Enumeration;

    using Microsoft.EntityFrameworkCore;

    using TestApplicationDBContext = GamaEdtech.Test.Application.ExamAnalysisServiceTests.TestApplicationDBContext;

    /// <summary>
    /// Links a topic of the fixture's board to a topic of another board in the curriculum (which is what the lists follow):
    /// the fixture's board plays GAMA (the master board), the other topic's subject gets an "Other board" of its own.
    /// </summary>
    internal static class CurriculumLinkTestData
    {
        internal static async Task LinkAsync(TestApplicationDBContext context, int ownTopicLegacyId, int otherTopicLegacyId, int otherSubjectLegacyId, CurriculumContentTab? scopeAll = null)
        {
            var now = DateTimeOffset.UtcNow;
            var syllabus = await context.Set<CurriculumSyllabus>().FirstOrDefaultAsync(t => t.LegacyId == otherSubjectLegacyId);
            if (syllabus is null)
            {
                CurriculumBoard board = new() { LegacyId = 6999, Slug = "other-board", Name = "Other board", ListOrder = 9, CreationDate = now };
                _ = context.Add(board);
                _ = await context.SaveChangesAsync();
                CurriculumQualification level = new() { LegacyId = 6998, BoardId = board.Id, Slug = "other-level", Name = "Other level", CreationDate = now };
                _ = context.Add(level);
                _ = await context.SaveChangesAsync();
                syllabus = new() { LegacyId = otherSubjectLegacyId, QualificationId = level.Id, Slug = "other-subject", Name = "Other subject", CreationDate = now };
                _ = context.Add(syllabus);
                _ = await context.SaveChangesAsync();
            }

            var other = await context.Set<CurriculumTopic>().SingleAsync(t => t.LegacyId == otherTopicLegacyId);
            other.SyllabusId = syllabus.Id;
            var own = await context.Set<CurriculumTopic>().SingleAsync(t => t.LegacyId == ownTopicLegacyId);
            var qualificationId = await context.Set<CurriculumSyllabus>().Where(t => t.Id == own.SyllabusId).Select(t => t.QualificationId).SingleAsync();
            var boardId = await context.Set<CurriculumQualification>().Where(t => t.Id == qualificationId).Select(t => t.BoardId).SingleAsync();
            var ownBoard = await context.Set<CurriculumBoard>().SingleAsync(t => t.Id == boardId);
            ownBoard.IsMaster = true;
            _ = context.Add(new CurriculumTopicLink { MasterTopicId = own.Id, TopicId = other.Id, Kind = CurriculumLinkKind.Exact, CreationDate = now });
            if (scopeAll is not null)
            {
                _ = context.Add(new CurriculumBoardTab { BoardId = ownBoard.Id, Tab = scopeAll, Scope = CurriculumLinkScope.All });
            }

            _ = await context.SaveChangesAsync();
            context.ChangeTracker.Clear();
        }
    }
}
