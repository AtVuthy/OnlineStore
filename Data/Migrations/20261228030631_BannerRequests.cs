using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnlineStore.Data.Migrations
{
    /// <inheritdoc />
    public partial class BannerRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "BannerFeePerProduct",
                table: "MarketplaceSettings",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "BannerRequests",
                columns: table => new
                {
                    BannerRequestId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SellerId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false),
                    AdminNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    BannerId = table.Column<int>(type: "int", nullable: true),
                    FeePerProduct = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    FeeCharged = table.Column<decimal>(type: "decimal(18,2)", nullable: true),
                    FeePayoutId = table.Column<int>(type: "int", nullable: true),
                    ReviewedBy = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ReviewedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BannerRequests", x => x.BannerRequestId);
                    table.ForeignKey(
                        name: "FK_BannerRequests_AspNetUsers_SellerId",
                        column: x => x.SellerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_BannerRequests_Banners_BannerId",
                        column: x => x.BannerId,
                        principalTable: "Banners",
                        principalColumn: "BannerId",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_BannerRequests_SellerPayouts_FeePayoutId",
                        column: x => x.FeePayoutId,
                        principalTable: "SellerPayouts",
                        principalColumn: "PayoutId");
                });

            migrationBuilder.CreateTable(
                name: "BannerRequestItems",
                columns: table => new
                {
                    BannerRequestItemId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    BannerRequestId = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    ImageUrl = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    BannerImageId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BannerRequestItems", x => x.BannerRequestItemId);
                    table.ForeignKey(
                        name: "FK_BannerRequestItems_BannerRequests_BannerRequestId",
                        column: x => x.BannerRequestId,
                        principalTable: "BannerRequests",
                        principalColumn: "BannerRequestId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BannerRequestItems_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "ProductId");
                });

            migrationBuilder.CreateIndex(
                name: "IX_BannerRequestItems_BannerRequestId",
                table: "BannerRequestItems",
                column: "BannerRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_BannerRequestItems_ProductId",
                table: "BannerRequestItems",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_BannerRequests_BannerId",
                table: "BannerRequests",
                column: "BannerId");

            migrationBuilder.CreateIndex(
                name: "IX_BannerRequests_FeePayoutId",
                table: "BannerRequests",
                column: "FeePayoutId");

            migrationBuilder.CreateIndex(
                name: "IX_BannerRequests_SellerId_Status",
                table: "BannerRequests",
                columns: new[] { "SellerId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_BannerRequests_Status_CreatedAtUtc",
                table: "BannerRequests",
                columns: new[] { "Status", "CreatedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BannerRequestItems");

            migrationBuilder.DropTable(
                name: "BannerRequests");

            migrationBuilder.DropColumn(
                name: "BannerFeePerProduct",
                table: "MarketplaceSettings");
        }
    }
}
