using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Escrow.Migrations
{
    /// <inheritdoc />
    public partial class AddLedgerReconciliationAnomaly : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ledger_reconciliation_anomalies",
                schema: "escrow",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                    DisputeId = table.Column<Guid>(type: "uuid", nullable: true),
                    AnomalyType = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Details = table.Column<string>(type: "jsonb", nullable: false),
                    Resolved = table.Column<bool>(type: "boolean", nullable: false),
                    DetectedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ledger_reconciliation_anomalies", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ledger_reconciliation_anomalies_DisputeId",
                schema: "escrow",
                table: "ledger_reconciliation_anomalies",
                column: "DisputeId");

            migrationBuilder.CreateIndex(
                name: "IX_ledger_reconciliation_anomalies_Resolved",
                schema: "escrow",
                table: "ledger_reconciliation_anomalies",
                column: "Resolved");

            migrationBuilder.CreateIndex(
                name: "IX_ledger_reconciliation_anomalies_TransactionId",
                schema: "escrow",
                table: "ledger_reconciliation_anomalies",
                column: "TransactionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ledger_reconciliation_anomalies",
                schema: "escrow");
        }
    }
}
