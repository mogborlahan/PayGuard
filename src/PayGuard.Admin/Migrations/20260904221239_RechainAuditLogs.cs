using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Admin.Migrations
{
    /// <inheritdoc />
    /// <summary>
    /// One-time backfill: recomputes PreviousHash/RecordHash over the entire audit trail
    /// in CreatedAt/Id order (the same order VerifyChainAsync walks). Rows written before
    /// AdminRepository chained onto the tail were hashed as if first in the chain
    /// (previousHash null), so their RecordHash does not validate against the predecessor.
    /// Content columns are never touched — only the chain-link columns are recomputed with
    /// the canonical algorithm (AuditLog.ComputeHash: SHA-256 of
    /// adminId(N) | action | entityType | entityId | details | actorType | previousHash).
    /// Idempotent: re-running after a correct chain is a no-op (values already match).
    /// </summary>
    public partial class RechainAuditLogs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$
                DECLARE
                    r RECORD;
                    prev TEXT := NULL;
                    canon TEXT;
                BEGIN
                    FOR r IN
                        SELECT "Id", "AdminId", "Action", "EntityType", "EntityId", "Details", "ActorType"
                        FROM admin.audit_logs
                        ORDER BY "CreatedAt", "Id"
                    LOOP
                        canon := replace((r."AdminId")::text, '-', '')
                              || '|' || COALESCE(r."Action", '')
                              || '|' || COALESCE(r."EntityType", '')
                              || '|' || COALESCE(r."EntityId", '')
                              || '|' || COALESCE(r."Details", '')
                              || '|' || COALESCE(r."ActorType", 'Admin')
                              || '|' || COALESCE(prev, '');
                        UPDATE admin.audit_logs
                           SET "PreviousHash" = prev,
                               "RecordHash" = encode(sha256(convert_to(canon, 'UTF8')), 'hex')
                         WHERE "Id" = r."Id";
                        prev := encode(sha256(convert_to(canon, 'UTF8')), 'hex');
                    END LOOP;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // No-op: chain-link repair is not reversible (content is untouched, and the
            // prior broken state is not a state anyone wants restored).
        }
    }
}
