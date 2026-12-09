using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MoveExamSubmissionIntoAttempt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PointsDate",
                table: "ExamAttempts",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TimeSpentSeconds",
                table: "ExamAttempts",
                type: "int",
                nullable: true);

            // A submission's ExamId is the result's id, which is the attempt's: the attempt takes when its points were given
            // and the countdown's time. The points' transactions name the attempt instead of the submission row.
            migrationBuilder.Sql("""
                UPDATE a SET a.PointsDate = s.CreationDate, a.TimeSpentSeconds = s.TimeTakenSeconds
                FROM ExamAttempts a
                JOIN ExamSubmissions s ON s.ExamId = a.Id;

                UPDATE t SET t.IdentifierId = s.ExamId
                FROM Transactions t
                JOIN ExamSubmissions s ON s.Id = t.IdentifierId AND s.UserId = t.UserId
                WHERE t.TransactionType IN (3, 10);
                """);

            migrationBuilder.DropTable(
                name: "ExamSubmissions");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PointsDate",
                table: "ExamAttempts");

            migrationBuilder.DropColumn(
                name: "TimeSpentSeconds",
                table: "ExamAttempts");

            migrationBuilder.CreateTable(
                name: "ExamSubmissions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    CreationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExamId = table.Column<long>(type: "bigint", nullable: false),
                    ExamTitle = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Invalid = table.Column<int>(type: "int", nullable: false),
                    NoAnswer = table.Column<int>(type: "int", nullable: false),
                    Percent = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: true),
                    TimeTakenSeconds = table.Column<int>(type: "int", nullable: true),
                    Valid = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ExamSubmissions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ExamSubmissions_ApplicationUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ExamSubmissions_UserId_CreationDate",
                table: "ExamSubmissions",
                columns: new[] { "UserId", "CreationDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ExamSubmissions_UserId_ExamId",
                table: "ExamSubmissions",
                columns: new[] { "UserId", "ExamId" },
                unique: true);
        }
    }
}
