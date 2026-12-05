using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <summary>
    /// Two test papers with typed-in junk titles (36457, published, and 36459, a draft) were filed under Cambridge with
    /// another board's paper type (Edexcel's "Unit 1", AQA's "Paper 2"), so the curriculum copy gave a Cambridge syllabus a
    /// "Unit 1" and a second "Paper 2", which Cambridge's paper filter showed once the lists came from the curriculum. The two
    /// papers are deleted (soft, as an admin delete does) and the two stray paper rows removed.
    /// </summary>
    public partial class RemoveJunkCambridgePaperTypes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                SET QUOTED_IDENTIFIER ON;

                UPDATE [PastPapers] SET [IsDeleted] = 1, [CurriculumPaperId] = NULL
                WHERE ([Id] = 36457 AND [Title] = N'sdfsdfsdfsd') OR ([Id] = 36459 AND [Title] = N'sfsdfsfsdfsfsdfsfsdf');

                DELETE p FROM [CurriculumPapers] p
                JOIN [CurriculumSyllabus] s ON s.[Id] = p.[SyllabusId]
                JOIN [CurriculumQualifications] q ON q.[Id] = s.[QualificationId]
                JOIN [CurriculumBoards] b ON b.[Id] = q.[BoardId]
                WHERE b.[LegacyId] = 6627 AND p.[LegacyId] IN (6704, 7181)
                    AND NOT EXISTS (SELECT 1 FROM [PastPapers] x WHERE x.[CurriculumPaperId] = p.[Id]);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Data only: the junk papers stay deleted (an admin can restore them) and the stray rows are not made again.
        }
    }
}
