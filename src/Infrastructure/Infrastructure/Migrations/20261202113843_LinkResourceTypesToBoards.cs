using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <summary>
    /// The website's classification list now comes from the curriculum (route 1, phase 2), which had no link between a board
    /// and the resource types it offers: <c>CurriculumBoardResourceTypes</c> holds it, filled from the old lookup list's parents
    /// and from the boards whose papers use each type. And the variant "nv" (7813), which only ever meant "no variant" and has
    /// no curriculum row, becomes no variant on the papers that carry it.
    /// </summary>
    public partial class LinkResourceTypesToBoards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CurriculumBoardResourceTypes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BoardId = table.Column<int>(type: "int", nullable: false),
                    ResourceTypeId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CurriculumBoardResourceTypes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CurriculumBoardResourceTypes_CurriculumBoards_BoardId",
                        column: x => x.BoardId,
                        principalTable: "CurriculumBoards",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CurriculumBoardResourceTypes_CurriculumResourceTypes_ResourceTypeId",
                        column: x => x.ResourceTypeId,
                        principalTable: "CurriculumResourceTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CurriculumBoardResourceTypes_BoardId_ResourceTypeId",
                table: "CurriculumBoardResourceTypes",
                columns: new[] { "BoardId", "ResourceTypeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CurriculumBoardResourceTypes_ResourceTypeId",
                table: "CurriculumBoardResourceTypes",
                column: "ResourceTypeId");

            migrationBuilder.Sql("""
                SET QUOTED_IDENTIFIER ON;

                INSERT INTO [CurriculumBoardResourceTypes] ([BoardId], [ResourceTypeId])
                SELECT DISTINCT b.[Id], r.[Id]
                FROM [CurriculumResourceTypes] r
                JOIN (
                    SELECT p.[ItemId] AS [LegacyId], TRY_CAST(p.[ParentKey] AS int) AS [Board]
                    FROM [LegacyTaxonomyItemParents] p
                    JOIN [LegacyTaxonomyItems] i ON i.[Id] = p.[ItemId]
                    WHERE i.[Kind] = 6 AND i.[IsDeleted] = 0
                    UNION
                    SELECT [CorePaperTypeId], [CoreBoardId] FROM [PastPapers] WHERE [IsDeleted] = 0 AND [CorePaperTypeId] IS NOT NULL
                ) used ON used.[LegacyId] = r.[LegacyId]
                JOIN [CurriculumBoards] b ON b.[LegacyId] = used.[Board];

                UPDATE [PastPapers] SET [Variant] = NULL WHERE [Variant] = 7813;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CurriculumBoardResourceTypes");
        }
    }
}
