using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddWrittenQuestionMarking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MarkPoints",
                table: "ExamQuestions",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "Marks",
                table: "ExamQuestions",
                type: "tinyint",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "NotMarkedOnline",
                table: "ExamQuestions",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AlterColumn<string>(
                name: "Answers",
                table: "ExamAnswerSheets",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "varchar(4000)",
                oldMaxLength: 4000,
                oldNullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MarkPoints",
                table: "ExamQuestions");

            migrationBuilder.DropColumn(
                name: "Marks",
                table: "ExamQuestions");

            migrationBuilder.DropColumn(
                name: "NotMarkedOnline",
                table: "ExamQuestions");

            migrationBuilder.AlterColumn<string>(
                name: "Answers",
                table: "ExamAnswerSheets",
                type: "varchar(4000)",
                maxLength: 4000,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);
        }
    }
}
