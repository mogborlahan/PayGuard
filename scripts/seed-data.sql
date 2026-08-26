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
-- TEST USERS (matching MockProfiles.cs — names match across NIN/BVN/account)
-- ============================================================================
-- All passwords are: TestPass@123 (meets 12-char Identity policy)
--
-- Profile-driven users: last digit of NIN/BVN/account selects the profile.
--
-- ┌──────────────┬────────────────────────────┬──────────────────┬───────────────────────────┬────────────────┐
-- │ Role         │ Email                      │ Username         │ NIN (last digit → profile) │ Phone          │
-- ├──────────────┼────────────────────────────┼──────────────────┼───────────────────────────┼────────────────┤
-- │ Admin        │ admin@payguard.com         │ admin@payguard   │ (seeded by AdminApi)       │ 08000000000    │
-- │ Buyer        │ adebayo.okafor@test.com    │ adebayo.okafor   │ ...1 (→ profile 0)         │ 08011111111    │
-- │ Seller       │ chiamaka.eze@test.com      │ chiamaka.eze     │ ...2 (→ profile 1)         │ 08022222222    │
-- │ SupportAgent │ emeka.okonkwo@test.com     │ emeka.okonkwo    │ ...3 (→ profile 2)         │ 08033333333    │
-- │ Disputant    │ funmilayo.balogun@test.com │ funmilayo.balogun│ ...4 (→ profile 3)         │ 08044444444    │
-- │ KYC User     │ ibrahim.musa@test.com      │ ibrahim.musa     │ ...5 (→ profile 4)         │ 08055555555    │
-- └──────────────┴────────────────────────────┴──────────────────┴───────────────────────────┴────────────────┘
--
-- IMPORTANT: Users must be created via the 6-step registration API
-- (register → set-email → verify-email → set-phone → verify-phone → setup-credentials)
-- so that ASP.NET Identity password hashes are generated correctly.
-- The NINs below are chosen so the last digit selects the right profile.
--
-- Test Flow:
--   1. Login as adebayo.okafor@test.com, create an escrow with chiamaka.eze@test.com
--   2. Fund the escrow (simulated payment)
--   3. Login as chiamaka.eze@test.com, mark as delivered
--   4. Login as adebayo.okafor@test.com, confirm delivery
--   5. Release funds (settlement ref: TEST-001)
--   6. Login as admin@payguard.com to view dashboard metrics
--   7. Login as emeka.okonkwo@test.com to view/manage disputes
--   8. Login as funmilayo.balogun@test.com to view active dispute
--   9. Login as ibrahim.musa@test.com to submit KYC documents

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
    ('a0000104-0000-0000-0000-000000000002', 'payment.adapter.anchor_priority', '4', 'Anchor Bank priority order', NOW(), NOW()),
    ('a0000105-0000-0000-0000-000000000001', 'payment.adapter.suntrust_enabled', 'false', 'SunTrust Bank payment provider enabled (backup)', NOW(), NOW()),
    ('a0000105-0000-0000-0000-000000000002', 'payment.adapter.suntrust_priority', '5', 'SunTrust Bank priority order', NOW(), NOW()),
    ('a0000106-0000-0000-0000-000000000001', 'payment.adapter.providus_enabled', 'false', 'Providus Bank payment provider enabled (backup)', NOW(), NOW()),
    ('a0000106-0000-0000-0000-000000000002', 'payment.adapter.providus_priority', '6', 'Providus Bank priority order', NOW(), NOW()),
    ('a0000107-0000-0000-0000-000000000001', 'payment.adapter.vfd_enabled', 'false', 'VFD Microfinance Bank payment provider enabled (backup)', NOW(), NOW()),
    ('a0000107-0000-0000-0000-000000000002', 'payment.adapter.vfd_priority', '7', 'VFD priority order', NOW(), NOW()),
    ('a0000108-0000-0000-0000-000000000001', 'payment.adapter.mock_enabled', 'true', 'Mock payment provider enabled (dev/testing)', NOW(), NOW()),
    ('a0000108-0000-0000-0000-000000000002', 'payment.adapter.mock_priority', '99', 'Mock payment provider priority (lowest)', NOW(), NOW()),
    ('a0000109-0000-0000-0000-000000000001', 'payment.routing_mode', 'single', 'Payment routing mode: single|manual|auto|user_choice', NOW(), NOW()),
    ('a0000109-0000-0000-0000-000000000002', 'payment.active_provider', 'paystack', 'Active payment provider name (for SingleActive/ManualFailover modes)', NOW(), NOW()),

    -- Identity adapter config keys (KYC provider switching)
    ('a0000201-0000-0000-0000-000000000001', 'identity.adapter.Prembly_enabled', 'true', 'Prembly identity vendor enabled', NOW(), NOW()),
    ('a0000201-0000-0000-0000-000000000002', 'identity.adapter.Prembly_priority', '1', 'Prembly priority order', NOW(), NOW()),
    ('a0000202-0000-0000-0000-000000000001', 'identity.adapter.MockIdentity_enabled', 'true', 'Mock identity vendor enabled (dev/testing)', NOW(), NOW()),
    ('a0000202-0000-0000-0000-000000000002', 'identity.adapter.MockIdentity_priority', '99', 'Mock identity vendor priority order (lowest)', NOW(), NOW()),
    ('a0000203-0000-0000-0000-000000000001', 'identity.routing_mode', 'single', 'Identity routing mode: single|manual|auto|user_choice', NOW(), NOW()),
    ('a0000203-0000-0000-0000-000000000002', 'identity.active_provider', 'Prembly', 'Active identity provider name', NOW(), NOW()),

    -- Email adapter config keys (for ConfigDrivenAdapterSelector)
    ('a0000401-0000-0000-0000-000000000001', 'email.adapter.mailpit_enabled', 'true', 'Mailpit local SMTP email provider enabled', NOW(), NOW()),
    ('a0000401-0000-0000-0000-000000000002', 'email.adapter.mailpit_priority', '1', 'Mailpit priority', NOW(), NOW()),
    ('a0000402-0000-0000-0000-000000000001', 'email.adapter.mailgun_enabled', 'false', 'Mailgun email provider enabled (backup)', NOW(), NOW()),
    ('a0000402-0000-0000-0000-000000000002', 'email.adapter.mailgun_priority', '2', 'Mailgun priority', NOW(), NOW()),
    ('a0000403-0000-0000-0000-000000000001', 'email.adapter.sendgrid_enabled', 'false', 'SendGrid email provider enabled (backup)', NOW(), NOW()),
    ('a0000403-0000-0000-0000-000000000002', 'email.adapter.sendgrid_priority', '3', 'SendGrid priority', NOW(), NOW()),
    ('a0000404-0000-0000-0000-000000000001', 'email.adapter.mock_enabled', 'false', 'Mock email provider enabled (dev/testing)', NOW(), NOW()),
    ('a0000404-0000-0000-0000-000000000002', 'email.adapter.mock_priority', '99', 'Mock email provider priority (lowest)', NOW(), NOW()),
    ('a0000405-0000-0000-0000-000000000001', 'email.routing_mode', 'single', 'Email routing mode: single|manual|auto', NOW(), NOW()),
    ('a0000405-0000-0000-0000-000000000002', 'email.active_provider', 'mailpit', 'Active email provider name', NOW(), NOW()),

    -- IVR adapter config keys
    ('a0000301-0000-0000-0000-000000000001', 'ivr.adapter.AfricaTalking_enabled', 'true', 'Africa Talking IVR provider enabled', NOW(), NOW()),
    ('a0000301-0000-0000-0000-000000000002', 'ivr.adapter.AfricaTalking_priority', '1', 'Africa Talking IVR priority', NOW(), NOW()),
    ('a0000302-0000-0000-0000-000000000001', 'ivr.adapter.Twilio_enabled', 'false', 'Twilio Voice IVR provider enabled (backup)', NOW(), NOW()),
    ('a0000302-0000-0000-0000-000000000002', 'ivr.adapter.Twilio_priority', '2', 'Twilio Voice IVR priority', NOW(), NOW()),
    ('a0000303-0000-0000-0000-000000000001', 'ivr.routing_mode', 'single', 'IVR routing mode: single|manual|auto', NOW(), NOW()),
    ('a0000303-0000-0000-0000-000000000002', 'ivr.active_provider', 'AfricaTalking', 'Active IVR provider name', NOW(), NOW())
ON CONFLICT (key) DO NOTHING;

-- ============================================================================
-- SEED USERS (via API registration — here we document the curl commands)
-- ============================================================================
-- To create test users with proper password hashing, run these commands:
--
-- # Register buyer (NIN ends in 1 → profile 0 = Adebayo Okafor)
-- curl -X POST http://localhost:5001/api/v1/auth/register \
--   -H "Content-Type: application/json" \
--   -d '{"nin":"11111111111","consentToNinVerification":true,"contractVersion":"v1.0"}'
-- # → set-email: adebayo.okafor@test.com → verify-email: 111111
-- # → set-phone: +2348011111111 → verify-phone: 111111
-- # → setup-credentials: password=TestPass@1234, username=adebayo.okafor
--
-- # Register seller (NIN ends in 2 → profile 1 = Chiamaka Eze)
-- curl -X POST http://localhost:5001/api/v1/auth/register \
--   -H "Content-Type: application/json" \
--   -d '{"nin":"22222222222","consentToNinVerification":true,"contractVersion":"v1.0"}'
-- # → set-email: chiamaka.eze@test.com → verify-email: 111111
-- # → set-phone: +2348022222222 → verify-phone: 111111
-- # → setup-credentials: password=TestPass@1234, username=chiamaka.eze
--
-- NIN mapping (last digit → MockProfiles.Profiles[]):
--   12345678910 (ends 0) → profile 0: Adebayo Okafor  (buyer)
--   12345678921 (ends 1) → profile 1: Chiamaka Eze     (seller)
--   12345678932 (ends 2) → profile 2: Emeka Okonkwo    (support)
--   12345678943 (ends 3) → profile 3: Funmilayo Balogun (disputant)
--   12345678954 (ends 4) → profile 4: Ibrahim Musa     (kyc user)
--
-- BVN mapping (same rule — last digit selects profile):
--   22345678910 (ends 0) → profile 0: Adebayo Okafor
--   22345678921 (ends 1) → profile 1: Chiamaka Eze
--   22345678932 (ends 2) → profile 2: Emeka Okonkwo
--   22345678943 (ends 3) → profile 3: Funmilayo Balogun
--   22345678954 (ends 4) → profile 4: Ibrahim Musa
--
-- Bank accounts (last digit selects profile):
--   0123456789 (ends 9→4) → WRONG — use profile's BankAccount field instead.
--   See MockProfiles.Profiles[].BankAccount for the canonical account numbers.

-- ============================================================================
-- SAMPLE AUDIT LOGS (admin schema)
-- ============================================================================
INSERT INTO admin.audit_logs (id, admin_id, action, entity_type, entity_id, details, created_at)
VALUES
    ('a0000006-0000-0000-0000-000000000006', '00000000-0000-0000-0000-000000000001', 'SystemSeed', 'System', 'seed-001', 'Seed data script executed with shared MockProfiles', NOW());

-- ============================================================================
-- VERIFICATION
-- ============================================================================
SELECT 'Seed data inserted successfully' AS result;
SELECT COUNT(*) || ' configurations' FROM admin.system_configurations;
