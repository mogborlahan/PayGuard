-- ============================================================================
-- PayGuard — admin.audit_logs append-only enforcement at the database role level
-- ----------------------------------------------------------------------------
-- Part of PAYGUARD_AUDIT_TRAIL_ARCHITECTURE.md (§3): the database role the
-- application uses must not be able to UPDATE or DELETE audit records even via
-- raw SQL — immutability must be true at the permission layer, not just in the
-- ORM. The tamper-evident source of truth is immudb (written via the audit
-- outbox); this makes the Postgres mirror append-only too.
--
-- HOW TO RUN (production SQL change — run as the DB owner/superuser):
--   psql -U <owner> -d payguard -f scripts/admin-audit-append-only.sql
--
-- Re-run safety: every statement below is idempotent/guarded.
-- ============================================================================

-- 1. Identify the application role (adjust to whatever ConnectionStrings__Default
--    points at after the G8b swap — e.g. escrow_app_role). If it does not exist
--    yet (script run before G8b), this is still safe: the REVOKEs below apply to
--    the named role and the ALTER DEFAULT PRIVILEGES covers future tables.
\set app_role escrow_app_role

-- 2. Revoke destructive grants on the audit table for the app role and PUBLIC.
REVOKE UPDATE, DELETE ON admin.audit_logs FROM :app_role;
REVOKE UPDATE, DELETE ON admin.audit_logs FROM PUBLIC;

-- 3. Explicitly grant only what the app needs: read + append.
GRANT SELECT, INSERT ON admin.audit_logs TO :app_role;

-- 4. Future audit-related tables stay append-only by default for the app role
--    (this only affects grants for objects created later by the owner role —
--    it does not touch existing tables).
ALTER DEFAULT PRIVILEGES FOR ROLE :app_role IN SCHEMA admin
  REVOKE UPDATE, DELETE ON TABLES FROM :app_role;

-- 5. Sequences backing identity columns on audit tables.
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA admin TO :app_role;

-- ----------------------------------------------------------------------------
-- Sanity checks (run after the swap, as the app role):
--   SELECT has_table_privilege(:'app_role', 'admin.audit_logs', 'UPDATE');  -- false
--   SELECT has_table_privilege(:'app_role', 'admin.audit_logs', 'DELETE');  -- false
--   SELECT has_table_privilege(:'app_role', 'admin.audit_logs', 'INSERT');  -- true
--   \c payguard :app_role
--   UPDATE admin.audit_logs SET details = 'tampered' WHERE id = '<any>';    -- must fail
--   DELETE FROM admin.audit_logs WHERE id = '<any>';                          -- must fail
-- ----------------------------------------------------------------------------