using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnlineStore.Data.Migrations
{
    /// <inheritdoc />
    public partial class SettingsGuidesSupportChat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsSupport",
                table: "Conversations",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "AllowedPaymentMethods",
                table: "AspNetUsers",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BuyerGuideWatched",
                table: "AspNetUsers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "DisabledPaymentMethods",
                table: "AspNetUsers",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DriverGuideWatched",
                table: "AspNetUsers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "GuideWatchedAtUtc",
                table: "AspNetUsers",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "MaxProductPhotos",
                table: "AspNetUsers",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SellerGuideWatched",
                table: "AspNetUsers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "MarketplaceSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    MaxProductPhotos = table.Column<int>(type: "int", nullable: false),
                    SellerGuideRequired = table.Column<bool>(type: "bit", nullable: false),
                    DriverGuideRequired = table.Column<bool>(type: "bit", nullable: false),
                    BuyerGuideRequired = table.Column<bool>(type: "bit", nullable: false),
                    SellerGuideVersion = table.Column<int>(type: "int", nullable: false),
                    DriverGuideVersion = table.Column<int>(type: "int", nullable: false),
                    BuyerGuideVersion = table.Column<int>(type: "int", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MarketplaceSettings", x => x.Id);
                    table.CheckConstraint("CK_MarketplaceSetting_Photos", "[MaxProductPhotos] BETWEEN 1 AND 8");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Conversations_IsSupport_LastMessageAtUtc",
                table: "Conversations",
                columns: new[] { "IsSupport", "LastMessageAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MarketplaceSettings");

            migrationBuilder.DropIndex(
                name: "IX_Conversations_IsSupport_LastMessageAtUtc",
                table: "Conversations");

            migrationBuilder.DropColumn(
                name: "IsSupport",
                table: "Conversations");

            migrationBuilder.DropColumn(
                name: "AllowedPaymentMethods",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "BuyerGuideWatched",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "DisabledPaymentMethods",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "DriverGuideWatched",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "GuideWatchedAtUtc",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "MaxProductPhotos",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "SellerGuideWatched",
                table: "AspNetUsers");
        }
    }
}
