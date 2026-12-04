using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCurriculumContentPlacements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PastPapers_CurriculumBoardId_CurriculumQualificationId_Status_IsDeleted",
                table: "PastPapers");

            migrationBuilder.CreateTable(
                name: "CurriculumContentPlacements",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContentKind = table.Column<byte>(type: "tinyint", nullable: false),
                    ContentId = table.Column<long>(type: "bigint", nullable: false),
                    ViewTopicId = table.Column<int>(type: "int", nullable: false),
                    ViewBoardId = table.Column<int>(type: "int", nullable: false),
                    MasterTopicId = table.Column<int>(type: "int", nullable: false),
                    Source = table.Column<byte>(type: "tinyint", nullable: false),
                    SourceBoardId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CurriculumContentPlacements", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PastPapers_CurriculumBoardId_CurriculumQualificationId_Status_IsDeleted",
                table: "PastPapers",
                columns: new[] { "CurriculumBoardId", "CurriculumQualificationId", "Status", "IsDeleted" })
                .Annotation("SqlServer:Include", new[] { "IsPaper", "CurriculumSyllabusId", "EduYear", "EduMonth", "CurriculumPaperId", "CurriculumResourceTypeId", "CurriculumVariantOptionId", "RefereeScore", "ViewCount", "DownloadCount", "LastModifyDate" });

            migrationBuilder.CreateIndex(
                name: "IX_CurriculumContentPlacements_ContentKind_ContentId",
                table: "CurriculumContentPlacements",
                columns: new[] { "ContentKind", "ContentId" });

            migrationBuilder.CreateIndex(
                name: "IX_CurriculumContentPlacements_ContentKind_ViewBoardId",
                table: "CurriculumContentPlacements",
                columns: new[] { "ContentKind", "ViewBoardId" })
                .Annotation("SqlServer:Include", new[] { "ContentId", "Source", "SourceBoardId" });

            migrationBuilder.CreateIndex(
                name: "IX_CurriculumContentPlacements_ContentKind_ViewTopicId",
                table: "CurriculumContentPlacements",
                columns: new[] { "ContentKind", "ViewTopicId" })
                .Annotation("SqlServer:Include", new[] { "ContentId", "Source", "SourceBoardId" });

            migrationBuilder.CreateIndex(
                name: "IX_CurriculumContentPlacements_MasterTopicId",
                table: "CurriculumContentPlacements",
                column: "MasterTopicId");

            // The rows of every exact link (CurriculumPlacementSync.Build, the same rules): content on a GAMA topic is in each
            // linked topic's list (Master = 1); content on a linked topic is in its GAMA topic's list and in the other boards'
            // linked topics' lists (OtherBoard = 2). Past papers, tutorials and exams only (kinds 0-2).
            migrationBuilder.Sql("""
                WITH TB AS (
                    SELECT t.Id, q.BoardId FROM CurriculumTopics t
                    JOIN CurriculumSyllabus s ON s.Id = t.SyllabusId
                    JOIN CurriculumQualifications q ON q.Id = s.QualificationId),
                L AS (
                    SELECT l.MasterTopicId, l.TopicId, mb.BoardId AS MasterBoard, tb.BoardId AS TopicBoard FROM CurriculumTopicLinks l
                    JOIN TB mb ON mb.Id = l.MasterTopicId
                    JOIN TB tb ON tb.Id = l.TopicId
                    WHERE l.Kind = 0),
                C AS (SELECT ContentKind, ContentId, TopicId FROM CurriculumContentTopics WHERE ContentKind IN (0, 1, 2))
                INSERT INTO CurriculumContentPlacements (ContentKind, ContentId, ViewTopicId, ViewBoardId, MasterTopicId, Source, SourceBoardId)
                SELECT DISTINCT x.ContentKind, x.ContentId, x.ViewTopicId, x.ViewBoardId, x.MasterTopicId, x.Source, x.SourceBoardId FROM (
                    SELECT c.ContentKind, c.ContentId, l.TopicId AS ViewTopicId, l.TopicBoard AS ViewBoardId, l.MasterTopicId, CAST(1 AS tinyint) AS Source, l.MasterBoard AS SourceBoardId
                    FROM C c JOIN L l ON l.MasterTopicId = c.TopicId WHERE l.TopicBoard <> l.MasterBoard
                    UNION ALL
                    SELECT c.ContentKind, c.ContentId, l.MasterTopicId, l.MasterBoard, l.MasterTopicId, CAST(2 AS tinyint), l.TopicBoard
                    FROM C c JOIN L l ON l.TopicId = c.TopicId WHERE l.TopicBoard <> l.MasterBoard
                    UNION ALL
                    SELECT c.ContentKind, c.ContentId, v.TopicId, v.TopicBoard, l.MasterTopicId, CAST(2 AS tinyint), l.TopicBoard
                    FROM C c JOIN L l ON l.TopicId = c.TopicId
                    JOIN L v ON v.MasterTopicId = l.MasterTopicId AND v.TopicId <> l.TopicId AND v.TopicBoard <> l.TopicBoard) x;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CurriculumContentPlacements");

            migrationBuilder.DropIndex(
                name: "IX_PastPapers_CurriculumBoardId_CurriculumQualificationId_Status_IsDeleted",
                table: "PastPapers");

            migrationBuilder.CreateIndex(
                name: "IX_PastPapers_CurriculumBoardId_CurriculumQualificationId_Status_IsDeleted",
                table: "PastPapers",
                columns: new[] { "CurriculumBoardId", "CurriculumQualificationId", "Status", "IsDeleted" });
        }
    }
}
