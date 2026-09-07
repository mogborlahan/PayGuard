using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Dispute.Migrations
{
    /// <inheritdoc />
    /// <summary>
    /// Brings the model's pending schema in line and extends append-only hardening (spec §3.3)
    /// to resolution approvals:
    ///  - disputes gain the AppealDeadline column the model already reads/writes (some existing
    ///    databases applied it out-of-band, so the column add is guarded);
    ///  - dispute_resolution_approvals is made append-only via the shared dispute.prevent_mutation()
    ///    trigger (created in DisputeLifecycleHardening) plus REVOKEs — an approval row is the
    ///    permanent record of a vote and must never be edited or deleted.
    /// NOTE: the model also maps the PostgreSQL system column "xmin" as its concurrency token;
    /// Npgsql scaffolds an ADD COLUMN for it, but xmin is a system column that cannot be created,
    /// so that DDL is intentionally omitted here — the token is read, never written.
    /// </summary>
    public partial class AddAppendOnlyApprovalTriggers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "ALTER TABLE dispute.disputes ADD COLUMN IF NOT EXISTS \"AppealDeadline\" timestamp with time zone NULL;");

            // Approvals are the permanent record of each vote in the dual-control quorum —
            // append-only, same guarantee as evidence and chat.
            migrationBuilder.Sql(@"
                DROP TRIGGER IF EXISTS trg_dispute_resolution_approvals_append_only ON dispute.dispute_resolution_approvals;
                CREATE TRIGGER trg_dispute_resolution_approvals_append_only
                BEFORE UPDATE OR DELETE ON dispute.dispute_resolution_approvals
                FOR EACH ROW EXECUTE FUNCTION dispute.prevent_mutation();
            ");
            migrationBuilder.Sql("REVOKE UPDATE, DELETE ON dispute.dispute_resolution_approvals FROM payguard;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_dispute_resolution_approvals_append_only ON dispute.dispute_resolution_approvals;");
            migrationBuilder.Sql("GRANT UPDATE, DELETE ON dispute.dispute_resolution_approvals TO payguard;");
            migrationBuilder.Sql("ALTER TABLE dispute.disputes DROP COLUMN IF EXISTS \"AppealDeadline\";");
        }
    }
}
