using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPracticeScenarioFeedback : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Feedback",
                table: "PracticeScenarios",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FeedbackDate",
                table: "PracticeScenarios",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "FeedbackPriority",
                table: "PracticeScenarios",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "FeedbackUserId",
                table: "PracticeScenarios",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_PracticeScenarios_FeedbackPriority_FeedbackDate",
                table: "PracticeScenarios",
                columns: new[] { "FeedbackPriority", "FeedbackDate" },
                filter: "[Feedback] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_PracticeScenarios_FeedbackPriority_FeedbackDate",
                table: "PracticeScenarios");

            migrationBuilder.DropColumn(
                name: "Feedback",
                table: "PracticeScenarios");

            migrationBuilder.DropColumn(
                name: "FeedbackDate",
                table: "PracticeScenarios");

            migrationBuilder.DropColumn(
                name: "FeedbackPriority",
                table: "PracticeScenarios");

            migrationBuilder.DropColumn(
                name: "FeedbackUserId",
                table: "PracticeScenarios");
        }
    }
}
