using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Escrow.Migrations
{
    /// <inheritdoc />
    public partial class AddPayoutStateColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PayoutFailedReason",
                schema: "escrow",
                table: "transactions",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PayoutInitiatedAt",
                schema: "escrow",
                table: "transactions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "PayoutSettledAt",
                schema: "escrow",
                table: "transactions",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PayoutTransferRef",
                schema: "escrow",
                table: "transactions",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PayoutFailedReason",
                schema: "escrow",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "PayoutInitiatedAt",
                schema: "escrow",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "PayoutSettledAt",
                schema: "escrow",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "PayoutTransferRef",
                schema: "escrow",
                table: "transactions");
        }
    }
}
