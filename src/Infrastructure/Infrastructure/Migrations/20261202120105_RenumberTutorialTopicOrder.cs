using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <summary>
    /// A tutorial's <c>TopicOrder</c> (its last topic's place, which orders tutorials by topic) came from the old lookup list's
    /// order; a save now takes the topic's place in the curriculum's list (a unit, then its chapters, numbered from 1). Every
    /// tutorial is numbered again the same way, so old and newly saved tutorials sort together. The order within a subject
    /// is unchanged: the old list and the curriculum list have the same sequence for every subject.
    /// </summary>
    public partial class RenumberTutorialTopicOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                SET QUOTED_IDENTIFIER ON;

                WITH [Places] AS (
                    SELECT t.[LegacyId],
                        ROW_NUMBER() OVER (PARTITION BY t.[SyllabusId] ORDER BY ISNULL(u.[ListOrder], t.[ListOrder]), ISNULL(u.[Id], t.[Id]),
                            CASE WHEN t.[ParentTopicId] IS NULL THEN 0 ELSE 1 END, t.[ListOrder], t.[Id]) AS [Place]
                    FROM [CurriculumTopics] t
                    LEFT JOIN [CurriculumTopics] u ON u.[Id] = t.[ParentTopicId]
                    WHERE t.[LegacyId] IS NOT NULL),
                [LastTopics] AS (
                    SELECT x.[Id], TRY_CAST(s.[value] AS int) AS [Topic], ROW_NUMBER() OVER (PARTITION BY x.[Id] ORDER BY s.[ordinal] DESC) AS [Row]
                    FROM [Tutorials] x
                    CROSS APPLY STRING_SPLIT(x.[CoreTopicIds], '+', 1) s
                    WHERE x.[CoreTopicIds] IS NOT NULL AND x.[CoreTopicIds] <> '')
                UPDATE x SET x.[TopicOrder] = p.[Place]
                FROM [Tutorials] x
                JOIN [LastTopics] l ON l.[Id] = x.[Id] AND l.[Row] = 1
                JOIN [Places] p ON p.[LegacyId] = l.[Topic];
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo: the old numbering was gama-api's list order, which isn't kept anywhere to restore.
        }
    }
}
