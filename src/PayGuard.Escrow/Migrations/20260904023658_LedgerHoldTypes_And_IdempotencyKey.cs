using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Escrow.Migrations
{
    /// <inheritdoc />
    public partial class LedgerHoldTypes_And_IdempotencyKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                schema: "escrow",
                table: "ledger_entries",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_ledger_entries_IdempotencyKey",
                schema: "escrow",
                table: "ledger_entries",
                column: "IdempotencyKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ledger_entries_IdempotencyKey",
                schema: "escrow",
                table: "ledger_entries");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                schema: "escrow",
                table: "ledger_entries");
        }
    }
}
