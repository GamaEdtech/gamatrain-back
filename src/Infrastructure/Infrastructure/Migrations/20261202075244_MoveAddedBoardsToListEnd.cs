using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MoveAddedBoardsToListEnd : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The boards the school bots added (from 2026-12-01, at the default order 0) sorted among the first; put them after
            // the last, oldest first, as a new board now is. Boards an admin added before that keep their place. Their lookup
            // items keep the same order, or the next copy would set it back.
            migrationBuilder.Sql("""
                DECLARE @last int = (SELECT ISNULL(MAX([ListOrder]), 0) FROM [CurriculumBoards]);
                WITH [Added] AS (
                    SELECT [ListOrder], ROW_NUMBER() OVER (ORDER BY [CreationDate], [Id]) AS [Position]
                    FROM [CurriculumBoards]
                    WHERE [CreationUserId] IS NOT NULL AND [ListOrder] = 0 AND [CreationDate] >= '2026-12-01')
                UPDATE [Added] SET [ListOrder] = @last + [Position];

                UPDATE [i] SET [ListOrder] = [b].[ListOrder]
                FROM [LegacyTaxonomyItems] [i]
                JOIN [CurriculumBoards] [b] ON [b].[LegacyId] = [i].[Id]
                WHERE [i].[Kind] = 1 AND [b].[CreationUserId] IS NOT NULL AND [i].[ListOrder] <> [b].[ListOrder];
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The order is data an admin may have changed since; it is kept.
        }
    }
}
