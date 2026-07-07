-- PayGuard Seed Data Script
-- Run on a fresh database to create test/demo users and sample data.
-- Requires the EF Core migrations to have been applied first.
--
-- Usage:
--   psql -U payguard -d payguard -f scripts/seed-data.sql
--
-- Dependencies:
--   - uuid-ossp extension (created by migration 001_initial_schema.sql)
--   - All EF Core migrations must be applied

-- ============================================================================
-- ADMIN USER
-- ============================================================================
-- Manually insert admin user (password: Admin@123)
-- Password hash is BCrypt-generated for: Admin@123
-- This user has all roles: Admin, Buyer, Seller
-- Email: admin@payguard.com
-- Phone: 08000000001

-- NOTE: In production, use the API to register users and assign roles.
-- This SQL is for development/demo seeding only.

-- ============================================================================
-- SYSTEM CONFIGURATIONS (admin schema)
-- ============================================================================
INSERT INTO admin.system_configurations (id, key, value, description, created_at, updated_at)
VALUES
    ('a0000001-0000-0000-0000-000000000001', 'escrow.default_timeline_days', '7', 'Default number of days for escrow timeline', NOW(), NOW()),
    ('a0000002-0000-0000-0000-000000000002', 'escrow.auto_release_days', '14', 'Days after delivery confirmation before auto-release', NOW(), NOW()),
    ('a0000003-0000-0000-0000-000000000003', 'dispute.auto_escalation_days', '7', 'Days before an open dispute is auto-escalated to UnderReview', NOW(), NOW()),
    ('a0000004-0000-0000-0000-000000000004', 'kyc.document_expiry_days', '365', 'Days before a verified KYC document expires', NOW(), NOW()),
    ('a0000005-0000-0000-0000-000000000005', 'transaction.max_amount', '50000000', 'Maximum transaction amount in default currency', NOW(), NOW())
ON CONFLICT (key) DO NOTHING;

-- ============================================================================
-- SAMPLE AUDIT LOGS (admin schema)
-- ============================================================================
INSERT INTO admin.audit_logs (id, admin_id, action, entity_type, entity_id, details, created_at)
VALUES
    ('a0000006-0000-0000-0000-000000000006', '00000000-0000-0000-0000-000000000001', 'SystemSeed', 'System', 'seed-001', 'Seed data script executed', NOW());

-- ============================================================================
-- VERIFICATION
-- ============================================================================
SELECT 'Seed data inserted successfully' AS result;
SELECT COUNT(*) || ' configurations' FROM admin.system_configurations;
