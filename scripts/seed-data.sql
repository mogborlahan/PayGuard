-- PayGuard Seed Data Script
-- Run on a fresh database to create test/demo users and sample data.
-- Requires the EF Core migrations to have been applied first.
--
-- Usage:
--   psql -U payguard -d payguard -f scripts/seed-data.sql
--   or via dotnet CLI:
--   dotnet run --project src/PayGuard.Web --seed
--
-- ============================================================================
-- TEST USERS
-- ============================================================================
-- All passwords are: Test@123
-- Password hash is BCrypt-generated for: Test@123
--
-- User Credentials for Testing the Full Application Flow:
--
-- ┌──────────────┬──────────────────────────────┬──────────┬──────────────────────┐
-- │ Role         │ Email                        │ Password │ Description          │
-- ├──────────────┼──────────────────────────────┼──────────┼──────────────────────┤
-- │ Admin        │ admin@payguard.com           │ Test@123 │ Full admin access    │
-- │ Buyer        │ buyer@payguard.com           │ Test@123 │ Can create escrows   │
-- │ Seller       │ seller@payguard.com          │ Test@123 │ Can sell items       │
-- │ SupportAgent │ support@payguard.com         │ Test@123 │ Can manage disputes  │
-- │ Disputant    │ disputant@payguard.com       │ Test@123 │ Has open disputes    │
-- │ KYC User     │ kycuser@payguard.com         │ Test@123 │ Pending KYC          │
-- └──────────────┴──────────────────────────────┴──────────┴──────────────────────┘
--
-- Test Flow:
--   1. Login as buyer@payguard.com, create an escrow with seller@payguard.com
--   2. Fund the escrow (simulated payment)
--   3. Login as seller@payguard.com, mark as delivered
--   4. Login as buyer@payguard.com, confirm delivery
--   5. Release funds (settlement ref: TEST-001)
--   6. Login as admin@payguard.com to view dashboard metrics
--   7. Login as support@payguard.com to view/manage disputes
--   8. Login as disputant@payguard.com to view active dispute
--   9. Login as kycuser@payguard.com to submit KYC documents

-- ============================================================================
-- ASP.NET USERS TABLE (identity schema)
-- ============================================================================
-- Password hash for "Test@123" (PBKDF2 with ASP.NET Identity):
-- This hash must match ASP.NET Identity's v3 format.
-- These users will need to be registered via the API for proper hashing.
-- Use the /api/auth/register endpoint to create users with correct password hashes.
--
-- For automated testing, use the test auth handler in tests/PayGuard.Web.Tests/TestAuthHandler.cs
--
-- ============================================================================
-- MANUAL REGISTRATION (run via API)
-- ============================================================================
-- To create test users with proper password hashing, run these commands:
--
--   # Register admin
--   curl -X POST https://localhost:5001/api/v1/auth/register \
--     -H "Content-Type: application/json" \
--     -d '{"email":"admin@payguard.com","phone":"08000000001","password":"Test@123","firstName":"Admin","lastName":"User"}'
--
--   # Register buyer
--   curl -X POST https://localhost:5001/api/v1/auth/register \
--     -H "Content-Type: application/json" \
--     -d '{"email":"buyer@payguard.com","phone":"08000000002","password":"Test@123","firstName":"John","lastName":"Buyer"}'
--
--   # Register seller
--   curl -X POST https://localhost:5001/api/v1/auth/register \
--     -H "Content-Type: application/json" \
--     -d '{"email":"seller@payguard.com","phone":"08000000003","password":"Test@123","firstName":"Jane","lastName":"Seller"}'
--
--   # Register support agent
--   curl -X POST https://localhost:5001/api/v1/auth/register \
--     -H "Content-Type: application/json" \
--     -d '{"email":"support@payguard.com","phone":"08000000004","password":"Test@123","firstName":"Sam","lastName":"Support"}'
--
--   # Register dispute test user
--   curl -X POST https://localhost:5001/api/v1/auth/register \
--     -H "Content-Type: application/json" \
--     -d '{"email":"disputant@payguard.com","phone":"08000000005","password":"Test@123","firstName":"Dan","lastName":"Disputant"}'
--
--   # Register KYC test user
--   curl -X POST https://localhost:5001/api/v1/auth/register \
--     -H "Content-Type: application/json" \
--     -d '{"email":"kycuser@payguard.com","phone":"08000000006","password":"Test@123","firstName":"Kay","lastName":"User"}'
--
-- Then assign roles (requires admin JWT token):
--
--   # Get admin token
--   ADMIN_TOKEN=$(curl -s -X POST https://localhost:5001/api/v1/auth/login \
--     -H "Content-Type: application/json" \
--     -d '{"email":"admin@payguard.com","password":"Test@123"}' | jq -r '.accessToken')
--
--   # Assign roles
--   curl -X POST https://localhost:5001/api/v1/admin/users/{userId}/roles \
--     -H "Authorization: Bearer $ADMIN_TOKEN" \
--     -H "Content-Type: application/json" \
--     -d '{"role":"Admin"}'
--
--   curl -X POST https://localhost:5001/api/v1/admin/users/{userId}/roles \
--     -H "Authorization: Bearer $ADMIN_TOKEN" \
--     -H "Content-Type: application/json" \
--     -d '{"role":"Seller"}'

-- ============================================================================
-- SYSTEM CONFIGURATIONS (admin schema)
-- ============================================================================
INSERT INTO admin.system_configurations (id, key, value, description, created_at, updated_at)
VALUES
    ('a0000001-0000-0000-0000-000000000001', 'escrow.default_timeline_days', '7', 'Default number of days for escrow timeline', NOW(), NOW()),
    ('a0000002-0000-0000-0000-000000000002', 'escrow.auto_release_days', '14', 'Days after delivery confirmation before auto-release', NOW(), NOW()),
    ('a0000003-0000-0000-0000-000000000003', 'dispute.auto_escalation_days', '7', 'Days before an open dispute is auto-escalated to UnderReview', NOW(), NOW()),
    ('a0000004-0000-0000-0000-000000000004', 'kyc.document_expiry_days', '365', 'Days before a verified KYC document expires', NOW(), NOW()),
    ('a0000005-0000-0000-0000-000000000005', 'transaction.max_amount', '50000000', 'Maximum transaction amount in default currency', NOW(), NOW()),

    -- Payment adapter config keys (for ConfigDrivenAdapterSelector)
    ('a0000101-0000-0000-0000-000000000001', 'payment.adapter.paystack_enabled', 'true', 'Paystack payment provider enabled', NOW(), NOW()),
    ('a0000101-0000-0000-0000-000000000002', 'payment.adapter.paystack_priority', '1', 'Paystack priority order', NOW(), NOW()),
    ('a0000102-0000-0000-0000-000000000001', 'payment.adapter.flutterwave_enabled', 'true', 'Flutterwave payment provider enabled', NOW(), NOW()),
    ('a0000102-0000-0000-0000-000000000002', 'payment.adapter.flutterwave_priority', '2', 'Flutterwave priority order', NOW(), NOW()),
    ('a0000103-0000-0000-0000-000000000001', 'payment.adapter.mono_enabled', 'false', 'Mono payment provider enabled (backup)', NOW(), NOW()),
    ('a0000103-0000-0000-0000-000000000002', 'payment.adapter.mono_priority', '3', 'Mono priority order', NOW(), NOW()),
    ('a0000104-0000-0000-0000-000000000001', 'payment.adapter.anchor_enabled', 'false', 'Anchor Bank payment provider enabled (backup)', NOW(), NOW()),
    ('a0000104-0000-0000-0000-000000000002', 'payment.adapter.anchor_priority', '4', 'Anchor priority order', NOW(), NOW()),
    ('a0000105-0000-0000-0000-000000000001', 'payment.adapter.suntrust_enabled', 'false', 'SunTrust Bank payment provider enabled (backup)', NOW(), NOW()),
    ('a0000105-0000-0000-0000-000000000002', 'payment.adapter.suntrust_priority', '5', 'SunTrust priority order', NOW(), NOW()),
    ('a0000106-0000-0000-0000-000000000001', 'payment.adapter.providus_enabled', 'false', 'Providus Bank payment provider enabled (backup)', NOW(), NOW()),
    ('a0000106-0000-0000-0000-000000000002', 'payment.adapter.providus_priority', '6', 'Providus priority order', NOW(), NOW()),
    ('a0000107-0000-0000-0000-000000000001', 'payment.adapter.vfd_enabled', 'false', 'VFD Microfinance Bank payment provider enabled (backup)', NOW(), NOW()),
    ('a0000107-0000-0000-0000-000000000002', 'payment.adapter.vfd_priority', '7', 'VFD priority order', NOW(), NOW()),
    ('a0000108-0000-0000-0000-000000000001', 'payment.adapter.mock_enabled', 'true', 'Mock payment provider enabled (dev/testing)', NOW(), NOW()),
    ('a0000108-0000-0000-0000-000000000002', 'payment.adapter.mock_priority', '99', 'Mock priority order (lowest)', NOW(), NOW()),
    ('a0000109-0000-0000-0000-000000000001', 'payment.routing_mode', 'single', 'Payment routing mode: single|manual|auto|user_choice', NOW(), NOW()),
    ('a0000109-0000-0000-0000-000000000002', 'payment.active_provider', 'paystack', 'Active payment provider name (for SingleActive/ManualFailover modes)', NOW(), NOW()),

    -- Identity adapter config keys (KYC provider switching)
    ('a0000201-0000-0000-0000-000000000001', 'identity.adapter.Prembly_enabled', 'true', 'Prembly identity vendor enabled', NOW(), NOW()),
    ('a0000201-0000-0000-0000-000000000002', 'identity.adapter.Prembly_priority', '1', 'Prembly priority order', NOW(), NOW()),
    ('a0000202-0000-0000-0000-000000000001', 'identity.adapter.MockIdentity_enabled', 'true', 'Mock identity vendor enabled (dev/testing)', NOW(), NOW()),
    ('a0000202-0000-0000-0000-000000000002', 'identity.adapter.MockIdentity_priority', '99', 'Mock identity priority order', NOW(), NOW()),
    ('a0000203-0000-0000-0000-000000000001', 'identity.routing_mode', 'single', 'Identity routing mode: single|manual|auto|user_choice', NOW(), NOW()),
    ('a0000203-0000-0000-0000-000000000002', 'identity.active_provider', 'Prembly', 'Active identity provider name', NOW(), NOW()),

    -- IVR adapter config keys
    ('a0000301-0000-0000-0000-000000000001', 'ivr.adapter.AfricaTalking_enabled', 'true', 'Africa Talking IVR provider enabled', NOW(), NOW()),
    ('a0000301-0000-0000-0000-000000000002', 'ivr.adapter.AfricaTalking_priority', '1', 'Africa Talking IVR priority', NOW(), NOW()),
    ('a0000302-0000-0000-0000-000000000001', 'ivr.adapter.Twilio_enabled', 'false', 'Twilio Voice IVR provider enabled (backup)', NOW(), NOW()),
    ('a0000302-0000-0000-0000-000000000002', 'ivr.adapter.Twilio_priority', '2', 'Twilio Voice IVR priority', NOW(), NOW()),
    ('a0000303-0000-0000-0000-000000000001', 'ivr.routing_mode', 'single', 'IVR routing mode: single|manual|auto', NOW(), NOW()),
    ('a0000303-0000-0000-0000-000000000002', 'ivr.active_provider', 'AfricaTalking', 'Active IVR provider name', NOW(), NOW())
ON CONFLICT (key) DO NOTHING;

-- ============================================================================
-- SAMPLE AUDIT LOGS (admin schema)
-- ============================================================================
INSERT INTO admin.audit_logs (id, admin_id, action, entity_type, entity_id, details, created_at)
VALUES
    ('a0000006-0000-0000-0000-000000000006', '00000000-0000-0000-0000-000000000001', 'SystemSeed', 'System', 'seed-001', 'Seed data script executed with test users configuration', NOW());

-- ============================================================================
-- VERIFICATION
-- ============================================================================
SELECT 'Seed data inserted successfully' AS result;
SELECT COUNT(*) || ' configurations' FROM admin.system_configurations;
