using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDownloadReportPaymentAndBoard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FileDownloadEvents_CreationDate_Id",
                table: "FileDownloadEvents");

            migrationBuilder.AddColumn<int>(
                name: "BoardId",
                table: "FileDownloadEvents",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "PaymentSource",
                table: "FileDownloadEvents",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            // The original rows only identify positive Gems charges. Zero Gems leaves the source unknown.
            migrationBuilder.Sql("""
                UPDATE [FileDownloadEvents]
                SET [PaymentSource] = 3
                WHERE [GemsPaid] > 0;

                UPDATE download
                SET [BoardId] = board.[LegacyId]
                FROM [FileDownloadEvents] AS download
                INNER JOIN [PastPapers] AS paper ON paper.[Id] = download.[PaperId]
                INNER JOIN [CurriculumBoards] AS board ON board.[Id] = paper.[CurriculumBoardId]
                WHERE board.[LegacyId] > 0;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_FileDownloadEvents_CreationDate_Id",
                table: "FileDownloadEvents",
                columns: new[] { "CreationDate", "Id" })
                .Annotation("SqlServer:Include", new[] { "PaperId", "BoardId", "ClassificationId", "FileType", "FileTypeName", "PaymentSource", "GemsPaid" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FileDownloadEvents_CreationDate_Id",
                table: "FileDownloadEvents");

            migrationBuilder.DropColumn(
                name: "BoardId",
                table: "FileDownloadEvents");

            migrationBuilder.DropColumn(
                name: "PaymentSource",
                table: "FileDownloadEvents");

            migrationBuilder.CreateIndex(
                name: "IX_FileDownloadEvents_CreationDate_Id",
                table: "FileDownloadEvents",
                columns: new[] { "CreationDate", "Id" });
        }
    }
}
