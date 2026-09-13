using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Payments.Migrations
{
    /// <inheritdoc />
    public partial class AddLinkSponsorship : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DelegationId",
                schema: "payments",
                table: "payment_links",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SponsorUserId",
                schema: "payments",
                table: "payment_links",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_payment_links_DelegationId",
                schema: "payments",
                table: "payment_links",
                column: "DelegationId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_payment_links_DelegationId",
                schema: "payments",
                table: "payment_links");

            migrationBuilder.DropColumn(
                name: "DelegationId",
                schema: "payments",
                table: "payment_links");

            migrationBuilder.DropColumn(
                name: "SponsorUserId",
                schema: "payments",
                table: "payment_links");
        }
    }
}
