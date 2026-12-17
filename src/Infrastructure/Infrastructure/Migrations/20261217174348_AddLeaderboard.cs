using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddLeaderboard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ExcludedFromLeaderboards",
                table: "ApplicationUsers",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "HideFromLeaderboards",
                table: "ApplicationUsers",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "Xp",
                table: "ApplicationUsers",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "LeaderboardGroups",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    WeekStart = table.Column<DateOnly>(type: "date", nullable: false),
                    Band = table.Column<byte>(type: "tinyint", nullable: false),
                    Members = table.Column<int>(type: "int", nullable: false),
                    ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeaderboardGroups", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "UserBadges",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    Code = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    EarnedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SeenAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_UserBadges", x => x.Id);
                    table.ForeignKey(
                        name: "FK_UserBadges_ApplicationUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "LeaderboardWeeks",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<long>(type: "bigint", nullable: false),
                    WeekStart = table.Column<DateOnly>(type: "date", nullable: false),
                    Xp = table.Column<int>(type: "int", nullable: false),
                    PracticeXp = table.Column<int>(type: "int", nullable: false),
                    LastXpAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    GroupId = table.Column<long>(type: "bigint", nullable: true),
                    FinalRank = table.Column<int>(type: "int", nullable: true),
                    TopZone = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeaderboardWeeks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LeaderboardWeeks_ApplicationUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "ApplicationUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_LeaderboardWeeks_LeaderboardGroups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "LeaderboardGroups",
                        principalColumn: "Id");
                });

            migrationBuilder.UpdateData(
                table: "ApplicationUsers",
                keyColumn: "Id",
                keyValue: 1L,
                columns: new[] { "ExcludedFromLeaderboards", "HideFromLeaderboards", "Xp" },
                values: new object[] { false, false, 0L });

            migrationBuilder.CreateIndex(
                name: "IX_LeaderboardGroups_WeekStart_Members",
                table: "LeaderboardGroups",
                columns: new[] { "WeekStart", "Members" });

            migrationBuilder.CreateIndex(
                name: "IX_LeaderboardWeeks_GroupId_Xp",
                table: "LeaderboardWeeks",
                columns: new[] { "GroupId", "Xp" });

            migrationBuilder.CreateIndex(
                name: "IX_LeaderboardWeeks_UserId_WeekStart",
                table: "LeaderboardWeeks",
                columns: new[] { "UserId", "WeekStart" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LeaderboardWeeks_WeekStart_Xp",
                table: "LeaderboardWeeks",
                columns: new[] { "WeekStart", "Xp" });

            migrationBuilder.CreateIndex(
                name: "IX_UserBadges_EarnedAt",
                table: "UserBadges",
                column: "EarnedAt");

            migrationBuilder.CreateIndex(
                name: "IX_UserBadges_UserId_Code",
                table: "UserBadges",
                columns: new[] { "UserId", "Code" },
                unique: true);

            // Backfill: XP is the points people earned, never what they bought or spent. Earned = easter eggs (1), right test
            // answers (2), right exam answers (3) and approved contributions (12), less removed contributions (6), plus the
            // practice game's XP (PracticeDays). Top-ups (4), downloads, admin adjustments and the old wrong-answer debits
            // (9, 10) carry none. Weeks start Monday UTC (1900-01-01 was a Monday). Old weeks get no group: groups start now.
            migrationBuilder.Sql("""
                ;WITH Earned AS (
                    SELECT t.UserId,
                           CAST(SWITCHOFFSET(t.CreationDate, '+00:00') AS date) AS [Day],
                           CASE WHEN t.IsDebit = 1 THEN -t.Points ELSE t.Points END AS Xp,
                           CAST(0 AS bigint) AS PracticeXp,
                           t.CreationDate AS At
                    FROM Transactions t
                    WHERE (t.IsDebit = 0 AND t.TransactionType IN (1, 2, 3, 12)) OR (t.IsDebit = 1 AND t.TransactionType = 6)
                    UNION ALL
                    SELECT p.UserId, p.[Day], p.Xp, p.Xp, TODATETIMEOFFSET(CAST(p.[Day] AS datetime2), 0)
                    FROM PracticeDays p
                    WHERE p.Xp > 0
                ),
                Weeks AS (
                    SELECT UserId,
                           DATEADD(day, -(DATEDIFF(day, '19000101', [Day]) % 7), [Day]) AS WeekStart,
                           SUM(Xp) AS Xp, SUM(PracticeXp) AS PracticeXp, MAX(At) AS LastXpAt
                    FROM Earned
                    GROUP BY UserId, DATEADD(day, -(DATEDIFF(day, '19000101', [Day]) % 7), [Day])
                )
                INSERT INTO LeaderboardWeeks (UserId, WeekStart, Xp, PracticeXp, LastXpAt, TopZone)
                SELECT w.UserId, w.WeekStart,
                       CAST(CASE WHEN w.Xp > 2147483647 THEN 2147483647 ELSE w.Xp END AS int),
                       CAST(CASE WHEN w.PracticeXp > 2147483647 THEN 2147483647 ELSE w.PracticeXp END AS int),
                       w.LastXpAt, 0
                FROM Weeks w
                WHERE w.Xp > 0 AND EXISTS (SELECT 1 FROM ApplicationUsers u WHERE u.Id = w.UserId);
                """);

            migrationBuilder.Sql("""
                ;WITH Totals AS (
                    SELECT t.UserId, SUM(CASE WHEN t.IsDebit = 1 THEN -t.Points ELSE t.Points END) AS Xp
                    FROM Transactions t
                    WHERE (t.IsDebit = 0 AND t.TransactionType IN (1, 2, 3, 12)) OR (t.IsDebit = 1 AND t.TransactionType = 6)
                    GROUP BY t.UserId
                    UNION ALL
                    SELECT p.UserId, SUM(CAST(p.Xp AS bigint)) FROM PracticeDays p WHERE p.Xp > 0 GROUP BY p.UserId
                )
                UPDATE u SET Xp = x.Xp
                FROM ApplicationUsers u
                JOIN (SELECT UserId, SUM(Xp) AS Xp FROM Totals GROUP BY UserId) x ON x.UserId = u.Id
                WHERE x.Xp > 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LeaderboardWeeks");

            migrationBuilder.DropTable(
                name: "UserBadges");

            migrationBuilder.DropTable(
                name: "LeaderboardGroups");

            migrationBuilder.DropColumn(
                name: "ExcludedFromLeaderboards",
                table: "ApplicationUsers");

            migrationBuilder.DropColumn(
                name: "HideFromLeaderboards",
                table: "ApplicationUsers");

            migrationBuilder.DropColumn(
                name: "Xp",
                table: "ApplicationUsers");
        }
    }
}
