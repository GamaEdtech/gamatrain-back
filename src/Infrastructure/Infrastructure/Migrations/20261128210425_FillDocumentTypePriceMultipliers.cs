using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FillDocumentTypePriceMultipliers : Migration
    {
        /// <inheritdoc />
        /// <summary>Each copied document type takes its lookup item's current price multiplier where it has none yet, so
        /// prices stay as they are now that every file is priced by its document type, even after the write switch (when
        /// the copy no longer runs). A multiplier of 1, or one that can't be read, stays empty, which is 1.</summary>
        protected override void Up(MigrationBuilder migrationBuilder) =>
            migrationBuilder.Sql("""
                UPDATE d SET d.PriceMultiplier = m.Value
                FROM CurriculumDocumentTypes d
                JOIN LegacyTaxonomyItems i ON i.Id = d.LegacyId
                CROSS APPLY (SELECT TRY_CAST(JSON_VALUE(i.Metadata, '$.price_multiplier') AS decimal(9, 4)) AS Value) m
                WHERE d.PriceMultiplier IS NULL AND ISJSON(i.Metadata) = 1 AND m.Value IS NOT NULL AND m.Value <> 1 AND m.Value BETWEEN 0 AND 10;
                """);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Data only: the multipliers it filled are the ones pricing used before, so there is nothing to undo.
        }
    }
}
