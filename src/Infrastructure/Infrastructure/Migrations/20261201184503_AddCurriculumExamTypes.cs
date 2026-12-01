using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCurriculumExamTypes : Migration
    {
        /// <inheritdoc />
        /// <summary>The exam types get a curriculum table, filled from the lookup list, so the lookup lists can be dropped later.</summary>
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CurriculumExamTypes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LegacyId = table.Column<int>(type: "int", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ListOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CurriculumExamTypes", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CurriculumExamTypes_LegacyId",
                table: "CurriculumExamTypes",
                column: "LegacyId",
                unique: true,
                filter: "[LegacyId] IS NOT NULL");

            // gama-api's exam types (lookup list 22), the one list the curriculum copy never brought over: each keeps its id,
            // which exams store. Deleted ones only when an exam still uses them.
            migrationBuilder.Sql("""
                INSERT INTO CurriculumExamTypes (LegacyId, Name, ListOrder)
                SELECT i.Id, LEFT(LTRIM(RTRIM(i.Title)), 200), i.ListOrder
                FROM LegacyTaxonomyItems i
                WHERE i.Kind = 22 AND NULLIF(LTRIM(RTRIM(i.Title)), '') IS NOT NULL
                  AND (i.IsDeleted = 0 OR EXISTS (SELECT 1 FROM Exams e WHERE e.CoreExamTypeId = i.Id))
                  AND NOT EXISTS (SELECT 1 FROM CurriculumExamTypes t WHERE t.LegacyId = i.Id);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CurriculumExamTypes");
        }
    }
}
