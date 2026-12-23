using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnlineStore.Data.Migrations
{
    /// <inheritdoc />
    public partial class VatBasic : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "VatReturned",
                table: "ReturnRequests",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "VatAmount",
                table: "OrderItems",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "VatOnDelivery",
                table: "OrderItems",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "VatRate",
                table: "OrderItems",
                type: "decimal(5,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "VatReturned",
                table: "OrderItems",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "VatEnabled",
                table: "MarketplaceSettings",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "VatOnDelivery",
                table: "MarketplaceSettings",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "VatRatePercent",
                table: "MarketplaceSettings",
                type: "decimal(5,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "VatNumber",
                table: "AspNetUsers",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "VatRegistered",
                table: "AspNetUsers",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "VatReturned",
                table: "ReturnRequests");

            migrationBuilder.DropColumn(
                name: "VatAmount",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "VatOnDelivery",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "VatRate",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "VatReturned",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "VatEnabled",
                table: "MarketplaceSettings");

            migrationBuilder.DropColumn(
                name: "VatOnDelivery",
                table: "MarketplaceSettings");

            migrationBuilder.DropColumn(
                name: "VatRatePercent",
                table: "MarketplaceSettings");

            migrationBuilder.DropColumn(
                name: "VatNumber",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "VatRegistered",
                table: "AspNetUsers");
        }
    }
}
