using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAiMarking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ExamAnswerMarkCaches",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    QuestionId = table.Column<long>(type: "bigint", nullable: false),
                    QuestionHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    AnswerHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Awarded = table.Column<int>(type: "int", nullable: false),
                    Max = table.Column<int>(type: "int", nullable: false),
                    PointsMet = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    Feedback = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Confirmations = table.Column<int>(type: "int", nullable: false),
                    Uses = table.Column<int>(type: "int", nullable: false),
                    Model = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true),
                    CreationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExamAnswerMarkCaches", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExamAnswerMarkCaches_QuestionId_QuestionHash_AnswerHash",
                table: "ExamAnswerMarkCaches",
                columns: new[] { "QuestionId", "QuestionHash", "AnswerHash" },
                unique: true);

            // The plan feature AI marking is charged to; plans get no limit until an admin sets one.
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM Features WHERE Code = 'AiMarking')
                BEGIN
                    INSERT INTO Features (Code, Name, Description, IsActive, CreationDate)
                    VALUES ('AiMarking', N'AI Marking', N'AI marking of written exam answers, one per answer marked', 1, SYSDATETIMEOFFSET())
                END
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ExamAnswerMarkCaches");

            migrationBuilder.Sql("""
                DECLARE @FeatureId int = (SELECT Id FROM Features WHERE Code = 'AiMarking');

                IF @FeatureId IS NOT NULL
                BEGIN
                    DELETE FROM UserSubscriptionQuotaFeatures WHERE FeatureId = @FeatureId;
                    DELETE FROM SubscriptionPlanFeatures WHERE FeatureId = @FeatureId;
                    DELETE FROM Features WHERE Id = @FeatureId;
                END
                """);
        }
    }
}
