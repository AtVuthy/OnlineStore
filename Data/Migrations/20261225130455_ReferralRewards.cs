using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnlineStore.Data.Migrations
{
    /// <inheritdoc />
    public partial class ReferralRewards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "DriverReferralBonus",
                table: "MarketplaceSettings",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "SellerReferralBonus",
                table: "MarketplaceSettings",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "ReferralRewards",
                columns: table => new
                {
                    ReferralRewardId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    FriendId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    ForInviter = table.Column<bool>(type: "bit", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Note = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PayoutId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReferralRewards", x => x.ReferralRewardId);
                    table.ForeignKey(
                        name: "FK_ReferralRewards_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReferralRewards_SellerPayouts_PayoutId",
                        column: x => x.PayoutId,
                        principalTable: "SellerPayouts",
                        principalColumn: "PayoutId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReferralRewards_PayoutId",
                table: "ReferralRewards",
                column: "PayoutId");

            migrationBuilder.CreateIndex(
                name: "IX_ReferralRewards_UserId_FriendId",
                table: "ReferralRewards",
                columns: new[] { "UserId", "FriendId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReferralRewards_UserId_PayoutId",
                table: "ReferralRewards",
                columns: new[] { "UserId", "PayoutId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReferralRewards");

            migrationBuilder.DropColumn(
                name: "DriverReferralBonus",
                table: "MarketplaceSettings");

            migrationBuilder.DropColumn(
                name: "SellerReferralBonus",
                table: "MarketplaceSettings");
        }
    }
}
