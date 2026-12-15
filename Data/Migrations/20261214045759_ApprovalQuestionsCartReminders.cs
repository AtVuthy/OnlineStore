using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OnlineStore.Data.Migrations
{
    /// <inheritdoc />
    public partial class ApprovalQuestionsCartReminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Approval",
                table: "Products",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Approved");

            migrationBuilder.AddColumn<DateTime>(
                name: "ApprovalCheckedAtUtc",
                table: "Products",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ApprovalNote",
                table: "Products",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CartReminderHours",
                table: "MarketplaceSettings",
                type: "int",
                nullable: false,
                defaultValue: 24);

            migrationBuilder.AddColumn<bool>(
                name: "CartRemindersEnabled",
                table: "MarketplaceSettings",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "RequireProductApproval",
                table: "MarketplaceSettings",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ReminderSentAtUtc",
                table: "Carts",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CartReminderCouponPercent",
                table: "AspNetUsers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "CartRemindersOff",
                table: "AspNetUsers",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "ProductQuestions",
                columns: table => new
                {
                    ProductQuestionId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    AskerId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    Question = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Answer = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    AnsweredAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsHidden = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductQuestions", x => x.ProductQuestionId);
                    table.ForeignKey(
                        name: "FK_ProductQuestions_AspNetUsers_AskerId",
                        column: x => x.AskerId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_ProductQuestions_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "ProductId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Products_Approval",
                table: "Products",
                column: "Approval");

            migrationBuilder.CreateIndex(
                name: "IX_ProductQuestions_AskerId_CreatedAtUtc",
                table: "ProductQuestions",
                columns: new[] { "AskerId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductQuestions_ProductId_AnsweredAtUtc",
                table: "ProductQuestions",
                columns: new[] { "ProductId", "AnsweredAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProductQuestions");

            migrationBuilder.DropIndex(
                name: "IX_Products_Approval",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "Approval",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "ApprovalCheckedAtUtc",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "ApprovalNote",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "CartReminderHours",
                table: "MarketplaceSettings");

            migrationBuilder.DropColumn(
                name: "CartRemindersEnabled",
                table: "MarketplaceSettings");

            migrationBuilder.DropColumn(
                name: "RequireProductApproval",
                table: "MarketplaceSettings");

            migrationBuilder.DropColumn(
                name: "ReminderSentAtUtc",
                table: "Carts");

            migrationBuilder.DropColumn(
                name: "CartReminderCouponPercent",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "CartRemindersOff",
                table: "AspNetUsers");
        }
    }
}
