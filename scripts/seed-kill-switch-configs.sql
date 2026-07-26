-- =============================================================================
-- Seed Kill Switch Configuration Keys
-- =============================================================================
-- Populates the admin.system_configurations table with the three kill-switch
-- config keys that the admin.js Kill Switch dashboard reads and toggles.
--
-- Usage:
--   psql -h localhost -U payguard -d payguard -f scripts/seed-kill-switch-configs.sql
--
-- These keys are Tier 3 (Critical) because they affect the entire platform.
-- Only SuperAdmin can toggle them via the Kill Switch UI or API.
--
-- NOTE: EF Core uses quoted identifiers (PascalCase columns). If the
-- AddConfigGovernance migration has been applied, the table will have the
-- additional governance columns ("Tier", "ValueType", "IsSecret", "Version",
-- "Category"). Otherwise, only the base columns exist.
-- =============================================================================

-- First check which columns exist by trying to insert with governance columns
DO $$
DECLARE
    has_governance boolean;
BEGIN
    SELECT EXISTS (
        SELECT 1 FROM information_schema.columns
        WHERE table_schema = 'admin' AND table_name = 'system_configurations' AND column_name = 'Tier'
    ) INTO has_governance;

    IF has_governance THEN
        INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "Tier", "ValueType", "IsSecret", "Version", "Category", "CreatedAt", "UpdatedAt")
        VALUES
            (gen_random_uuid(), 'kill-switch:new-escrows', 'false',
             'When true, prevents creation of new escrow transactions across the entire platform.',
             3, 3, false, 1, 4, NOW(), NOW()),
            (gen_random_uuid(), 'kill-switch:disbursements', 'false',
             'When true, halts ALL outgoing payments and settlements. No money leaves the system.',
             3, 3, false, 1, 4, NOW(), NOW()),
            (gen_random_uuid(), 'kill-switch:new-registrations', 'false',
             'When true, blocks new user account registration. Existing users are unaffected.',
             3, 3, false, 1, 4, NOW(), NOW())
        ON CONFLICT ("Key") DO NOTHING;
    ELSE
        INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
        VALUES
            (gen_random_uuid(), 'kill-switch:new-escrows', 'false',
             'When true, prevents creation of new escrow transactions across the entire platform.',
             NOW(), NOW()),
            (gen_random_uuid(), 'kill-switch:disbursements', 'false',
             'When true, halts ALL outgoing payments and settlements. No money leaves the system.',
             NOW(), NOW()),
            (gen_random_uuid(), 'kill-switch:new-registrations', 'false',
             'When true, blocks new user account registration. Existing users are unaffected.',
             NOW(), NOW())
        ON CONFLICT ("Key") DO NOTHING;
    END IF;
END $$;

-- Verify the keys were created
SELECT "Key", "Value", "Description" FROM admin.system_configurations
WHERE "Key" LIKE 'kill-switch:%'
ORDER BY "Key";
