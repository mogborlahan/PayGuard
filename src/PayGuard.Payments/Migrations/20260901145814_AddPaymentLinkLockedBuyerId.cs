using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Payments.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentLinkLockedBuyerId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "LockedBuyerId",
                schema: "payments",
                table: "payment_links",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_payment_links_LockedBuyerId",
                schema: "payments",
                table: "payment_links",
                column: "LockedBuyerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_payment_links_LockedBuyerId",
                schema: "payments",
                table: "payment_links");

            migrationBuilder.DropColumn(
                name: "LockedBuyerId",
                schema: "payments",
                table: "payment_links");
        }
    }
}
