-- PayGuard Migration 002: Add Missing Entity Columns
-- ============================================================================
-- This migration adds columns that exist in the C# entity models but were
-- never created in the database (e.g., added after the initial EF migration).
--
-- All statements use ADD COLUMN IF NOT EXISTS so they are safe to re-run.
-- Run against any environment (dev/staging/prod) via:
--   psql -h <host> -U <user> -d <dbname> -f scripts/migrations/002-add-missing-entity-columns.sql
-- ============================================================================

BEGIN;

-- ── identity.AspNetUsers ─────────────────────────────────────────────────
-- MustChangePassword  : Added for mandatory password change on first sign-in
ALTER TABLE identity."AspNetUsers"
    ADD COLUMN IF NOT EXISTS "MustChangePassword" boolean NOT NULL DEFAULT false;

-- ── escrow.ivr_call_logs ─────────────────────────────────────────────────
-- UpdatedAt            : Needed by IvrRecordingCleanupService for cleanup queries
ALTER TABLE escrow.ivr_call_logs
    ADD COLUMN IF NOT EXISTS "UpdatedAt" timestamp with time zone NOT NULL DEFAULT NOW();

-- ── dispute.disputes ─────────────────────────────────────────────────────
-- FaultParty           : Stores the at-fault party when a dispute is resolved
ALTER TABLE dispute.disputes
    ADD COLUMN IF NOT EXISTS "FaultParty" integer;

-- Severity             : Stores the severity level assigned during resolution
ALTER TABLE dispute.disputes
    ADD COLUMN IF NOT EXISTS "Severity" integer;

-- ── admin.approval_requests ───────────────────────────────────────────────
ALTER TABLE admin.approval_requests
    ADD COLUMN IF NOT EXISTS "RejectionReason" character varying(500);

ALTER TABLE admin.approval_requests
    ADD COLUMN IF NOT EXISTS "Notes" character varying(500);

-- ── admin.audit_logs ──────────────────────────────────────────────────────
ALTER TABLE admin.audit_logs
    ADD COLUMN IF NOT EXISTS "ActorType" character varying(10) NOT NULL DEFAULT 'Admin';

ALTER TABLE admin.audit_logs
    ADD COLUMN IF NOT EXISTS "PreviousHash" character varying(64);

ALTER TABLE admin.audit_logs
    ADD COLUMN IF NOT EXISTS "RecordHash" character varying(64) NOT NULL DEFAULT '';

-- ── admin.system_configurations ───────────────────────────────────────────
ALTER TABLE admin.system_configurations
    ADD COLUMN IF NOT EXISTS "Category" integer NOT NULL DEFAULT 0;

ALTER TABLE admin.system_configurations
    ADD COLUMN IF NOT EXISTS "Tier" integer NOT NULL DEFAULT 1;

ALTER TABLE admin.system_configurations
    ADD COLUMN IF NOT EXISTS "ValueType" integer NOT NULL DEFAULT 0;

ALTER TABLE admin.system_configurations
    ADD COLUMN IF NOT EXISTS "IsSecret" boolean NOT NULL DEFAULT false;

ALTER TABLE admin.system_configurations
    ADD COLUMN IF NOT EXISTS "Version" integer NOT NULL DEFAULT 1;

ALTER TABLE admin.system_configurations
    ADD COLUMN IF NOT EXISTS "UpdatedBy" uuid;

-- ── identity.user_sessions ───────────────────────────────────────────────
ALTER TABLE identity.user_sessions
    ADD COLUMN IF NOT EXISTS "DeviceFingerprintHash" character varying(64);

COMMIT;
