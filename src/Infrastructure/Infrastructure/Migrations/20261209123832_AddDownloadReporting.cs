using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDownloadReporting : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BoardId",
                table: "ContentPurchases",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ClassificationId",
                table: "ContentPurchases",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FileType",
                table: "ContentPurchases",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: true);

            // Native past-paper sales predate the traffic table. Use the catalog available at migration time for those purchases.
            migrationBuilder.Sql("""
                UPDATE purchase
                SET BoardId = board.LegacyId,
                    ClassificationId = COALESCE(paperType.LegacyId, resourceType.LegacyId),
                    FileType = CASE
                        WHEN purchase.Variant IN (N'Question', N'QuestionWord') THEN N'question-paper'
                        WHEN purchase.Variant = N'Answer' THEN N'mark-scheme'
                        WHEN documentType.LegacyId IS NOT NULL THEN CONCAT(N'extra:', documentType.LegacyId)
                        ELSE N'other'
                    END
                FROM dbo.ContentPurchases AS purchase
                LEFT JOIN dbo.PastPapers AS paper ON paper.Id = purchase.ContentId
                LEFT JOIN dbo.CurriculumBoards AS board ON board.Id = paper.CurriculumBoardId AND board.LegacyId > 0
                LEFT JOIN dbo.CurriculumPapers AS paperType ON paperType.Id = paper.CurriculumPaperId AND paperType.LegacyId > 0
                LEFT JOIN dbo.CurriculumResourceTypes AS resourceType ON resourceType.Id = paper.CurriculumResourceTypeId AND resourceType.LegacyId > 0
                LEFT JOIN dbo.PastPaperFiles AS paperFile ON purchase.Variant LIKE N'Extra:%'
                    AND paperFile.PastPaperId = paper.Id
                    AND paperFile.CoreExtraFileId = TRY_CONVERT(bigint, SUBSTRING(purchase.Variant, 7, 50))
                LEFT JOIN dbo.CurriculumDocumentTypes AS documentType
                    ON documentType.Id = paperFile.CurriculumDocumentTypeId AND documentType.LegacyId > 0
                WHERE purchase.ContentType = 3 AND purchase.PaidBy IN (0, 1);
                """);

            migrationBuilder.CreateTable(
                name: "FileDownloadEvents",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ContentType = table.Column<byte>(type: "tinyint", nullable: false),
                    ContentId = table.Column<long>(type: "bigint", nullable: false),
                    Variant = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    ContentTitle = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    BoardId = table.Column<int>(type: "int", nullable: true),
                    ClassificationId = table.Column<int>(type: "int", nullable: true),
                    Classification = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    FileType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    FileTypeName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: false),
                    PaymentSource = table.Column<byte>(type: "tinyint", nullable: false),
                    Channel = table.Column<byte>(type: "tinyint", nullable: false),
                    PurchaseId = table.Column<long>(type: "bigint", nullable: true),
                    CreationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FileDownloadEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FileDownloadEvents_ContentPurchases_PurchaseId",
                        column: x => x.PurchaseId,
                        principalTable: "ContentPurchases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ContentPurchases_ContentType_CreationDate",
                table: "ContentPurchases",
                columns: new[] { "ContentType", "CreationDate" })
                .Annotation("SqlServer:Include", new[] { "ContentId", "Variant", "PaidBy", "Points", "BoardId", "ClassificationId", "FileType" });

            migrationBuilder.CreateIndex(
                name: "IX_FileDownloadEvents_ContentType_CreationDate_Id",
                table: "FileDownloadEvents",
                columns: new[] { "ContentType", "CreationDate", "Id" })
                .Annotation("SqlServer:Include", new[] { "ContentId", "BoardId", "ClassificationId", "FileType", "FileTypeName", "PaymentSource", "Channel" });

            migrationBuilder.CreateIndex(
                name: "IX_FileDownloadEvents_PurchaseId",
                table: "FileDownloadEvents",
                column: "PurchaseId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FileDownloadEvents");

            migrationBuilder.DropIndex(
                name: "IX_ContentPurchases_ContentType_CreationDate",
                table: "ContentPurchases");

            migrationBuilder.DropColumn(
                name: "BoardId",
                table: "ContentPurchases");

            migrationBuilder.DropColumn(
                name: "ClassificationId",
                table: "ContentPurchases");

            migrationBuilder.DropColumn(
                name: "FileType",
                table: "ContentPurchases");
        }
    }
}
