using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MoveContentOffDeletedSubjects : Migration
    {
        // Deleted lookup subjects that content still used, and the live subject (in the curriculum) each one duplicates,
        // checked on production on 2026-12-01: Environmental Management 0680 (284 papers), ICT 0983 (5 papers, which also move
        // from IGCSE to the 9-1 IGCSE grade, where 0983 is) and POA (1 paper).
        private static readonly (int From, int To, int? FromGrade, int? ToGrade)[] Moves =
        [
            (6046, 6446, null, null),
            (6603, 6394, 22, 6374),
            (8678, 8687, null, null),
        ];

        /// <inheritdoc />
        /// <summary>Moves the content off deleted duplicate subjects onto the live ones, so it gets the live subject's title and its
        /// place in the curriculum (its curriculum link is cleared, so the link job places it again). A move runs only where the
        /// live subject is in the curriculum, so a database without it (a developer's) changes nothing.</summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            foreach (var (from, to, fromGrade, toGrade) in Moves)
            {
                var target = $"EXISTS (SELECT 1 FROM CurriculumSyllabus s WHERE s.LegacyId = {to})";
                var grade = fromGrade is int g && toGrade is int ng ? $", CoreGradeId = CASE WHEN CoreGradeId = {g} THEN {ng} ELSE CoreGradeId END" : string.Empty;
                migrationBuilder.Sql($"UPDATE PastPapers SET CoreSubjectId = {to}{grade}, CurriculumLinkDate = NULL WHERE CoreSubjectId = {from} AND {target};");
                migrationBuilder.Sql($"UPDATE Exams SET CoreSubjectId = {to}{grade}, CurriculumLinkDate = NULL WHERE CoreSubjectId = {from} AND {target};");
                migrationBuilder.Sql($"UPDATE Tutorials SET CoreSubjectId = {to}{grade}, CurriculumLinkDate = NULL WHERE CoreSubjectId = {from} AND {target};");
                migrationBuilder.Sql($"UPDATE ExamQuestions SET CoreSubjectId = {to}{grade} WHERE CoreSubjectId = {from} AND {target};");
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Data only: the old subjects are deleted duplicates, so there is nothing to move back to.
        }
    }
}
