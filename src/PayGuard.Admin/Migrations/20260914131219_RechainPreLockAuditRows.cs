using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Admin.Migrations
{
    /// <inheritdoc />
    /// <summary>
    /// Repairs audit rows whose chain links were forked by concurrent writes BEFORE the
    /// advisory-lock serialization shipped (commit 5a32fea, Sep 7). Damage: 10 rows
    /// (Sep 5–6, plus one stale-binary system row on Sep 8) written in near-simultaneous
    /// pairs; each fork row chained onto a tail another writer had already claimed.
    ///
    /// Forensics (verified against the live dev DB, 4,103 rows):
    /// - Every fork row's RecordHash matches canon(content + its OWN stored PreviousHash),
    ///   i.e. content was never altered — only the LINK is wrong.
    /// - No row predating the forks is affected; the C# verifier (which walks stored
    ///   hashes) flags exactly the fork rows, not their successors.
    /// - Zero new forks since the advisory lock shipped (5a32fea); zero OnBehalfOfUserId
    ///   rows exist.
    ///
    /// Repair semantics: a link repair must cascade — once a fork row's PreviousHash is
    /// corrected, every successor's stored hash (chained onto the old forked hash) must
    /// be recomputed. Therefore this migration verifies content integrity first, then
    /// rechaining-walks the entire trail in (CreatedAt, Id) order — the same order
    /// VerifyChainAsync uses — rewriting ONLY the chain-link columns with the canonical
    /// AuditLog.ComputeHash algorithm. Content columns are never touched.
    ///
    /// Safety guards:
    /// 1. Advisory transaction lock (hashtext('pg_audit_chain')) — cannot interleave
    ///    with live audit writers.
    /// 2. Content-integrity tripwire (pass 1): every row's stored RecordHash must equal
    ///    canon(content + its own stored PreviousHash) BEFORE any write. If any row
    ///    fails — i.e. its content was edited after hashing (actual tampering) — the
    ///    migration aborts with zero writes. A pure link fork passes this check; a
    ///    content edit does not.
    /// 3. OBO guard: aborts if OnBehalfOfUserId rows exist (they need the OBO-aware
    ///    canonical string; none exist today).
    /// 4. Idempotent: a second run finds the chain already canonical and rewrites
    ///    nothing.
    /// </summary>
    public partial class RechainPreLockAuditRows : Migration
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
                    computed_hash TEXT;
                    forked_rows INT := 0;
                    obo_rows INT;
                BEGIN
                    -- Abort if OBO-bearing rows exist (see class doc; conservative).
                    SELECT COUNT(*) INTO obo_rows FROM admin.audit_logs WHERE "OnBehalfOfUserId" IS NOT NULL;
                    IF obo_rows > 0 THEN
                        RAISE EXCEPTION 'RechainPreLockAuditRows: % OnBehalfOfUserId row(s) present — OBO-aware rechain required, investigate first', obo_rows;
                    END IF;

                    -- Serialize against live audit writers (same key as AdminRepository).
                    PERFORM pg_advisory_xact_lock(hashtext('pg_audit_chain'));

                    -- PASS 1 — content-integrity tripwire: each row's stored hash must
                    -- match canon(content + its own stored PreviousHash). Detects actual
                    -- content tampering (which a rechain would launder) and aborts.
                    FOR r IN
                        SELECT "Id", "AdminId", "Action", "EntityType", "EntityId", "Details", "ActorType",
                               "PreviousHash", "RecordHash"
                        FROM admin.audit_logs
                        ORDER BY "CreatedAt", "Id"
                    LOOP
                        canon := replace((r."AdminId")::text, '-', '')
                              || '|' || COALESCE(r."Action", '')
                              || '|' || COALESCE(r."EntityType", '')
                              || '|' || COALESCE(r."EntityId", '')
                              || '|' || COALESCE(r."Details", '')
                              || '|' || COALESCE(r."ActorType", 'Admin')
                              || '|' || COALESCE(r."PreviousHash", '');
                        IF encode(sha256(convert_to(canon, 'UTF8')), 'hex') <> r."RecordHash" THEN
                            RAISE EXCEPTION 'RechainPreLockAuditRows: content-hash mismatch at Id=% — row content was modified after hashing; possible tampering, investigate before rechaining', r."Id";
                        END IF;
                    END LOOP;

                    -- PASS 2 — canonical rechain from scratch. Fork rows and all their
                    -- successors get corrected links; unchanged rows are skipped.
                    FOR r IN
                        SELECT "Id", "AdminId", "Action", "EntityType", "EntityId", "Details", "ActorType",
                               "PreviousHash", "RecordHash"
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
                        computed_hash := encode(sha256(convert_to(canon, 'UTF8')), 'hex');

                        IF r."PreviousHash" IS DISTINCT FROM prev OR r."RecordHash" IS DISTINCT FROM computed_hash THEN
                            forked_rows := forked_rows + 1;
                            UPDATE admin.audit_logs
                               SET "PreviousHash" = prev,
                                   "RecordHash" = computed_hash
                             WHERE "Id" = r."Id";
                        END IF;

                        prev := computed_hash;
                    END LOOP;

                    RAISE LOG 'RechainPreLockAuditRows: content check passed; repaired % row(s)', forked_rows;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // No-op: chain-link repair is not reversible (content untouched; the forked
            // pre-lock state is not a state anyone wants restored).
        }
    }
}
