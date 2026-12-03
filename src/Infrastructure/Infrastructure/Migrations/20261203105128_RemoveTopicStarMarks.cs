using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <summary>
    /// gama-api marked a unit by starting its title with "**". The curriculum copied those titles as they were, and keeps a
    /// unit in <c>IsUnit</c>; every page took the marks off, except the curriculum lesson tree, which showed "**Unit 1: ...".
    /// The marks are taken off the names (367 topics on production, all at the start).
    /// </summary>
    public partial class RemoveTopicStarMarks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                SET QUOTED_IDENTIFIER ON;

                UPDATE [CurriculumTopics] SET [Name] = LTRIM(RTRIM(REPLACE([Name], N'**', N'')))
                WHERE [Name] LIKE N'%**%' AND LTRIM(RTRIM(REPLACE([Name], N'**', N''))) <> N'';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Data only: the marks are not put back (IsUnit says what is a unit).
        }
    }
}
