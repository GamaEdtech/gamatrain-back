using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTutorialVideoPlaylists : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PlaylistAttemptDate",
                table: "TutorialVideos",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PlaylistError",
                table: "TutorialVideos",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "YouTubePlaylistItemId",
                table: "TutorialVideos",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TutorialVideoChannelSections",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CurriculumQualificationId = table.Column<int>(type: "int", nullable: false),
                    YouTubeSectionId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    Error = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    LastSyncDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TutorialVideoChannelSections", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TutorialVideoChannelSections_CurriculumQualifications_CurriculumQualificationId",
                        column: x => x.CurriculumQualificationId,
                        principalTable: "CurriculumQualifications",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "TutorialVideoPlaylists",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CurriculumSyllabusId = table.Column<int>(type: "int", nullable: false),
                    CurriculumQualificationId = table.Column<int>(type: "int", nullable: false),
                    YouTubePlaylistId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    VideoCount = table.Column<int>(type: "int", nullable: false),
                    IsPublic = table.Column<bool>(type: "bit", nullable: false),
                    PublishAttemptDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TutorialVideoPlaylists", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TutorialVideoPlaylists_CurriculumQualifications_CurriculumQualificationId",
                        column: x => x.CurriculumQualificationId,
                        principalTable: "CurriculumQualifications",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_TutorialVideoPlaylists_CurriculumSyllabus_CurriculumSyllabusId",
                        column: x => x.CurriculumSyllabusId,
                        principalTable: "CurriculumSyllabus",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_TutorialVideoChannelSections_CurriculumQualificationId",
                table: "TutorialVideoChannelSections",
                column: "CurriculumQualificationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TutorialVideoPlaylists_CurriculumQualificationId",
                table: "TutorialVideoPlaylists",
                column: "CurriculumQualificationId");

            migrationBuilder.CreateIndex(
                name: "IX_TutorialVideoPlaylists_CurriculumSyllabusId",
                table: "TutorialVideoPlaylists",
                column: "CurriculumSyllabusId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TutorialVideoChannelSections");

            migrationBuilder.DropTable(
                name: "TutorialVideoPlaylists");

            migrationBuilder.DropColumn(
                name: "PlaylistAttemptDate",
                table: "TutorialVideos");

            migrationBuilder.DropColumn(
                name: "PlaylistError",
                table: "TutorialVideos");

            migrationBuilder.DropColumn(
                name: "YouTubePlaylistItemId",
                table: "TutorialVideos");
        }
    }
}
