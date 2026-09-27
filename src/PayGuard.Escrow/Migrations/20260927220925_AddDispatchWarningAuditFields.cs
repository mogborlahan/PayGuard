using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Escrow.Migrations
{
    /// <inheritdoc />
    public partial class AddDispatchWarningAuditFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "WarningDisplayed",
                schema: "escrow",
                table: "return_records",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "WarningDisplayedAt",
                schema: "escrow",
                table: "return_records",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "WarningDisplayed",
                schema: "escrow",
                table: "delivery_records",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "WarningDisplayedAt",
                schema: "escrow",
                table: "delivery_records",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "WarningDisplayed",
                schema: "escrow",
                table: "return_records");

            migrationBuilder.DropColumn(
                name: "WarningDisplayedAt",
                schema: "escrow",
                table: "return_records");

            migrationBuilder.DropColumn(
                name: "WarningDisplayed",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "WarningDisplayedAt",
                schema: "escrow",
                table: "delivery_records");
        }
    }
}
