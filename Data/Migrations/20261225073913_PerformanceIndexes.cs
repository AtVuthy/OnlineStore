using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnlineStore.Data.Migrations
{
    /// <inheritdoc />
    public partial class PerformanceIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Products_CategoryId",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_OrderItems_ProductId",
                table: "OrderItems");

            migrationBuilder.CreateIndex(
                name: "IX_Products_CategoryId_IsActive_Approval_CreatedAtUtc",
                table: "Products",
                columns: new[] { "CategoryId", "IsActive", "Approval", "CreatedAtUtc" },
                descending: new[] { false, false, false, true });

            migrationBuilder.CreateIndex(
                name: "IX_Products_IsActive_Approval_CreatedAtUtc",
                table: "Products",
                columns: new[] { "IsActive", "Approval", "CreatedAtUtc" },
                descending: new[] { false, false, true });

            migrationBuilder.CreateIndex(
                name: "IX_Orders_CreatedAtUtc",
                table: "Orders",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_OrderItems_ProductId_FulfilmentStatus",
                table: "OrderItems",
                columns: new[] { "ProductId", "FulfilmentStatus" })
                .Annotation("SqlServer:Include", new[] { "Quantity" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Products_CategoryId_IsActive_Approval_CreatedAtUtc",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Products_IsActive_Approval_CreatedAtUtc",
                table: "Products");

            migrationBuilder.DropIndex(
                name: "IX_Orders_CreatedAtUtc",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_OrderItems_ProductId_FulfilmentStatus",
                table: "OrderItems");

            migrationBuilder.CreateIndex(
                name: "IX_Products_CategoryId",
                table: "Products",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderItems_ProductId",
                table: "OrderItems",
                column: "ProductId");
        }
    }
}
