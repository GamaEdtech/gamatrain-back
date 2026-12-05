using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <summary>
    /// Route 1, phase 5a: content's curriculum keys become real foreign keys, written on every save (<c>CurriculumKeys</c>)
    /// instead of by the 15-minute <c>LinkCurriculumContent</c> job. Adds a paper's resource type, an exam's type, an exam
    /// question's board, level and syllabus and an extra file's document type; recomputes every key from the old ids (2,342
    /// paper, 6,235 variant and 1,683 session keys on production pointed at rows the admin's list saves had made again);
    /// drops topic ids the curriculum has no row for (0, -1, "Array", removed topics) from the topic fields; rebuilds
    /// <c>CurriculumContentTopics</c>, exam questions' too. A curriculum row content uses can no longer be deleted.
    /// </summary>
    public partial class EnforceCurriculumContentKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CurriculumResourceTypeId",
                table: "PastPapers",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CurriculumDocumentTypeId",
                table: "PastPaperFiles",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CurriculumExamTypeId",
                table: "Exams",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CurriculumBoardId",
                table: "ExamQuestions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CurriculumQualificationId",
                table: "ExamQuestions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CurriculumSyllabusId",
                table: "ExamQuestions",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Tutorials_CurriculumBoardId",
                table: "Tutorials",
                column: "CurriculumBoardId");

            migrationBuilder.CreateIndex(
                name: "IX_Tutorials_CurriculumQualificationId",
                table: "Tutorials",
                column: "CurriculumQualificationId");

            migrationBuilder.CreateIndex(
                name: "IX_PastPapers_CurriculumBoardId",
                table: "PastPapers",
                column: "CurriculumBoardId");

            migrationBuilder.CreateIndex(
                name: "IX_PastPapers_CurriculumPaperId",
                table: "PastPapers",
                column: "CurriculumPaperId");

            migrationBuilder.CreateIndex(
                name: "IX_PastPapers_CurriculumQualificationId",
                table: "PastPapers",
                column: "CurriculumQualificationId");

            migrationBuilder.CreateIndex(
                name: "IX_PastPapers_CurriculumResourceTypeId",
                table: "PastPapers",
                column: "CurriculumResourceTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_PastPapers_CurriculumSeriesTypeId",
                table: "PastPapers",
                column: "CurriculumSeriesTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_PastPapers_CurriculumVariantOptionId",
                table: "PastPapers",
                column: "CurriculumVariantOptionId");

            migrationBuilder.CreateIndex(
                name: "IX_PastPaperFiles_CurriculumDocumentTypeId",
                table: "PastPaperFiles",
                column: "CurriculumDocumentTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_Exams_CurriculumBoardId",
                table: "Exams",
                column: "CurriculumBoardId");

            migrationBuilder.CreateIndex(
                name: "IX_Exams_CurriculumExamTypeId",
                table: "Exams",
                column: "CurriculumExamTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_Exams_CurriculumQualificationId",
                table: "Exams",
                column: "CurriculumQualificationId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamQuestions_CurriculumBoardId",
                table: "ExamQuestions",
                column: "CurriculumBoardId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamQuestions_CurriculumQualificationId",
                table: "ExamQuestions",
                column: "CurriculumQualificationId");

            migrationBuilder.CreateIndex(
                name: "IX_ExamQuestions_CurriculumSyllabusId",
                table: "ExamQuestions",
                column: "CurriculumSyllabusId");

            // Every key is recomputed from the old ids before the foreign keys are added, so they hold.
            migrationBuilder.Sql("""
                SET QUOTED_IDENTIFIER ON;

                -- Topic ids the curriculum has no row for (junk such as 0, -1, "Array", or a removed topic) leave the content's topic field.
                UPDATE x SET x.[CoreTopicIds] = c.[Kept]
                FROM [PastPapers] x
                CROSS APPLY (SELECT STRING_AGG(s.[value], '+') WITHIN GROUP (ORDER BY s.[ordinal]) AS [Kept]
                    FROM STRING_SPLIT(x.[CoreTopicIds], '+', 1) s
                    WHERE EXISTS (SELECT 1 FROM [CurriculumTopics] t WHERE t.[LegacyId] = TRY_CAST(s.[value] AS int))) c
                WHERE x.[CoreTopicIds] IS NOT NULL AND ISNULL(c.[Kept], '') <> x.[CoreTopicIds];
                UPDATE x SET x.[CoreTopicIds] = c.[Kept]
                FROM [Tutorials] x
                CROSS APPLY (SELECT STRING_AGG(s.[value], '+') WITHIN GROUP (ORDER BY s.[ordinal]) AS [Kept]
                    FROM STRING_SPLIT(x.[CoreTopicIds], '+', 1) s
                    WHERE EXISTS (SELECT 1 FROM [CurriculumTopics] t WHERE t.[LegacyId] = TRY_CAST(s.[value] AS int))) c
                WHERE x.[CoreTopicIds] IS NOT NULL AND ISNULL(c.[Kept], '') <> x.[CoreTopicIds];
                UPDATE x SET x.[CoreTopicIds] = c.[Kept]
                FROM [Exams] x
                CROSS APPLY (SELECT STRING_AGG(s.[value], '+') WITHIN GROUP (ORDER BY s.[ordinal]) AS [Kept]
                    FROM STRING_SPLIT(x.[CoreTopicIds], '+', 1) s
                    WHERE EXISTS (SELECT 1 FROM [CurriculumTopics] t WHERE t.[LegacyId] = TRY_CAST(s.[value] AS int))) c
                WHERE x.[CoreTopicIds] IS NOT NULL AND ISNULL(c.[Kept], '') <> x.[CoreTopicIds];
                UPDATE x SET x.[CoreTopicIds] = c.[Kept]
                FROM [ExamQuestions] x
                CROSS APPLY (SELECT STRING_AGG(s.[value], '+') WITHIN GROUP (ORDER BY s.[ordinal]) AS [Kept]
                    FROM STRING_SPLIT(x.[CoreTopicIds], '+', 1) s
                    WHERE EXISTS (SELECT 1 FROM [CurriculumTopics] t WHERE t.[LegacyId] = TRY_CAST(s.[value] AS int))) c
                WHERE x.[CoreTopicIds] IS NOT NULL AND ISNULL(c.[Kept], '') <> x.[CoreTopicIds];

                -- Every key again from the old ids, as a save writes them (CurriculumKeys); this also clears keys left pointing at rows
                -- the admin's list saves made again.
                UPDATE x SET
                    x.[CurriculumBoardId] = (SELECT MIN(c.[Id]) FROM [CurriculumBoards] c WHERE c.[LegacyId] = x.[CoreBoardId]),
                    x.[CurriculumQualificationId] = (SELECT MIN(c.[Id]) FROM [CurriculumQualifications] c WHERE c.[LegacyId] = x.[CoreGradeId]),
                    x.[CurriculumSyllabusId] = (SELECT MIN(c.[Id]) FROM [CurriculumSyllabus] c WHERE c.[LegacyId] = x.[CoreSubjectId])
                FROM [PastPapers] x;
                UPDATE x SET
                    x.[CurriculumPaperId] = (SELECT MIN(c.[Id]) FROM [CurriculumPapers] c WHERE c.[SyllabusId] = x.[CurriculumSyllabusId] AND c.[LegacyId] = x.[CorePaperTypeId]),
                    x.[CurriculumVariantOptionId] = (SELECT MIN(o.[Id]) FROM [CurriculumVariantOptions] o JOIN [CurriculumVariantKinds] k ON k.[Id] = o.[VariantKindId]
                        WHERE k.[BoardId] = x.[CurriculumBoardId] AND o.[LegacyId] = x.[Variant]),
                    x.[CurriculumSeriesTypeId] = COALESCE(
                        (SELECT MIN(s.[Id]) FROM [CurriculumSeriesTypes] s WHERE s.[QualificationId] = x.[CurriculumQualificationId]
                            AND ',' + REPLACE(s.[Months], ' ', '') + ',' LIKE '%,' + CAST(x.[EduMonth] AS varchar(3)) + ',%'),
                        (SELECT MIN(s.[Id]) FROM [CurriculumSeriesTypes] s JOIN [CurriculumQualifications] q ON q.[Id] = x.[CurriculumQualificationId]
                            WHERE s.[QualificationId] IS NULL AND s.[BoardId] = q.[BoardId]
                            AND ',' + REPLACE(s.[Months], ' ', '') + ',' LIKE '%,' + CAST(x.[EduMonth] AS varchar(3)) + ',%'))
                FROM [PastPapers] x;
                UPDATE x SET x.[CurriculumResourceTypeId] = CASE WHEN x.[CurriculumPaperId] IS NULL
                    THEN (SELECT MIN(c.[Id]) FROM [CurriculumResourceTypes] c WHERE c.[LegacyId] = x.[CorePaperTypeId]) END
                FROM [PastPapers] x;
                UPDATE x SET
                    x.[CurriculumBoardId] = (SELECT MIN(c.[Id]) FROM [CurriculumBoards] c WHERE c.[LegacyId] = x.[CoreBoardId]),
                    x.[CurriculumQualificationId] = (SELECT MIN(c.[Id]) FROM [CurriculumQualifications] c WHERE c.[LegacyId] = x.[CoreGradeId]),
                    x.[CurriculumSyllabusId] = (SELECT MIN(c.[Id]) FROM [CurriculumSyllabus] c WHERE c.[LegacyId] = x.[CoreSubjectId])
                FROM [Tutorials] x;
                UPDATE x SET
                    x.[CurriculumBoardId] = (SELECT MIN(c.[Id]) FROM [CurriculumBoards] c WHERE c.[LegacyId] = x.[CoreBoardId]),
                    x.[CurriculumQualificationId] = (SELECT MIN(c.[Id]) FROM [CurriculumQualifications] c WHERE c.[LegacyId] = x.[CoreGradeId]),
                    x.[CurriculumSyllabusId] = (SELECT MIN(c.[Id]) FROM [CurriculumSyllabus] c WHERE c.[LegacyId] = x.[CoreSubjectId]),
                    x.[CurriculumExamTypeId] = (SELECT MIN(c.[Id]) FROM [CurriculumExamTypes] c WHERE c.[LegacyId] = x.[CoreExamTypeId])
                FROM [Exams] x;
                UPDATE x SET
                    x.[CurriculumBoardId] = (SELECT MIN(c.[Id]) FROM [CurriculumBoards] c WHERE c.[LegacyId] = x.[CoreBoardId]),
                    x.[CurriculumQualificationId] = (SELECT MIN(c.[Id]) FROM [CurriculumQualifications] c WHERE c.[LegacyId] = x.[CoreGradeId]),
                    x.[CurriculumSyllabusId] = (SELECT MIN(c.[Id]) FROM [CurriculumSyllabus] c WHERE c.[LegacyId] = x.[CoreSubjectId])
                FROM [ExamQuestions] x;
                UPDATE x SET x.[CurriculumDocumentTypeId] = (SELECT MIN(c.[Id]) FROM [CurriculumDocumentTypes] c WHERE c.[LegacyId] = x.[CoreTypeId])
                FROM [PastPaperFiles] x;

                -- Every content row's topics again (exam questions' for the first time).
                DELETE FROM [CurriculumContentTopics];
                INSERT INTO [CurriculumContentTopics] ([ContentKind], [ContentId], [TopicId])
                SELECT DISTINCT u.[Kind], u.[Id], t.[TopicId]
                FROM (
                    SELECT CAST(0 AS tinyint) AS [Kind], x.[Id], x.[CoreTopicIds] FROM [PastPapers] x WHERE x.[CoreTopicIds] IS NOT NULL
                    UNION ALL SELECT 1, x.[Id], x.[CoreTopicIds] FROM [Tutorials] x WHERE x.[CoreTopicIds] IS NOT NULL
                    UNION ALL SELECT 2, x.[Id], x.[CoreTopicIds] FROM [Exams] x WHERE x.[CoreTopicIds] IS NOT NULL
                    UNION ALL SELECT 3, x.[Id], x.[CoreTopicIds] FROM [ExamQuestions] x WHERE x.[CoreTopicIds] IS NOT NULL) u
                CROSS APPLY STRING_SPLIT(u.[CoreTopicIds], '+') s
                JOIN (SELECT [LegacyId], MIN([Id]) AS [TopicId] FROM [CurriculumTopics] WHERE [LegacyId] IS NOT NULL GROUP BY [LegacyId]) t
                    ON t.[LegacyId] = TRY_CAST(s.[value] AS int);
                """);

            migrationBuilder.AddForeignKey(
                name: "FK_ExamQuestions_CurriculumBoards_CurriculumBoardId",
                table: "ExamQuestions",
                column: "CurriculumBoardId",
                principalTable: "CurriculumBoards",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_ExamQuestions_CurriculumQualifications_CurriculumQualificationId",
                table: "ExamQuestions",
                column: "CurriculumQualificationId",
                principalTable: "CurriculumQualifications",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_ExamQuestions_CurriculumSyllabus_CurriculumSyllabusId",
                table: "ExamQuestions",
                column: "CurriculumSyllabusId",
                principalTable: "CurriculumSyllabus",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Exams_CurriculumBoards_CurriculumBoardId",
                table: "Exams",
                column: "CurriculumBoardId",
                principalTable: "CurriculumBoards",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Exams_CurriculumExamTypes_CurriculumExamTypeId",
                table: "Exams",
                column: "CurriculumExamTypeId",
                principalTable: "CurriculumExamTypes",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Exams_CurriculumQualifications_CurriculumQualificationId",
                table: "Exams",
                column: "CurriculumQualificationId",
                principalTable: "CurriculumQualifications",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Exams_CurriculumSyllabus_CurriculumSyllabusId",
                table: "Exams",
                column: "CurriculumSyllabusId",
                principalTable: "CurriculumSyllabus",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_PastPaperFiles_CurriculumDocumentTypes_CurriculumDocumentTypeId",
                table: "PastPaperFiles",
                column: "CurriculumDocumentTypeId",
                principalTable: "CurriculumDocumentTypes",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_PastPapers_CurriculumBoards_CurriculumBoardId",
                table: "PastPapers",
                column: "CurriculumBoardId",
                principalTable: "CurriculumBoards",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_PastPapers_CurriculumPapers_CurriculumPaperId",
                table: "PastPapers",
                column: "CurriculumPaperId",
                principalTable: "CurriculumPapers",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_PastPapers_CurriculumQualifications_CurriculumQualificationId",
                table: "PastPapers",
                column: "CurriculumQualificationId",
                principalTable: "CurriculumQualifications",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_PastPapers_CurriculumResourceTypes_CurriculumResourceTypeId",
                table: "PastPapers",
                column: "CurriculumResourceTypeId",
                principalTable: "CurriculumResourceTypes",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_PastPapers_CurriculumSeriesTypes_CurriculumSeriesTypeId",
                table: "PastPapers",
                column: "CurriculumSeriesTypeId",
                principalTable: "CurriculumSeriesTypes",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_PastPapers_CurriculumSyllabus_CurriculumSyllabusId",
                table: "PastPapers",
                column: "CurriculumSyllabusId",
                principalTable: "CurriculumSyllabus",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_PastPapers_CurriculumVariantOptions_CurriculumVariantOptionId",
                table: "PastPapers",
                column: "CurriculumVariantOptionId",
                principalTable: "CurriculumVariantOptions",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Tutorials_CurriculumBoards_CurriculumBoardId",
                table: "Tutorials",
                column: "CurriculumBoardId",
                principalTable: "CurriculumBoards",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Tutorials_CurriculumQualifications_CurriculumQualificationId",
                table: "Tutorials",
                column: "CurriculumQualificationId",
                principalTable: "CurriculumQualifications",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Tutorials_CurriculumSyllabus_CurriculumSyllabusId",
                table: "Tutorials",
                column: "CurriculumSyllabusId",
                principalTable: "CurriculumSyllabus",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ExamQuestions_CurriculumBoards_CurriculumBoardId",
                table: "ExamQuestions");

            migrationBuilder.DropForeignKey(
                name: "FK_ExamQuestions_CurriculumQualifications_CurriculumQualificationId",
                table: "ExamQuestions");

            migrationBuilder.DropForeignKey(
                name: "FK_ExamQuestions_CurriculumSyllabus_CurriculumSyllabusId",
                table: "ExamQuestions");

            migrationBuilder.DropForeignKey(
                name: "FK_Exams_CurriculumBoards_CurriculumBoardId",
                table: "Exams");

            migrationBuilder.DropForeignKey(
                name: "FK_Exams_CurriculumExamTypes_CurriculumExamTypeId",
                table: "Exams");

            migrationBuilder.DropForeignKey(
                name: "FK_Exams_CurriculumQualifications_CurriculumQualificationId",
                table: "Exams");

            migrationBuilder.DropForeignKey(
                name: "FK_Exams_CurriculumSyllabus_CurriculumSyllabusId",
                table: "Exams");

            migrationBuilder.DropForeignKey(
                name: "FK_PastPaperFiles_CurriculumDocumentTypes_CurriculumDocumentTypeId",
                table: "PastPaperFiles");

            migrationBuilder.DropForeignKey(
                name: "FK_PastPapers_CurriculumBoards_CurriculumBoardId",
                table: "PastPapers");

            migrationBuilder.DropForeignKey(
                name: "FK_PastPapers_CurriculumPapers_CurriculumPaperId",
                table: "PastPapers");

            migrationBuilder.DropForeignKey(
                name: "FK_PastPapers_CurriculumQualifications_CurriculumQualificationId",
                table: "PastPapers");

            migrationBuilder.DropForeignKey(
                name: "FK_PastPapers_CurriculumResourceTypes_CurriculumResourceTypeId",
                table: "PastPapers");

            migrationBuilder.DropForeignKey(
                name: "FK_PastPapers_CurriculumSeriesTypes_CurriculumSeriesTypeId",
                table: "PastPapers");

            migrationBuilder.DropForeignKey(
                name: "FK_PastPapers_CurriculumSyllabus_CurriculumSyllabusId",
                table: "PastPapers");

            migrationBuilder.DropForeignKey(
                name: "FK_PastPapers_CurriculumVariantOptions_CurriculumVariantOptionId",
                table: "PastPapers");

            migrationBuilder.DropForeignKey(
                name: "FK_Tutorials_CurriculumBoards_CurriculumBoardId",
                table: "Tutorials");

            migrationBuilder.DropForeignKey(
                name: "FK_Tutorials_CurriculumQualifications_CurriculumQualificationId",
                table: "Tutorials");

            migrationBuilder.DropForeignKey(
                name: "FK_Tutorials_CurriculumSyllabus_CurriculumSyllabusId",
                table: "Tutorials");

            migrationBuilder.DropIndex(
                name: "IX_Tutorials_CurriculumBoardId",
                table: "Tutorials");

            migrationBuilder.DropIndex(
                name: "IX_Tutorials_CurriculumQualificationId",
                table: "Tutorials");

            migrationBuilder.DropIndex(
                name: "IX_PastPapers_CurriculumBoardId",
                table: "PastPapers");

            migrationBuilder.DropIndex(
                name: "IX_PastPapers_CurriculumPaperId",
                table: "PastPapers");

            migrationBuilder.DropIndex(
                name: "IX_PastPapers_CurriculumQualificationId",
                table: "PastPapers");

            migrationBuilder.DropIndex(
                name: "IX_PastPapers_CurriculumResourceTypeId",
                table: "PastPapers");

            migrationBuilder.DropIndex(
                name: "IX_PastPapers_CurriculumSeriesTypeId",
                table: "PastPapers");

            migrationBuilder.DropIndex(
                name: "IX_PastPapers_CurriculumVariantOptionId",
                table: "PastPapers");

            migrationBuilder.DropIndex(
                name: "IX_PastPaperFiles_CurriculumDocumentTypeId",
                table: "PastPaperFiles");

            migrationBuilder.DropIndex(
                name: "IX_Exams_CurriculumBoardId",
                table: "Exams");

            migrationBuilder.DropIndex(
                name: "IX_Exams_CurriculumExamTypeId",
                table: "Exams");

            migrationBuilder.DropIndex(
                name: "IX_Exams_CurriculumQualificationId",
                table: "Exams");

            migrationBuilder.DropIndex(
                name: "IX_ExamQuestions_CurriculumBoardId",
                table: "ExamQuestions");

            migrationBuilder.DropIndex(
                name: "IX_ExamQuestions_CurriculumQualificationId",
                table: "ExamQuestions");

            migrationBuilder.DropIndex(
                name: "IX_ExamQuestions_CurriculumSyllabusId",
                table: "ExamQuestions");

            migrationBuilder.DropColumn(
                name: "CurriculumResourceTypeId",
                table: "PastPapers");

            migrationBuilder.DropColumn(
                name: "CurriculumDocumentTypeId",
                table: "PastPaperFiles");

            migrationBuilder.DropColumn(
                name: "CurriculumExamTypeId",
                table: "Exams");

            migrationBuilder.DropColumn(
                name: "CurriculumBoardId",
                table: "ExamQuestions");

            migrationBuilder.DropColumn(
                name: "CurriculumQualificationId",
                table: "ExamQuestions");

            migrationBuilder.DropColumn(
                name: "CurriculumSyllabusId",
                table: "ExamQuestions");
        }
    }
}
