-- ============================================================================
-- PayGuard — escrow_app_role (least-privilege app role) — G8b (deploy-time)
-- ----------------------------------------------------------------------------
-- Part of G8 (append-only hardening, spec §15). Migrations keep running under
-- the migration/owner role; the *application* should connect as a role that can
-- only SELECT/INSERT/UPDATE (never DELETE/DDL) so a compromised app cannot drop
-- or mutate the append-only ledger / approval tables even by accident. The
-- append-only triggers (escrow.prevent_mutation, dispute.prevent_mutation) keep
-- UPDATE/DELETE blocked on those tables regardless of role, so this swap is
-- defence-in-depth on top of the triggers.
--
-- HOW TO RUN (production SQL + secrets change — do NOT put in an EF migration):
--   1. Run this script as the DB owner/superuser against the PayGuard database.
--   2. Point ConnectionStrings__Default at escrow_app_role (env var swap, then
--      rolling-restart the API containers). Migrations/EF scaffolding stay on
--      the owner role via a separate admin connection string when needed.
--   3. Rotate the role password afterwards (the CREATE ROLE below is a guarded
--      bootstrap; set a strong password via ALTER ROLE).
--
-- Re-run safety: every statement below is idempotent/guarded.
-- ============================================================================

DO $$
BEGIN
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'escrow_app_role') THEN
    CREATE ROLE escrow_app_role LOGIN PASSWORD 'CHANGE_ME_STRONG_PASSWORD';
    RAISE NOTICE 'Created role escrow_app_role';
  ELSE
    RAISE NOTICE 'Role escrow_app_role already exists — skipping CREATE';
  END IF;
END $$;

-- Schemas the app touches.
GRANT USAGE ON SCHEMA dispute, escrow TO escrow_app_role;

-- Read + write on business tables (app never needs DELETE or DDL).
GRANT SELECT, INSERT, UPDATE ON dispute.disputes,
      dispute.dispute_evidence,
      dispute.dispute_messages,
      dispute.dispute_resolution_proposals,
      dispute.dispute_resolution_approvals,
      dispute.dispute_fault_links,
      escrow.transactions,
      escrow.ledger_entries,
      escrow.pending_payment_operations,
      escrow.ledger_reconciliation_anomalies TO escrow_app_role;

-- Identity/sequence support (SERIAL/identity columns + EF-generated ids).
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA dispute, escrow TO escrow_app_role;

-- Trigger functions fire on the app's INSERTs; with SECURITY INVOKER (the
-- default) the app role needs EXECUTE on them for the trigger to run.
GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA dispute, escrow TO escrow_app_role;

-- Future tables/functions/sequences created by later migrations.
ALTER DEFAULT PRIVILEGES IN SCHEMA dispute, escrow
  GRANT SELECT, INSERT, UPDATE ON TABLES TO escrow_app_role;
ALTER DEFAULT PRIVILEGES IN SCHEMA dispute, escrow
  GRANT USAGE, SELECT ON SEQUENCES TO escrow_app_role;
ALTER DEFAULT PRIVILEGES IN SCHEMA dispute, escrow
  GRANT EXECUTE ON FUNCTIONS TO escrow_app_role;

-- ----------------------------------------------------------------------------
-- Sanity checks (run as the app role after the swap):
--   SELECT has_table_privilege('escrow_app_role', 'escrow.ledger_entries', 'DELETE');  -- false
--   SELECT has_table_privilege('escrow_app_role', 'escrow.ledger_entries', 'INSERT');  -- true
--   \c payguard escrow_app_role
--   DELETE FROM escrow.ledger_entries LIMIT 1;   -- ERROR: new row violates trigger? / permission denied
--   DELETE FROM escrow.pending_payment_operations;  -- must fail
-- ----------------------------------------------------------------------------
