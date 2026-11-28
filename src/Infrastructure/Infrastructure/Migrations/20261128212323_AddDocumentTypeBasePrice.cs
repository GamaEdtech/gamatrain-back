using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddDocumentTypeBasePrice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BasePrice",
                table: "CurriculumDocumentTypes",
                type: "int",
                nullable: true);

            // The question paper's Word file gets its own document type, since a file is priced by its type.
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM CurriculumDocumentTypes WHERE Code = 'qpw')
                    INSERT INTO CurriculumDocumentTypes (Code, Name, ShortLabel, ListOrder) VALUES ('qpw', 'Question paper (Word)', 'QP (Word)', -2);
                """);

            // Each type's base price is today's price of the format its files are in: PDF for the question paper and mark scheme,
            // Word for the Word file, and an extra file type's most common format (from the file's path, as pricing reads it). A format with no price is free (0); the later
            // row for an extension wins, as in the price rule.
            migrationBuilder.Sql("""
                WITH Formats AS (
                    SELECT d.Id, Ext = CASE d.Code WHEN 'qp' THEN 'pdf' WHEN 'ms' THEN 'pdf' WHEN 'qpw' THEN 'docx' ELSE (
                        SELECT TOP 1 e.Ext FROM PastPaperFiles f
                        CROSS APPLY (SELECT Ext = LOWER(RIGHT(f.Path, CHARINDEX('.', REVERSE(f.Path)) - 1))) e
                        WHERE f.Kind = 4 AND f.Size > 0 AND f.CoreTypeId = d.LegacyId AND CHARINDEX('.', f.Path) > 0
                        GROUP BY e.Ext ORDER BY COUNT(*) DESC, e.Ext) END
                    FROM CurriculumDocumentTypes d
                    WHERE d.BasePrice IS NULL)
                UPDATE d SET d.BasePrice = ISNULL((
                        SELECT TOP 1 p.BasePrice FROM PastPaperFilePrices p
                        WHERE p.CoreType = 1 AND ',' + REPLACE(p.Extensions, ' ', '') + ',' LIKE '%,' + x.Ext + ',%'
                        ORDER BY p.Id DESC), 0)
                FROM CurriculumDocumentTypes d
                JOIN Formats x ON x.Id = d.Id
                WHERE x.Ext IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BasePrice",
                table: "CurriculumDocumentTypes");
        }
    }
}
