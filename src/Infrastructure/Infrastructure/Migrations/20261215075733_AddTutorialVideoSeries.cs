using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTutorialVideoSeries : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AfterHeading",
                table: "TutorialVideos",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PartCount",
                table: "TutorialVideos",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PartNumber",
                table: "TutorialVideos",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PartTitle",
                table: "TutorialVideos",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "SeriesAttemptDate",
                table: "TutorialVideos",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SeriesPlaylistId",
                table: "TutorialVideos",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SeriesPlaylistItemId",
                table: "TutorialVideos",
                type: "varchar(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AfterHeading",
                table: "TutorialVideos");

            migrationBuilder.DropColumn(
                name: "PartCount",
                table: "TutorialVideos");

            migrationBuilder.DropColumn(
                name: "PartNumber",
                table: "TutorialVideos");

            migrationBuilder.DropColumn(
                name: "PartTitle",
                table: "TutorialVideos");

            migrationBuilder.DropColumn(
                name: "SeriesAttemptDate",
                table: "TutorialVideos");

            migrationBuilder.DropColumn(
                name: "SeriesPlaylistId",
                table: "TutorialVideos");

            migrationBuilder.DropColumn(
                name: "SeriesPlaylistItemId",
                table: "TutorialVideos");
        }
    }
}
