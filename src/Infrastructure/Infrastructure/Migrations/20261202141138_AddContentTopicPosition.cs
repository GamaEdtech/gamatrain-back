using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <summary>
    /// A content topic's place among the content's topics as saved (<c>CurriculumContentTopics.Position</c>, from 1), so the
    /// API can print the "+"-joined topic field from the curriculum once the old column goes (route 1, phase 5b). Filled from
    /// the order of each row's <c>CoreTopicIds</c>.
    /// </summary>
    public partial class AddContentTopicPosition : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Position",
                table: "CurriculumContentTopics",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.Sql("""
                SET QUOTED_IDENTIFIER ON;

                WITH [Fields] AS (
                    SELECT CAST(0 AS tinyint) AS [Kind], [Id], [CoreTopicIds] FROM [PastPapers] WHERE [CoreTopicIds] IS NOT NULL
                    UNION ALL SELECT 1, [Id], [CoreTopicIds] FROM [Tutorials] WHERE [CoreTopicIds] IS NOT NULL
                    UNION ALL SELECT 2, [Id], [CoreTopicIds] FROM [Exams] WHERE [CoreTopicIds] IS NOT NULL
                    UNION ALL SELECT 3, [Id], [CoreTopicIds] FROM [ExamQuestions] WHERE [CoreTopicIds] IS NOT NULL),
                [Places] AS (
                    SELECT f.[Kind], f.[Id], t.[TopicId], MIN(s.[ordinal]) AS [Ordinal]
                    FROM [Fields] f
                    CROSS APPLY STRING_SPLIT(f.[CoreTopicIds], '+', 1) s
                    JOIN (SELECT [LegacyId], MIN([Id]) AS [TopicId] FROM [CurriculumTopics] WHERE [LegacyId] IS NOT NULL GROUP BY [LegacyId]) t
                        ON t.[LegacyId] = TRY_CAST(s.[value] AS int)
                    GROUP BY f.[Kind], f.[Id], t.[TopicId]),
                [Ranked] AS (
                    SELECT [Kind], [Id], [TopicId], ROW_NUMBER() OVER (PARTITION BY [Kind], [Id] ORDER BY [Ordinal]) AS [Position] FROM [Places])
                UPDATE c SET c.[Position] = r.[Position]
                FROM [CurriculumContentTopics] c
                JOIN [Ranked] r ON r.[Kind] = c.[ContentKind] AND r.[Id] = c.[ContentId] AND r.[TopicId] = c.[TopicId];
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Position",
                table: "CurriculumContentTopics");
        }
    }
}
