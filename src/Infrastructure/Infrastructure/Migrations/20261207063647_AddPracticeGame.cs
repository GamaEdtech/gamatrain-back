using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPracticeGame : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The plan feature a premium practice theme draws from (quota first, then points), like ExamAnalysis.
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM Features WHERE Code = 'PracticeTheme')
                BEGIN
                    INSERT INTO Features (Code, Name, Description, IsActive, CreationDate)
                    VALUES ('PracticeTheme', N'Game Themes', N'Premium themes of the practice game, bought once each', 1, SYSDATETIMEOFFSET())
                END
                """);

            migrationBuilder.CreateTable(
                name: "PracticeDays",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Seconds = table.Column<int>(type: "int", nullable: false),
                    Answered = table.Column<int>(type: "int", nullable: false),
                    Correct = table.Column<int>(type: "int", nullable: false),
                    Xp = table.Column<int>(type: "int", nullable: false),
                    GoalMetAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PracticeDays", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PracticeDays_ApplicationUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PracticePlayers",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Xp = table.Column<long>(type: "bigint", nullable: false),
                    Streak = table.Column<int>(type: "int", nullable: false),
                    LongestStreak = table.Column<int>(type: "int", nullable: false),
                    LastGoalDay = table.Column<DateOnly>(type: "date", nullable: true),
                    Freezes = table.Column<byte>(type: "tinyint", nullable: false),
                    GoalMinutes = table.Column<byte>(type: "tinyint", nullable: false),
                    TimeZone = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    Reminders = table.Column<bool>(type: "bit", nullable: false),
                    Theme = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    BoardId = table.Column<int>(type: "int", nullable: true),
                    QualificationId = table.Column<int>(type: "int", nullable: true),
                    SyllabusId = table.Column<int>(type: "int", nullable: true),
                    Answered = table.Column<int>(type: "int", nullable: false),
                    Correct = table.Column<int>(type: "int", nullable: false),
                    Rounds = table.Column<int>(type: "int", nullable: false),
                    PerfectRounds = table.Column<int>(type: "int", nullable: false),
                    BestCombo = table.Column<int>(type: "int", nullable: false),
                    CreationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastPlayedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PracticePlayers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PracticePlayers_ApplicationUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PracticeReminderLogs",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Day = table.Column<DateOnly>(type: "date", nullable: false),
                    Kind = table.Column<byte>(type: "tinyint", nullable: false),
                    CreationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SentDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PracticeReminderLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PracticeReminderLogs_ApplicationUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PracticeRounds",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    BoardId = table.Column<int>(type: "int", nullable: true),
                    QualificationId = table.Column<int>(type: "int", nullable: true),
                    SyllabusId = table.Column<int>(type: "int", nullable: true),
                    QuestionIds = table.Column<string>(type: "varchar(400)", maxLength: 400, nullable: false),
                    Answered = table.Column<int>(type: "int", nullable: false),
                    Correct = table.Column<int>(type: "int", nullable: false),
                    Xp = table.Column<int>(type: "int", nullable: false),
                    Combo = table.Column<int>(type: "int", nullable: false),
                    BestCombo = table.Column<int>(type: "int", nullable: false),
                    CreationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    FinishedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PracticeRounds", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PracticeRounds_ApplicationUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "PracticeAnswers",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RoundId = table.Column<long>(type: "bigint", nullable: false),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    QuestionId = table.Column<long>(type: "bigint", nullable: false),
                    SyllabusId = table.Column<int>(type: "int", nullable: true),
                    Choice = table.Column<byte>(type: "tinyint", nullable: false),
                    IsCorrect = table.Column<bool>(type: "bit", nullable: false),
                    Seconds = table.Column<int>(type: "int", nullable: false),
                    Xp = table.Column<int>(type: "int", nullable: false),
                    CreationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PracticeAnswers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PracticeAnswers_PracticeRounds_RoundId",
                        column: x => x.RoundId,
                        principalTable: "PracticeRounds",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PracticeAnswers_CreationDate",
                table: "PracticeAnswers",
                column: "CreationDate");

            migrationBuilder.CreateIndex(
                name: "IX_PracticeAnswers_QuestionId_IsCorrect",
                table: "PracticeAnswers",
                columns: new[] { "QuestionId", "IsCorrect" });

            migrationBuilder.CreateIndex(
                name: "IX_PracticeAnswers_RoundId_QuestionId",
                table: "PracticeAnswers",
                columns: new[] { "RoundId", "QuestionId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PracticeAnswers_UserId_QuestionId",
                table: "PracticeAnswers",
                columns: new[] { "UserId", "QuestionId" });

            migrationBuilder.CreateIndex(
                name: "IX_PracticeDays_Day",
                table: "PracticeDays",
                column: "Day");

            migrationBuilder.CreateIndex(
                name: "IX_PracticeDays_UserId_Day",
                table: "PracticeDays",
                columns: new[] { "UserId", "Day" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PracticePlayers_Reminders_LastPlayedAt",
                table: "PracticePlayers",
                columns: new[] { "Reminders", "LastPlayedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PracticePlayers_UserId",
                table: "PracticePlayers",
                column: "UserId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PracticeReminderLogs_Day",
                table: "PracticeReminderLogs",
                column: "Day");

            migrationBuilder.CreateIndex(
                name: "IX_PracticeReminderLogs_UserId_Day",
                table: "PracticeReminderLogs",
                columns: new[] { "UserId", "Day" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PracticeRounds_CreationDate",
                table: "PracticeRounds",
                column: "CreationDate");

            migrationBuilder.CreateIndex(
                name: "IX_PracticeRounds_UserId_CreationDate",
                table: "PracticeRounds",
                columns: new[] { "UserId", "CreationDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DECLARE @FeatureId int = (SELECT Id FROM Features WHERE Code = 'PracticeTheme');

                IF @FeatureId IS NOT NULL
                BEGIN
                    DELETE FROM UserSubscriptionQuotaFeatures WHERE FeatureId = @FeatureId;
                    DELETE FROM SubscriptionPlanFeatures WHERE FeatureId = @FeatureId;
                    DELETE FROM Features WHERE Id = @FeatureId;
                END
                """);

            migrationBuilder.DropTable(
                name: "PracticeAnswers");

            migrationBuilder.DropTable(
                name: "PracticeDays");

            migrationBuilder.DropTable(
                name: "PracticePlayers");

            migrationBuilder.DropTable(
                name: "PracticeReminderLogs");

            migrationBuilder.DropTable(
                name: "PracticeRounds");
        }
    }
}
