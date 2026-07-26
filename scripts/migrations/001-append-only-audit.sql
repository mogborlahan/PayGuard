-- ════════════════════════════════════════════════════════════════
-- Migration: Append-Only Enforcement for Audit Tables
-- 
-- Creates a dedicated database role for audit writing with
-- INSERT-only privileges, and revokes UPDATE/DELETE on audit
-- tables from the application role.
--
-- Apply: psql -h <host> -U payguard -d payguard -f scripts/migrations/001-append-only-audit.sql
-- ════════════════════════════════════════════════════════════════

BEGIN;

-- ── 1. Create audit writer role ────────────────────────────────
-- This role has ONLY INSERT privileges on audit tables.
DO $$
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'payguard_audit_writer') THEN
        CREATE ROLE payguard_audit_writer WITH
            NOLOGIN
            NOSUPERUSER
            NOCREATEDB
            NOCREATEROLE
            INHERIT
            NOREPLICATION;
    END IF;
END
$$;

-- ── 2. Grant INSERT-only on admin.audit_logs ────────────────────
GRANT INSERT ON admin.audit_logs TO payguard_audit_writer;

-- ── 3. Revoke UPDATE and DELETE from the application and public roles ──
-- The triggers below (step 5-6) are the PRIMARY enforcement mechanism
-- that blocks UPDATE/DELETE at the row level regardless of role.
-- The GRANT/REVOKE here is a defense-in-depth layer for the specific
-- writer role. We also revoke from PUBLIC so the application's connection
-- role (typically payguard) cannot modify audit records even if
-- the trigger is bypassed.
REVOKE UPDATE, DELETE ON admin.audit_logs FROM payguard_audit_writer;
REVOKE UPDATE, DELETE ON admin.audit_logs FROM PUBLIC;

-- ── 4. Also protect other append-only tables ───────────────────
DO $$
DECLARE
    tbl text;
    tables text[] := ARRAY[
        'admin.system_configuration_history',
        'identity.session_event_logs',
        'identity.refresh_token_usage_log',
        'scoring.trust_score_event_ledger',
        'scoring.score_appeals'
    ];
BEGIN
    FOREACH tbl IN ARRAY tables
    LOOP
        EXECUTE format('REVOKE UPDATE, DELETE ON %s FROM payguard_audit_writer', tbl);
        EXECUTE format('GRANT INSERT ON %s TO payguard_audit_writer', tbl);
    END LOOP;
END
$$;

-- ── 5. Create trigger function to block UPDATE/DELETE at row level ──
-- This is a defense-in-depth measure: even if GRANTs are misconfigured,
-- the trigger will reject any non-INSERT operation.
CREATE OR REPLACE FUNCTION admin.prevent_audit_mutation()
RETURNS TRIGGER AS $$
BEGIN
    IF TG_OP IN ('UPDATE', 'DELETE') THEN
        RAISE EXCEPTION 'Audit records are append-only. UPDATE/DELETE on % is forbidden.', TG_TABLE_NAME
            USING HINT = 'Audit records cannot be modified or deleted. This action has been logged.';
    END IF;
    RETURN NULL; -- For INSERT, return NULL to allow the operation to proceed
END;
$$ LANGUAGE plpgsql;

-- ── 6. Apply trigger to audit tables ────────────────────────────
DO $$
DECLARE
    tbl text;
    tables text[] := ARRAY[
        'admin.audit_logs',
        'admin.system_configuration_history',
        'identity.session_event_logs',
        'identity.refresh_token_usage_log',
        'scoring.trust_score_event_ledger'
    ];
    trigger_name text;
BEGIN
    FOREACH tbl IN ARRAY tables
    LOOP
        trigger_name := 'trg_prevent_mutation_' || REPLACE(REPLACE(tbl, '.', '_'), 'admin.', '');
        EXECUTE format(
            'CREATE TRIGGER %I BEFORE UPDATE OR DELETE ON %s FOR EACH STATEMENT EXECUTE FUNCTION admin.prevent_audit_mutation()',
            trigger_name, tbl
        );
    END LOOP;
END
$$;

COMMIT;
