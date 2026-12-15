using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnlineStore.Data.Migrations
{
    /// <inheritdoc />
    public partial class StackedCouponsDiscountsCouriers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CourierId",
                table: "OrderItems",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CourierName",
                table: "OrderItems",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DriverName",
                table: "OrderItems",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DriverPhone",
                table: "OrderItems",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ManualDiscount",
                table: "OrderItems",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "PlatformDiscount",
                table: "OrderItems",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "StoreDiscount",
                table: "OrderItems",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "CartCoupons",
                columns: table => new
                {
                    CartCouponId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CartId = table.Column<int>(type: "int", nullable: false),
                    SellerId = table.Column<string>(type: "nvarchar(450)", nullable: true),
                    Code = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CartCoupons", x => x.CartCouponId);
                    table.ForeignKey(
                        name: "FK_CartCoupons_Carts_CartId",
                        column: x => x.CartId,
                        principalTable: "Carts",
                        principalColumn: "CartId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Couriers",
                columns: table => new
                {
                    CourierId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Phone = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    TrackingUrl = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    IsOwnDelivery = table.Column<bool>(type: "bit", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Couriers", x => x.CourierId);
                });

            migrationBuilder.CreateTable(
                name: "OrderCoupons",
                columns: table => new
                {
                    OrderCouponId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    CouponId = table.Column<int>(type: "int", nullable: true),
                    Code = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    SellerId = table.Column<string>(type: "nvarchar(450)", nullable: true),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderCoupons", x => x.OrderCouponId);
                    table.ForeignKey(
                        name: "FK_OrderCoupons_AspNetUsers_SellerId",
                        column: x => x.SellerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_OrderCoupons_Coupons_CouponId",
                        column: x => x.CouponId,
                        principalTable: "Coupons",
                        principalColumn: "CouponId",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_OrderCoupons_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "OrderId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "OrderSellerDiscounts",
                columns: table => new
                {
                    OrderSellerDiscountId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    SellerId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Percent = table.Column<decimal>(type: "decimal(5,2)", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderSellerDiscounts", x => x.OrderSellerDiscountId);
                    table.ForeignKey(
                        name: "FK_OrderSellerDiscounts_AspNetUsers_SellerId",
                        column: x => x.SellerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_OrderSellerDiscounts_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "OrderId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SellerCouriers",
                columns: table => new
                {
                    SellerCourierId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SellerId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    CourierId = table.Column<int>(type: "int", nullable: false),
                    IsDefault = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SellerCouriers", x => x.SellerCourierId);
                    table.ForeignKey(
                        name: "FK_SellerCouriers_AspNetUsers_SellerId",
                        column: x => x.SellerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SellerCouriers_Couriers_CourierId",
                        column: x => x.CourierId,
                        principalTable: "Couriers",
                        principalColumn: "CourierId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrderItems_CourierId",
                table: "OrderItems",
                column: "CourierId");

            migrationBuilder.CreateIndex(
                name: "IX_CartCoupons_CartId_SellerId",
                table: "CartCoupons",
                columns: new[] { "CartId", "SellerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Couriers_Name",
                table: "Couriers",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrderCoupons_CouponId",
                table: "OrderCoupons",
                column: "CouponId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderCoupons_OrderId",
                table: "OrderCoupons",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderCoupons_SellerId",
                table: "OrderCoupons",
                column: "SellerId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderSellerDiscounts_OrderId_SellerId",
                table: "OrderSellerDiscounts",
                columns: new[] { "OrderId", "SellerId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrderSellerDiscounts_SellerId",
                table: "OrderSellerDiscounts",
                column: "SellerId");

            migrationBuilder.CreateIndex(
                name: "IX_SellerCouriers_CourierId",
                table: "SellerCouriers",
                column: "CourierId");

            migrationBuilder.CreateIndex(
                name: "IX_SellerCouriers_SellerId_CourierId",
                table: "SellerCouriers",
                columns: new[] { "SellerId", "CourierId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_OrderItems_Couriers_CourierId",
                table: "OrderItems",
                column: "CourierId",
                principalTable: "Couriers",
                principalColumn: "CourierId",
                onDelete: ReferentialAction.SetNull);

            // Move the old single-coupon data into the new tables before the old columns go.
            migrationBuilder.Sql(@"INSERT INTO CartCoupons (CartId, SellerId, Code)
                SELECT c.CartId, cp.SellerId, c.CouponCode FROM Carts c LEFT JOIN Coupons cp ON cp.Code = c.CouponCode WHERE c.CouponCode IS NOT NULL;");
            migrationBuilder.Sql(@"INSERT INTO OrderCoupons (OrderId, CouponId, Code, SellerId, Amount)
                SELECT o.OrderId, o.CouponId, o.CouponCode, cp.SellerId, o.DiscountAmount FROM Orders o LEFT JOIN Coupons cp ON cp.CouponId = o.CouponId WHERE o.CouponCode IS NOT NULL;");
            migrationBuilder.Sql(@"UPDATE OrderItems SET
                StoreDiscount = CASE WHEN SellerFundedDiscount = 1 THEN DiscountAmount ELSE 0 END,
                PlatformDiscount = CASE WHEN SellerFundedDiscount = 1 THEN 0 ELSE DiscountAmount END;");

            migrationBuilder.DropForeignKey(
                name: "FK_Orders_Coupons_CouponId",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_Orders_CouponId_BuyerId",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "CouponCode",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "CouponId",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "SellerFundedDiscount",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "CouponCode",
                table: "Carts");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OrderItems_Couriers_CourierId",
                table: "OrderItems");

            migrationBuilder.DropTable(
                name: "CartCoupons");

            migrationBuilder.DropTable(
                name: "OrderCoupons");

            migrationBuilder.DropTable(
                name: "OrderSellerDiscounts");

            migrationBuilder.DropTable(
                name: "SellerCouriers");

            migrationBuilder.DropTable(
                name: "Couriers");

            migrationBuilder.DropIndex(
                name: "IX_OrderItems_CourierId",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "CourierId",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "CourierName",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "DriverName",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "DriverPhone",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "ManualDiscount",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "PlatformDiscount",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "StoreDiscount",
                table: "OrderItems");

            migrationBuilder.AddColumn<string>(
                name: "CouponCode",
                table: "Orders",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CouponId",
                table: "Orders",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "SellerFundedDiscount",
                table: "OrderItems",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "CouponCode",
                table: "Carts",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Orders_CouponId_BuyerId",
                table: "Orders",
                columns: new[] { "CouponId", "BuyerId" });

            migrationBuilder.AddForeignKey(
                name: "FK_Orders_Coupons_CouponId",
                table: "Orders",
                column: "CouponId",
                principalTable: "Coupons",
                principalColumn: "CouponId",
                onDelete: ReferentialAction.SetNull);
        }
    }
}
