-- PayGuard Data Reset Script
-- USE WITH CAUTION: This deletes ALL users, roles, and admin data.
-- After running, restart the AdminApi to re-seed the default admin.
--
-- Usage:
--   psql -h localhost -U payguard -d payguard -f scripts/reset-admin-data.sql
--   (password: payguard_dev)

BEGIN;

-- Disable triggers temporarily for clean truncation
SET session_replication_role = 'replica';

-- Identity tables (users, roles, claims, tokens)
TRUNCATE TABLE identity."AspNetUserRoles" CASCADE;
TRUNCATE TABLE identity."AspNetRoleClaims" CASCADE;
TRUNCATE TABLE identity."AspNetUserClaims" CASCADE;
TRUNCATE TABLE identity."AspNetUserLogins" CASCADE;
TRUNCATE TABLE identity."AspNetUserTokens" CASCADE;
TRUNCATE TABLE identity."AspNetUsers" CASCADE;
TRUNCATE TABLE identity."AspNetRoles" CASCADE;

-- Admin tables
TRUNCATE TABLE admin.audit_logs CASCADE;
TRUNCATE TABLE admin.system_configurations CASCADE;

-- Re-enable triggers
SET session_replication_role = 'origin';

COMMIT;

-- Verify
SELECT 'Tables truncated successfully' AS result;
SELECT COUNT(*) AS remaining_users FROM identity."AspNetUsers";
SELECT COUNT(*) AS remaining_roles FROM identity."AspNetRoles";
