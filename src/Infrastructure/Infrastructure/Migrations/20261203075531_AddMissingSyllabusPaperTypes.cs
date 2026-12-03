using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <summary>
    /// A paper filed under a paper type its board has, but not on the paper's own syllabus, had no paper type key, so it lost
    /// its type once pages printed from the keys. Each such syllabus gets that paper type (copied from the board's first row of
    /// it), and the papers are keyed to it, as a save now does. None on production (2026-12-03); 5 papers on the sandbox.
    /// </summary>
    public partial class AddMissingSyllabusPaperTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                SET QUOTED_IDENTIFIER ON;

                WITH [Missing] AS (
                    SELECT DISTINCT p.[CurriculumSyllabusId] AS [SyllabusId], p.[CorePaperTypeId] AS [LegacyId], q.[BoardId]
                    FROM [PastPapers] p
                    JOIN [CurriculumSyllabus] s ON s.[Id] = p.[CurriculumSyllabusId]
                    JOIN [CurriculumQualifications] q ON q.[Id] = s.[QualificationId]
                    WHERE p.[CorePaperTypeId] > 0 AND p.[CurriculumPaperId] IS NULL AND p.[CurriculumResourceTypeId] IS NULL)
                INSERT INTO [CurriculumPapers] ([SyllabusId], [LegacyId], [Name], [ShortLabel], [Tier], [ListOrder])
                SELECT m.[SyllabusId], m.[LegacyId], src.[Name], src.[ShortLabel], src.[Tier], src.[ListOrder]
                FROM [Missing] m
                CROSS APPLY (SELECT TOP 1 c.[Name], c.[ShortLabel], c.[Tier], c.[ListOrder]
                    FROM [CurriculumPapers] c
                    JOIN [CurriculumSyllabus] s ON s.[Id] = c.[SyllabusId]
                    JOIN [CurriculumQualifications] q ON q.[Id] = s.[QualificationId]
                    WHERE c.[LegacyId] = m.[LegacyId] AND q.[BoardId] = m.[BoardId]
                    ORDER BY c.[Id]) src;

                UPDATE p SET p.[CurriculumPaperId] = (SELECT MIN(c.[Id]) FROM [CurriculumPapers] c WHERE c.[SyllabusId] = p.[CurriculumSyllabusId] AND c.[LegacyId] = p.[CorePaperTypeId])
                FROM [PastPapers] p
                WHERE p.[CorePaperTypeId] > 0 AND p.[CurriculumPaperId] IS NULL AND p.[CurriculumResourceTypeId] IS NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Data only: the added paper types are kept, content points at them.
        }
    }
}
