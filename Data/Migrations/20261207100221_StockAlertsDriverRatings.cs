using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnlineStore.Data.Migrations
{
    /// <inheritdoc />
    public partial class StockAlertsDriverRatings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DriverRating",
                table: "DeliveryJobs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DriverRatingComment",
                table: "DeliveryJobs",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "RatedAtUtc",
                table: "DeliveryJobs",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "StockAlerts",
                columns: table => new
                {
                    StockAlertId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    NotifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StockAlerts", x => x.StockAlertId);
                    table.ForeignKey(
                        name: "FK_StockAlerts_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_StockAlerts_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "ProductId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_DeliveryJob_DriverRating",
                table: "DeliveryJobs",
                sql: "[DriverRating] IS NULL OR [DriverRating] BETWEEN 1 AND 5");

            migrationBuilder.CreateIndex(
                name: "IX_StockAlerts_NotifiedAtUtc_ProductId",
                table: "StockAlerts",
                columns: new[] { "NotifiedAtUtc", "ProductId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockAlerts_ProductId",
                table: "StockAlerts",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_StockAlerts_UserId_ProductId",
                table: "StockAlerts",
                columns: new[] { "UserId", "ProductId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StockAlerts");

            migrationBuilder.DropCheckConstraint(
                name: "CK_DeliveryJob_DriverRating",
                table: "DeliveryJobs");

            migrationBuilder.DropColumn(
                name: "DriverRating",
                table: "DeliveryJobs");

            migrationBuilder.DropColumn(
                name: "DriverRatingComment",
                table: "DeliveryJobs");

            migrationBuilder.DropColumn(
                name: "RatedAtUtc",
                table: "DeliveryJobs");
        }
    }
}
