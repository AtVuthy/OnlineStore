using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnlineStore.Data.Migrations
{
    /// <inheritdoc />
    public partial class StoreGames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "OnlyForUserId",
                table: "Coupons",
                type: "nvarchar(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Giveaways",
                columns: table => new
                {
                    GiveawayId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SellerId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    StartsAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndsAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    MinOrder = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ReviewNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ReviewedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ReviewedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DrawnAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Giveaways", x => x.GiveawayId);
                    table.ForeignKey(
                        name: "FK_Giveaways_AspNetUsers_SellerId",
                        column: x => x.SellerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GiveawayPrizes",
                columns: table => new
                {
                    GiveawayPrizeId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    GiveawayId = table.Column<int>(type: "int", nullable: false),
                    Type = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Value = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: true),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    Weight = table.Column<int>(type: "int", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GiveawayPrizes", x => x.GiveawayPrizeId);
                    table.ForeignKey(
                        name: "FK_GiveawayPrizes_Giveaways_GiveawayId",
                        column: x => x.GiveawayId,
                        principalTable: "Giveaways",
                        principalColumn: "GiveawayId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_GiveawayPrizes_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "ProductId");
                });

            migrationBuilder.CreateTable(
                name: "GiveawayEntries",
                columns: table => new
                {
                    GiveawayEntryId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    GiveawayId = table.Column<int>(type: "int", nullable: false),
                    BuyerId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UsedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PrizeId = table.Column<int>(type: "int", nullable: true),
                    CouponCode = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    PrizeOrderId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GiveawayEntries", x => x.GiveawayEntryId);
                    table.ForeignKey(
                        name: "FK_GiveawayEntries_AspNetUsers_BuyerId",
                        column: x => x.BuyerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_GiveawayEntries_GiveawayPrizes_PrizeId",
                        column: x => x.PrizeId,
                        principalTable: "GiveawayPrizes",
                        principalColumn: "GiveawayPrizeId");
                    table.ForeignKey(
                        name: "FK_GiveawayEntries_Giveaways_GiveawayId",
                        column: x => x.GiveawayId,
                        principalTable: "Giveaways",
                        principalColumn: "GiveawayId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_GiveawayEntries_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "OrderId");
                });

            migrationBuilder.CreateIndex(
                name: "IX_GiveawayEntries_BuyerId_UsedAtUtc",
                table: "GiveawayEntries",
                columns: new[] { "BuyerId", "UsedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_GiveawayEntries_GiveawayId_OrderId",
                table: "GiveawayEntries",
                columns: new[] { "GiveawayId", "OrderId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GiveawayEntries_OrderId",
                table: "GiveawayEntries",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_GiveawayEntries_PrizeId",
                table: "GiveawayEntries",
                column: "PrizeId");

            migrationBuilder.CreateIndex(
                name: "IX_GiveawayPrizes_GiveawayId",
                table: "GiveawayPrizes",
                column: "GiveawayId");

            migrationBuilder.CreateIndex(
                name: "IX_GiveawayPrizes_ProductId",
                table: "GiveawayPrizes",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_Giveaways_SellerId_Status",
                table: "Giveaways",
                columns: new[] { "SellerId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Giveaways_Status_EndsAtUtc",
                table: "Giveaways",
                columns: new[] { "Status", "EndsAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GiveawayEntries");

            migrationBuilder.DropTable(
                name: "GiveawayPrizes");

            migrationBuilder.DropTable(
                name: "Giveaways");

            migrationBuilder.DropColumn(
                name: "OnlyForUserId",
                table: "Coupons");
        }
    }
}
