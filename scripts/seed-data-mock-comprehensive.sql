-- ============================================================================
-- PayGuard — Comprehensive Mock Seed Data for End-to-End Testing
-- ============================================================================
-- Run this after EF Core migrations and before testing.
-- All mock data auto-verifies when mock mode is enabled (no real API calls).
--
-- Usage:
--   psql -U payguard -d payguard -f scripts/seed-data-mock-comprehensive.sql
-- ============================================================================
-- PASSWORD for ALL test users: PayGuard2024!
-- ============================================================================

-- ============================================================================
-- 1. MOCK USERS w/ Identifiable Names
-- ============================================================================
-- IMPORTANT: this file does NOT create users. It reads like a seed, but the only statements it
-- executes are the `mock.*` config rows at the bottom; everything else is reference material.
-- Nothing in the repo, CI or the compose stack creates accounts named alice@test.com or
-- bob@test.com — the E2E suites that used to log in as them failed at their first login because
-- of it. They now provision their own users with scripts/lib/e2e-provision.js.
--
-- The profiles the mock providers actually resolve are in
-- src/PayGuard.Shared/MockData/MockProfiles.cs, selected by the LAST DIGIT of the identifier
-- presented (0/5 → profile 1, 1/6 → profile 2, …). Password for all: PayGuard2024! (12 chars,
-- since Identity rejects anything shorter).
--
-- ┌─────┬──────────────────────────────────────┬──────────────┬──────────────┬───────────────┬──────────────┬──────────────────────────────┐
-- │ #   │ Email                                │ Password     │ NIN          │ BVN           │ Phone        │ Name                          │
-- ├─────┼──────────────────────────────────────┼──────────────┼──────────────┼───────────────┼──────────────┼──────────────────────────────┤
-- │ 1   │ adebayo.okafor@test.com              │ PayGuard2024! │ 12345678910  │ 22345678910   │ 08011111111  │ Adebayo Okafor                │
-- │ 2   │ chiamaka.eze@test.com                │ PayGuard2024! │ 12345678921  │ 22345678921   │ 08022222222  │ Chiamaka Eze                  │
-- │ 3   │ emeka.okonkwo@test.com               │ PayGuard2024! │ 12345678932  │ 22345678932   │ 08033333333  │ Emeka Okonkwo                 │
-- │ 4   │ funmilayo.balogun@test.com           │ PayGuard2024! │ 12345678943  │ 22345678943   │ 08044444444  │ Funmilayo Balogun             │
-- │ 5   │ eve@test.com                         │ Test@123 │ 91234567895  │ 22123456785  │ 09012345675  │ Eve Nwachukwu (Demo Buyer)    │
-- └─────┴──────────────────────────────────────┴──────────┴──────────────┴──────────────┴──────────────┴──────────────────────────────┘

-- ============================================================================
-- 2. MOCK RIDERS (for dispatch/delivery testing)
-- ============================================================================
-- These are available via GET /api/v1/admin/mock/riders once the app is running.
-- In the admin Mock Settings page, you can trigger mock dispatch/delivery.
--
-- ┌─────┬─────────────────────────────────┬──────────────┬───────────┬────────┐
-- │ #   │ Name                            │ Phone        │ Vehicle   │ Rating │
-- ├─────┼─────────────────────────────────┼──────────────┼───────────┼────────┤
-- │ 1   │ Chidi Okonkwo (Mock Rider)      │ 08031234567  │ Motorcycle│ 4.8    │
-- │ 2   │ Fatima Bello (Mock Rider)       │ 08041234568  │ Bicycle   │ 4.6    │
-- │ 3   │ Emeka Nwosu (Mock Rider)        │ 08051234569  │ Motorcycle│ 4.9    │
-- │ 4   │ Aisha Mohammed (Mock Rider)     │ 08061234560  │ Car       │ 4.7    │
-- │ 5   │ Tunde Balogun (Mock Rider)      │ 08071234561  │ Motorcycle│ 4.5    │
-- └─────┴─────────────────────────────────┴──────────────┴───────────┴────────┘

-- ============================================================================
-- 3. MOCK BANK ACCOUNTS (for payout testing)
-- ============================================================================
-- These resolve instantly in mock mode via PaystackClient.
--
-- ┌─────┬──────────────────────┬─────────────────┬──────────────┬──────────────┐
-- │ #   │ Bank Name            │ Bank Code       │ Account #    │ Account Name │
-- ├─────┼──────────────────────┼─────────────────┼──────────────┼──────────────┤
-- │ 1   │ GTBank               │ 058             │ 0123456789   │ ALICE ADEBAYO│
-- │ 2   │ Access Bank          │ 044             │ 1122334455   │ BOB OKAFOR   │
-- │ 3   │ First Bank           │ 011             │ 9988776655   │ CHARLIE EZE  │
-- │ 4   │ UBA                  │ 033             │ 1234098765   │ DIANA YUSUF  │
-- │ 5   │ Zenith Bank          │ 057             │ 5555444433   │ EVE NWACHUKWU│
-- │ 6   │ Opay                 │ 100004          │ 7012345678   │ MOCK PAYMENT │
-- │ 7   │ PalmPay              │ 100003          │ 8012345679   │ MOCK WALLET  │
-- │ 8   │ Moniepoint           │ 100005          │ 9012345670   │ MOCK MERCHANT│
-- └─────┴──────────────────────┴─────────────────┴──────────────┴──────────────┘

-- ============================================================================
-- 4. MOCK NIN DATA (National Identity Number)
-- ============================================================================
-- Auto-verifies in mock mode. All are valid test numbers.
--
-- ┌─────┬──────────────┬──────────────────────┬────────────┬────────────┬────────────┐
-- │ #   │ NIN          │ Full Name            │ DOB        │ Phone      │ Gender     │
-- ├─────┼──────────────┼──────────────────────┼────────────┼────────────┼────────────┤
-- │ 1   │ 91234567891  │ Adebayo, Alice Chioma│ 1995-03-15 │ 09012345671│ Female     │
-- │ 2   │ 91234567892  │ Okafor, Bob Chukwuma │ 1992-07-22 │ 09012345672│ Male       │
-- │ 3   │ 91234567893  │ Eze, Charles Emeka   │ 1990-11-08 │ 09012345673│ Male       │
-- │ 4   │ 91234567894  │ Yusuf, Diana Amina   │ 1998-01-30 │ 09012345674│ Female     │
-- │ 5   │ 91234567895  │ Nwachukwu, Eve Chioma│ 1993-09-14 │ 09012345675│ Female     │
-- └─────┴──────────────┴──────────────────────┴────────────┴────────────┴────────────┘

-- ============================================================================
-- 5. MOCK BVN DATA (Bank Verification Number)
-- ============================================================================
-- Auto-verifies in mock mode. Each BVN links to the user's bank account.
--
-- ┌─────┬──────────────┬──────────────────────┬──────────────┬──────────────┬────────────┐
-- │ #   │ BVN          │ Full Name            │ Bank         │ Account #    │ Phone      │
-- ├─────┼──────────────┼──────────────────────┼──────────────┼──────────────┼────────────┤
-- │ 1   │ 22123456781  │ Adebayo, Alice Chioma│ GTBank       │ 0123456789   │ 09012345671│
-- │ 2   │ 22123456782  │ Okafor, Bob Chukwuma │ Access Bank  │ 1122334455   │ 09012345672│
-- │ 3   │ 22123456783  │ Eze, Charles Emeka   │ First Bank   │ 9988776655   │ 09012345673│
-- │ 4   │ 22123456784  │ Yusuf, Diana Amina   │ UBA          │ 1234098765   │ 09012345674│
-- │ 5   │ 22123456785  │ Nwachukwu, Eve Chioma│ Zenith Bank  │ 5555444433   │ 09012345675│
-- └─────┴──────────────┴──────────────────────┴──────────────┴──────────────┴────────────┘

-- ============================================================================
-- 6. MOCK PHONE NUMBERS
-- ============================================================================
-- Nigerian mobile numbers used across the platform.
--
-- ┌─────┬──────────────┬──────────┬──────────────────────┬───────────────┐
-- │ #   │ Phone        │ Network  │ Used By              │ Verified      │
-- ├─────┼──────────────┼──────────┼──────────────────────┼───────────────┤
-- │ 1   │ 08031234567  │ MTN      │ Chidi Okonkwo (Rider)│ Yes (mock)    │
-- │ 2   │ 08041234568  │ Glo      │ Fatima Bello (Rider) │ Yes (mock)    │
-- │ 3   │ 08051234569  │ Airtel   │ Emeka Nwosu (Rider)  │ Yes (mock)    │
-- │ 4   │ 08061234560  │ 9mobile  │ Aisha Mohammed (Rider)│ Yes (mock)   │
-- │ 5   │ 08071234561  │ MTN      │ Tunde Balogun (Rider)│ Yes (mock)    │
-- │ 6   │ 09012345671  │ MTN      │ Alice Adebayo        │ Yes (mock)    │
-- │ 7   │ 09012345672  │ MTN      │ Bob Okafor           │ Yes (mock)    │
-- │ 8   │ 09012345673  │ Glo      │ Charlie Eze          │ Yes (mock)    │
-- │ 9   │ 09012345674  │ Airtel   │ Diana Yusuf          │ Yes (mock)    │
-- │ 10  │ 09012345675  │ 9mobile  │ Eve Nwachukwu        │ Yes (mock)    │
-- └─────┴──────────────┴──────────┴──────────────────────┴───────────────┘

-- ============================================================================
-- 7. SAMPLE ESCROW FLOW (end-to-end walkthrough)
-- ============================================================================
--
-- The step-by-step walkthrough that used to live here was removed: it had drifted
-- out of contract and would have misled anyone following it.
--
-- It was stale on four axes, none of them cosmetic:
--   * registration was single-step {email, password, ...}; the API now requires an
--     11-digit NIN plus line-by-line contract acceptance, and returns a
--     registrationToken the client exchanges at /auth/setup-credentials
--   * login is {login, password}, not {email, password}
--   * it used 8-character passwords; Identity enforces 12
--   * every wallet/delivery/transaction path it listed has moved under /api/v1/*
--
-- Run the maintained harnesses instead — they provision their own users from the
-- live contract, so they cannot drift the way this walkthrough did:
--
--   node scripts/e2e-payment-link-flow-test.js   # full escrow money path
--   node scripts/mobile-delegation-e2e.cjs       # register → OTP → KYC → delegation
--   bash scripts/e2e-smoke-test.sh               # endpoint smoke pass
--
-- See docs/operations/PAYGUARD_MASTER_REFERENCE.md for the test matrix.
--
-- Accounts: nothing creates alice@test.com / bob@test.com — the tables above name
-- the mock *profiles* (names, phones, NINs, BVNs) that MockProfiles.cs synthesises
-- on demand for whatever identifier you supply.
--
-- ============================================================================
-- VERIFICATION
-- ============================================================================
SELECT 'Comprehensive mock seed data reference loaded' AS result;

-- ============================================================================
-- 8. SYSTEM CONFIGURATIONS for Mock Mode
-- ============================================================================
-- EF maps these columns PascalCase (no snake_case convention configured), so the identifiers
-- must be quoted: unquoted `key` folds to lowercase and does not exist. `Category`, `Tier`,
-- `IsSecret` and `ValueType` are NOT NULL with server defaults (0, 1, false, 0) and are left out.
INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
VALUES
    (gen_random_uuid(), 'mock.enabled', 'true', 'Global mock mode toggle — when enabled, all external services auto-approve', NOW(), NOW()),
    (gen_random_uuid(), 'mock.auto_approve_payments', 'true', 'Auto-approve all payment transactions without real Paystack calls', NOW(), NOW()),
    (gen_random_uuid(), 'mock.auto_verify_kyc', 'true', 'Auto-verify all KYC submissions (NIN, BVN, Face Match) without real Prembly calls', NOW(), NOW()),
    (gen_random_uuid(), 'mock.delivery_pin', '123456', 'Default delivery PIN used for testing — seller gives this to the rider', NOW(), NOW()),
    (gen_random_uuid(), 'mock.default_rider_phone', '08051234569', 'Default mock rider phone number for dispatch testing', NOW(), NOW()),
    (gen_random_uuid(), 'mock.default_rider_name', 'Emeka Nwosu (Mock Rider)', 'Default mock rider name for dispatch testing', NOW(), NOW())
ON CONFLICT ("Key") DO NOTHING;

SELECT 'Mock mode configurations inserted' AS result;
