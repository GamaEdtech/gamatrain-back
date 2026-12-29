using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GamaEdtech.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCheckoutInsights : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CheckoutInsights",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PaymentId = table.Column<long>(type: "bigint", nullable: false),
                    CreationDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Country = table.Column<string>(type: "varchar(2)", maxLength: 2, nullable: true),
                    Device = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true),
                    Platform = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true),
                    Path = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    ContentType = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true),
                    ContentId = table.Column<long>(type: "bigint", nullable: true),
                    Channel = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: true),
                    Referrer = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true),
                    UtmSource = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    UtmMedium = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    UtmCampaign = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    CheckedDate = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FailedLookups = table.Column<int>(type: "int", nullable: false),
                    TriedCard = table.Column<bool>(type: "bit", nullable: false),
                    DeclineCode = table.Column<string>(type: "varchar(50)", maxLength: 50, nullable: true),
                    CardCountry = table.Column<string>(type: "varchar(2)", maxLength: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CheckoutInsights", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CheckoutInsights_Payments_PaymentId",
                        column: x => x.PaymentId,
                        principalTable: "Payments",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_CheckoutInsights_PaymentId",
                table: "CheckoutInsights",
                column: "PaymentId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CheckoutInsights");
        }
    }
}
