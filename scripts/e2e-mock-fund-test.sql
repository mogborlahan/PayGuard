-- PayGuard E2E Mock Fund Test
-- ============================================================================
-- Creates a funded escrow transaction directly in the database so you can
-- test the delivery → confirm → release flow without going through the
-- Paystack payment gateway.
--
-- Requirements:
--   1. Users with KYC completed and EscrowIDs must exist in the database.
--      Run the app first and register via /api/v1/auth/register.
--   2. Replace BUYER_USER_ID and SELLER_USER_ID below with actual user GUIDs
--      from your identity.AspNetUsers table.
--
-- Usage:
--   1. First find your user IDs:
--      docker exec payguard-postgres psql -U payguard -d payguard -c "
--        SELECT id, email, first_name, last_name, kyCStatus
--        FROM identity.AspNetUsers
--        ORDER BY created_at DESC
--        LIMIT 10;"
--
--   2. Update the BUYER_ID and SELLER_ID constants below with the actual GUIDs
--
--   3. Then run:
--      docker exec -i payguard-postgres psql -U payguard -d payguard < scripts/e2e-mock-fund-test.sql
-- ============================================================================

BEGIN;

-- ═══════════════════════════════════════════════════════════════════════════
-- CONFIGURATION — Replace these with actual user GUIDs from your database
-- ═══════════════════════════════════════════════════════════════════════════
-- Run this to find them:
-- docker exec payguard-postgres psql -U payguard -d payguard -c "SELECT id, email, first_name, last_name, kyCStatus FROM identity.AspNetUsers ORDER BY created_at DESC LIMIT 10;"
--
-- Then copy the GUIDs below:

DO $$
DECLARE
    -- userone@payguard.com: 019fa09e-2655-766d-be0a-640e070652fc (KYC Verified ✓, EscrowId: TTX88B5Y3)
    -- usertwo@payguard.com: 019fa0b3-43ee-70ba-bd98-59f012cc3d5d (KYC Verified ✓, EscrowId: E7U3XM6TZ)
    buyer_id UUID := '019fa09e-2655-766d-be0a-640e070652fc';
    seller_id UUID := '019fa0b3-43ee-70ba-bd98-59f012cc3d5d';
    txn_id UUID := gen_random_uuid();
    txn_ref TEXT;
    payment_id UUID := gen_random_uuid();
    payment_ref TEXT;
BEGIN
    -- Generate a human-readable reference
    txn_ref := 'MOCK-' || TO_CHAR(NOW(), 'YYMMDDHH24MI') || '-' || UPPER(SUBSTRING(gen_random_uuid()::text, 1, 4));
    payment_ref := 'MOCK-PSTK-' || REPLACE(gen_random_uuid()::text, '-', '')::text;

    -- ═══════════════════════════════════════════════════════════════════════
    -- 1. INSERT TRANSACTION IN "FUNDED" STATUS
    -- ═══════════════════════════════════════════════════════════════════════
    -- Status 2 = Funded, LockedBuyerAccountId = buyer (matching Transaction constructor)
    INSERT INTO escrow.transactions (
        "Id", "Reference", "BuyerId", "SellerId", "Amount", "Currency",
        "Description", "Status", "TimelineDays",
        "LockedBuyerAccountId",
        "CreatedAt", "FundedAt", "UpdatedAt"
    ) VALUES (
        txn_id, txn_ref, buyer_id, seller_id, 50000.00, 'NGN',
        'Mock E2E Test — iPhone 14 Pro Max 256GB', 2, 7,
        buyer_id,
        NOW() - INTERVAL '1 hour', NOW(), NOW()
    );

    -- ═══════════════════════════════════════════════════════════════════════
    -- 2. INSERT TRANSACTION EVENT (Created → Funded)
    -- ═══════════════════════════════════════════════════════════════════════
    INSERT INTO escrow.transaction_events (
        "Id", "TransactionId", "FromStatus", "ToStatus",
        "ActorId", "Reason", "FraudScore", "FraudLevel", "FraudAction",
        "CreatedAt", "UpdatedAt"
    ) VALUES
        (gen_random_uuid(), txn_id, 0, 1, buyer_id, 'Transaction created (mock)', NULL, NULL, NULL, NOW() - INTERVAL '1 hour', NOW()),
        (gen_random_uuid(), txn_id, 1, 2, buyer_id, 'Buyer funded escrow (mock)', NULL, NULL, NULL, NOW(), NOW());

    -- ═══════════════════════════════════════════════════════════════════════
    -- 3. INSERT MOCK PAYMENT RECORD
    -- ═══════════════════════════════════════════════════════════════════════
    -- Note: Status is integer in the DB: 0=Pending, 1=Success, 2=Failed
    INSERT INTO payments.payments (
        "Id", "TransactionId", "UserId", "Amount", "Currency",
        "Status", "PaystackReference", "PaystackAccessCode",
        "CreatedAt", "UpdatedAt"
    ) VALUES (
        payment_id, txn_id, buyer_id, 50000.00, 'NGN',
        1, payment_ref, 'MOCK-ACC-' || SUBSTRING(gen_random_uuid()::text, 1, 8),
        NOW(), NOW()
    );

    -- ═══════════════════════════════════════════════════════════════════════
    -- 4. INSERT LEDGER ENTRY (Funding)
    -- ═══════════════════════════════════════════════════════════════════════
    INSERT INTO escrow.ledger_entries (
        "Id", "TransactionId", "EntryType", "AmountKobo", "BalanceKobo",
        "ActorId", "ExternalReference", "Reason",
        "CreatedAt", "UpdatedAt"
    ) VALUES (
        gen_random_uuid(), txn_id, 0, 5000000, 5000000,
        buyer_id, payment_ref, 'Buyer funded escrow (mock)',
        NOW(), NOW()
    );

    -- ═══════════════════════════════════════════════════════════════════════
    -- RESULT
    -- ═══════════════════════════════════════════════════════════════════════
    RAISE NOTICE '============================================================';
    RAISE NOTICE 'MOCK FUNDED TRANSACTION CREATED';
    RAISE NOTICE 'Transaction ID: %', txn_id;
    RAISE NOTICE 'Reference: %', txn_ref;
    RAISE NOTICE 'Buyer (userone@payguard.com):   %', buyer_id;
    RAISE NOTICE 'Seller (usertwo@payguard.com):  %', seller_id;
    RAISE NOTICE 'Amount: ₦50,000.00';
    RAISE NOTICE 'Payment Ref: %', payment_ref;
    RAISE NOTICE '============================================================';
    RAISE NOTICE '';
    RAISE NOTICE 'To test the delivery flow, login as the SELLER and call:';
    RAISE NOTICE '  POST /api/v1/escrow/%/start-delivery', txn_id;
    RAISE NOTICE 'Then as BUYER:';
    RAISE NOTICE '  POST /api/v1/escrow/%/confirm-delivery', txn_id;
    RAISE NOTICE 'Then as SELLER:';
    RAISE NOTICE '  POST /api/v1/escrow/%/release', txn_id;
    RAISE NOTICE '  Body: {"settlementRef": "TEST-001"}';
END $$;

COMMIT;
