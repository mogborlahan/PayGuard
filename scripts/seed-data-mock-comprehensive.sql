-- ============================================================================
-- PayGuard — Comprehensive Mock Seed Data for End-to-End Testing
-- ============================================================================
-- Run this after EF Core migrations and before testing.
-- All mock data auto-verifies when mock mode is enabled (no real API calls).
--
-- Usage:
--   psql -U payguard -d payguard -f scripts/seed-data-mock-comprehensive.sql
-- ============================================================================
-- PASSWORD for ALL test users: Test@123
-- ============================================================================

-- ============================================================================
-- 1. MOCK USERS w/ Identifiable Names
-- ============================================================================
-- These users are created via the API or admin panel. The table below shows
-- the credentials needed for each mock profile.
--
-- ┌─────┬──────────────────────────────────────┬──────────┬──────────────┬──────────────┬──────────────┬──────────────────────────────┐
-- │ #   │ Email                                │ Password │ NIN          │ BVN          │ Phone        │ Name / Role                  │
-- ├─────┼──────────────────────────────────────┼──────────┼──────────────┼──────────────┼──────────────┼──────────────────────────────┤
-- │ 1   │ alice@test.com                       │ Test@123 │ 91234567891  │ 22123456781  │ 09012345671  │ Alice Adebayo (Demo Buyer)    │
-- │ 2   │ bob@test.com                         │ Test@123 │ 91234567892  │ 22123456782  │ 09012345672  │ Bob Okafor (Demo Seller)      │
-- │ 3   │ charlie@test.com                     │ Test@123 │ 91234567893  │ 22123456783  │ 09012345673  │ Charlie Eze (Demo Buyer/Seller) │
-- │ 4   │ diana@test.com                       │ Test@123 │ 91234567894  │ 22123456784  │ 09012345674  │ Diana Yusuf (Demo Seller)     │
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
-- STEP 1: Register Alice as a buyer
--   POST /api/auth/register
--   {"email":"alice@test.com","password":"Test@123","firstName":"Alice (Demo Buyer)","lastName":"Adebayo"}
--
-- STEP 2: Login as Alice
--   POST /api/auth/login
--   {"login":"alice@test.com","password":"Test@123"}
--
-- STEP 3: Complete KYC (all auto-verify in mock mode)
--   POST /api/kyc/verify-nin  {"nin":"91234567891"}
--   POST /api/kyc/face-match  {"imageUrl":"https://mock-storage.com/selfie.jpg"}
--   POST /api/kyc/verify-bvn  {"bvn":"22123456781"}
--
-- STEP 4: Add payout bank account
--   POST /api/wallet/bank
--   {"bankCode":"058","accountNumber":"0123456789","bankName":"GTBank"}
--
-- STEP 5: Register Bob as a seller (repeat steps 1-4 with Bob's credentials)
--   bob@test.com / Test@123 / NIN:91234567892 / BVN:22123456782
--   Bank: Access Bank (044) / Account: 1122334455
--
-- STEP 6: Bob creates a payment link
--   POST /api/payment-links/create
--   {"title":"iPhone 14 Pro Max","description":"Brand new iPhone 14 Pro Max, 256GB, Deep Purple",
--    "unitPrice":950000,"currency":"NGN","quantity":1}
--
-- STEP 7: Alice (buyer) opens the payment link and funds the escrow
--   GET /api/payment-links/{token}
--   → Mock mode auto-approves payment
--
-- STEP 8: Bob dispatches the item via mock rider
--   POST /api/delivery/{transactionId}/dispatch
--   {"riderName":"Emeka Nwosu (Mock Rider)","riderPhone":"08051234569","dispatchType":"InformalRider"}
--
-- STEP 9: Alice confirms delivery
--   POST /api/transactions/{transactionId}/confirm-delivery
--   → Funds released to Bob
--
-- ============================================================================
-- VERIFICATION
-- ============================================================================
SELECT 'Comprehensive mock seed data reference loaded' AS result;

-- ============================================================================
-- 8. SYSTEM CONFIGURATIONS for Mock Mode
-- ============================================================================
INSERT INTO admin.system_configurations (id, key, value, description, created_at, updated_at)
VALUES
    (gen_random_uuid(), 'mock.enabled', 'true', 'Global mock mode toggle — when enabled, all external services auto-approve', NOW(), NOW()),
    (gen_random_uuid(), 'mock.auto_approve_payments', 'true', 'Auto-approve all payment transactions without real Paystack calls', NOW(), NOW()),
    (gen_random_uuid(), 'mock.auto_verify_kyc', 'true', 'Auto-verify all KYC submissions (NIN, BVN, Face Match) without real Prembly calls', NOW(), NOW()),
    (gen_random_uuid(), 'mock.delivery_pin', '123456', 'Default delivery PIN used for testing — seller gives this to the rider', NOW(), NOW()),
    (gen_random_uuid(), 'mock.default_rider_phone', '08051234569', 'Default mock rider phone number for dispatch testing', NOW(), NOW()),
    (gen_random_uuid(), 'mock.default_rider_name', 'Emeka Nwosu (Mock Rider)', 'Default mock rider name for dispatch testing', NOW(), NOW())
ON CONFLICT (key) DO NOTHING;

SELECT 'Mock mode configurations inserted' AS result;
