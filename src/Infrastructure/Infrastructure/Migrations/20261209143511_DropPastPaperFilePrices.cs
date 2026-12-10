using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class DropPastPaperFilePrices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // A type still without a base price takes, once more, today's price of the format its files are in (as
            // AddDocumentTypeBasePrice did: PDF for the question paper and mark scheme, Word for the Word file, an extra file
            // type's most common format); a type with no files yet the PDF price, the format nearly every file is in. With
            // that, no price depends on the old format list any more, and it goes.
            migrationBuilder.Sql("""
                WITH Formats AS (
                    SELECT d.Id, Ext = ISNULL(CASE d.Code WHEN 'qp' THEN 'pdf' WHEN 'ms' THEN 'pdf' WHEN 'qpw' THEN 'docx' ELSE (
                        SELECT TOP 1 e.Ext FROM PastPaperFiles f
                        CROSS APPLY (SELECT Ext = LOWER(RIGHT(f.Path, CHARINDEX('.', REVERSE(f.Path)) - 1))) e
                        WHERE f.Kind = 4 AND f.Size > 0 AND f.CurriculumDocumentTypeId = d.Id AND CHARINDEX('.', f.Path) > 0
                        GROUP BY e.Ext ORDER BY COUNT(*) DESC, e.Ext) END, 'pdf')
                    FROM CurriculumDocumentTypes d
                    WHERE d.BasePrice IS NULL)
                UPDATE d SET d.BasePrice = ISNULL((
                        SELECT TOP 1 p.BasePrice FROM PastPaperFilePrices p
                        WHERE p.CoreType = 1 AND ',' + REPLACE(p.Extensions, ' ', '') + ',' LIKE '%,' + x.Ext + ',%'
                        ORDER BY p.Id DESC), 0)
                FROM CurriculumDocumentTypes d
                JOIN Formats x ON x.Id = d.Id;
                """);

            migrationBuilder.DropTable(
                name: "PastPaperFilePrices");

            migrationBuilder.AlterColumn<int>(
                name: "BasePrice",
                table: "CurriculumDocumentTypes",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "BasePrice",
                table: "CurriculumDocumentTypes",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.CreateTable(
                name: "PastPaperFilePrices",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false),
                    BasePrice = table.Column<int>(type: "int", nullable: false),
                    CorePaperTypeId = table.Column<int>(type: "int", nullable: false),
                    CoreType = table.Column<byte>(type: "tinyint", nullable: false),
                    Extensions = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: false),
                    SyncDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PastPaperFilePrices", x => x.Id);
                });
        }
    }
}
