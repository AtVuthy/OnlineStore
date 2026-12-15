using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnlineStore.Data.Migrations
{
    /// <inheritdoc />
    public partial class RielRecentHoliday : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RielPerDollar",
                table: "MarketplaceSettings",
                type: "int",
                nullable: false,
                defaultValue: 4100);

            migrationBuilder.AddColumn<bool>(
                name: "ShowRielPrices",
                table: "MarketplaceSettings",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "HolidayFrom",
                table: "AspNetUsers",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HolidayMessage",
                table: "AspNetUsers",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "HolidayUntil",
                table: "AspNetUsers",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RielPerDollar",
                table: "MarketplaceSettings");

            migrationBuilder.DropColumn(
                name: "ShowRielPrices",
                table: "MarketplaceSettings");

            migrationBuilder.DropColumn(
                name: "HolidayFrom",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "HolidayMessage",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "HolidayUntil",
                table: "AspNetUsers");
        }
    }
}
