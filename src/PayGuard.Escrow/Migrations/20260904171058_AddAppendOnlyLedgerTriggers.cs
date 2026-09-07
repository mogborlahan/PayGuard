using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Escrow.Migrations
{
    /// <inheritdoc />
    /// <summary>
    /// Extends append-only hardening (spec §3.3) to the escrow ledger:
    ///  - ledger_entries is fully append-only (trigger blocks UPDATE/DELETE — the ledger is the
    ///    financial audit trail; corrections must be new entries, never mutations);
    ///  - pending_payment_operations and ledger_reconciliation_anomalies keep UPDATE (status /
    ///    resolution transitions are legitimate) but DELETE is revoked — completed operations
    ///    and anomaly records must survive for audit.
    /// NOTE: the model maps the PostgreSQL system column "xmin" as a concurrency token on
    /// transactions; Npgsql scaffolds an ADD COLUMN for it, but xmin is a system column that
    /// cannot be created, so that DDL is intentionally omitted here.
    /// </summary>
    public partial class AddAppendOnlyLedgerTriggers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                CREATE OR REPLACE FUNCTION escrow.prevent_mutation() RETURNS trigger AS $$
                BEGIN
                    RAISE EXCEPTION 'Table % is append-only: % is not permitted', TG_TABLE_NAME, TG_OP;
                END;
                $$ LANGUAGE plpgsql;

                DROP TRIGGER IF EXISTS trg_ledger_entries_append_only ON escrow.ledger_entries;
                CREATE TRIGGER trg_ledger_entries_append_only
                BEFORE UPDATE OR DELETE ON escrow.ledger_entries
                FOR EACH ROW EXECUTE FUNCTION escrow.prevent_mutation();
            ");
            migrationBuilder.Sql("REVOKE UPDATE, DELETE ON escrow.ledger_entries FROM payguard;");
            // Outbox ops + anomalies transition status via UPDATE but must never be deleted.
            migrationBuilder.Sql("REVOKE DELETE ON escrow.pending_payment_operations FROM payguard;");
            migrationBuilder.Sql("REVOKE DELETE ON escrow.ledger_reconciliation_anomalies FROM payguard;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_ledger_entries_append_only ON escrow.ledger_entries;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS escrow.prevent_mutation();");
            migrationBuilder.Sql("GRANT UPDATE, DELETE ON escrow.ledger_entries TO payguard;");
            migrationBuilder.Sql("GRANT DELETE ON escrow.pending_payment_operations TO payguard;");
            migrationBuilder.Sql("GRANT DELETE ON escrow.ledger_reconciliation_anomalies TO payguard;");
        }
    }
}
