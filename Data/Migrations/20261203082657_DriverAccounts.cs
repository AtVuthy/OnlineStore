using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnlineStore.Data.Migrations
{
    /// <inheritdoc />
    public partial class DriverAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DeliveryJobId",
                table: "OrderItems",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DriverFee",
                table: "OrderItems",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "DriverDocument",
                table: "AspNetUsers",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "DriverOnline",
                table: "AspNetUsers",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "DriverProvinces",
                table: "AspNetUsers",
                type: "nvarchar(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DriverStatus",
                table: "AspNetUsers",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "None");

            migrationBuilder.AddColumn<string>(
                name: "VehiclePlate",
                table: "AspNetUsers",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "VehicleType",
                table: "AspNetUsers",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "DeliveryJobs",
                columns: table => new
                {
                    DeliveryJobId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    SellerId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    DriverId = table.Column<string>(type: "nvarchar(450)", nullable: true),
                    OfferedToDriverId = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    OfferExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Province = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    PickupAddress = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: false),
                    Fee = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    CashCollected = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    CashSettledAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Code = table.Column<string>(type: "nvarchar(4)", maxLength: 4, nullable: false),
                    WrongCodeAttempts = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AcceptedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PickedUpAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeliveredAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CancelledAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    PayoutId = table.Column<int>(type: "int", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeliveryJobs", x => x.DeliveryJobId);
                    table.ForeignKey(
                        name: "FK_DeliveryJobs_AspNetUsers_DriverId",
                        column: x => x.DriverId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DeliveryJobs_AspNetUsers_SellerId",
                        column: x => x.SellerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_DeliveryJobs_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "OrderId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DeliveryJobs_SellerPayouts_PayoutId",
                        column: x => x.PayoutId,
                        principalTable: "SellerPayouts",
                        principalColumn: "PayoutId",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrderItems_DeliveryJobId",
                table: "OrderItems",
                column: "DeliveryJobId");

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryJobs_DriverId_Status",
                table: "DeliveryJobs",
                columns: new[] { "DriverId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryJobs_OrderId",
                table: "DeliveryJobs",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryJobs_PayoutId",
                table: "DeliveryJobs",
                column: "PayoutId");

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryJobs_SellerId",
                table: "DeliveryJobs",
                column: "SellerId");

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryJobs_Status_Province",
                table: "DeliveryJobs",
                columns: new[] { "Status", "Province" });

            migrationBuilder.AddForeignKey(
                name: "FK_OrderItems_DeliveryJobs_DeliveryJobId",
                table: "OrderItems",
                column: "DeliveryJobId",
                principalTable: "DeliveryJobs",
                principalColumn: "DeliveryJobId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OrderItems_DeliveryJobs_DeliveryJobId",
                table: "OrderItems");

            migrationBuilder.DropTable(
                name: "DeliveryJobs");

            migrationBuilder.DropIndex(
                name: "IX_OrderItems_DeliveryJobId",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "DeliveryJobId",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "DriverFee",
                table: "OrderItems");

            migrationBuilder.DropColumn(
                name: "DriverDocument",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "DriverOnline",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "DriverProvinces",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "DriverStatus",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "VehiclePlate",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "VehicleType",
                table: "AspNetUsers");
        }
    }
}
