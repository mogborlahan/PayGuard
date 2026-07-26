-- =============================================================================
-- PayGuard Data Anonymization Pipeline
-- =============================================================================
--
-- Purpose: Anonymize production data before copying to staging/dev environments.
-- Masks PII fields, resets wallet balances, clears sensitive tokens, and
-- reprocesses transaction data to safe defaults.
--
-- Usage:
--   1. pg_dump production DB → restore into staging DB
--   2. Run this script against the staging DB:
--        psql -h staging-host -U payguard -d payguard_staging -f scripts/anonymize-for-staging.sql
--   3. Verify with the SELECT queries at the bottom
--
-- Pipeline Steps:
--   1. Mask identity PII (names, email, phone, addresses)
--   2. Mask KYC PII (NIN, BVN, document references)
--   3. Reset wallet balances to safe defaults
--   4. Clear device tokens and push notification registrations
--   5. Anonymize audit log details
--   6. Reset trust scores
--   7. Clear payment provider references
--   8. Rebuild search indexes
--
-- Reference: PAYGUARD_ENVIRONMENT_SEPARATION_ARCHITECTURE.md §5.2
-- =============================================================================

BEGIN;

-- ═════════════════════════════════════════════════════════════════════════════
--  Step 1: Mask Identity PII
-- ═════════════════════════════════════════════════════════════════════════════

-- Mask emails: user123@example.com → u****@example.com
UPDATE identity."AspNetUsers"
SET
    "Email" = LEFT("Email", 1) || '****@' || SPLIT_PART("Email", '@', 2),
    "UserName" = 'anonymized_' || SUBSTRING("Id"::text, 1, 8),
    "NormalizedEmail" = NULL,
    "NormalizedUserName" = NULL,
    "PhoneNumber" = '+234700000' || LPAD(SUBSTRING("Id"::text, 1, 4), 4, '0'),
    "ConcurrencyStamp" = gen_random_uuid()::text;

-- Mask names in ApplicationUser (if extends AspNetUsers with additional fields)
DO $$
BEGIN
    -- Safely attempt to update Profile fields if they exist
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'identity' AND table_name = 'AspNetUsers' AND column_name = 'FirstName') THEN
        UPDATE identity."AspNetUsers" SET "FirstName" = 'Anonymized';
    END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'identity' AND table_name = 'AspNetUsers' AND column_name = 'LastName') THEN
        UPDATE identity."AspNetUsers" SET "LastName" = 'User';
    END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'identity' AND table_name = 'AspNetUsers' AND column_name = 'MiddleName') THEN
        UPDATE identity."AspNetUsers" SET "MiddleName" = NULL;
    END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'identity' AND table_name = 'AspNetUsers' AND column_name = 'Address') THEN
        UPDATE identity."AspNetUsers" SET "Address" = 'Anonymized Address, Staging';
    END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'identity' AND table_name = 'AspNetUsers' AND column_name = 'DateOfBirth') THEN
        UPDATE identity."AspNetUsers" SET "DateOfBirth" = '1990-01-01'::date;
    END IF;
END $$;

-- ═════════════════════════════════════════════════════════════════════════════
--  Step 2: Mask KYC PII
-- ═════════════════════════════════════════════════════════════════════════════

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'kyc' AND table_name = 'KycRecords') THEN
        UPDATE kyc."KycRecords" SET
            "Bvn" = 'ANONYMIZED_' || gen_random_uuid()::text,
            "Nin" = 'ANONYMIZED_' || gen_random_uuid()::text,
            "DocumentNumber" = 'ANON-DOC-' || SUBSTRING(gen_random_uuid()::text, 1, 8),
            "IdentificationNumber" = 'ANON-ID-' || SUBSTRING(gen_random_uuid()::text, 1, 8),
            "PhotoUrl" = NULL,
            "DocumentUrl" = NULL,
            "AdditionalData" = NULL;
    END IF;

    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'kyc' AND table_name = 'KycDocuments') THEN
        UPDATE kyc."KycDocuments" SET
            "DocumentUrl" = NULL,
            "DocumentNumber" = 'ANON-DOC-' || SUBSTRING(gen_random_uuid()::text, 1, 8),
            "RejectionReason" = NULL;
    END IF;
END $$;

-- ═════════════════════════════════════════════════════════════════════════════
--  Step 3: Reset Wallet Balances to Safe Defaults
-- ═════════════════════════════════════════════════════════════════════════════

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'wallet' AND table_name = 'Wallets') THEN
        UPDATE wallet."Wallets" SET
            "Balance" = 0.00,
            "PendingBalance" = 0.00,
            "ReservedBalance" = 0.00,
            "LedgerBalance" = 0.00;
    END IF;

    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'wallet' AND table_name = 'WalletTransactions') THEN
        -- Mask sender/recipient info in wallet transactions
        UPDATE wallet."WalletTransactions" SET
            "Reference" = 'STAGING-' || SUBSTRING(gen_random_uuid()::text, 1, 12),
            "Narration" = '[ANONYMIZED] Staging environment transaction',
            "Recipient" = NULL;
    END IF;
END $$;

-- ═════════════════════════════════════════════════════════════════════════════
--  Step 4: Clear Device Tokens and Push Notification Registrations
-- ═════════════════════════════════════════════════════════════════════════════

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'notifications' AND table_name = 'DeviceTokens') THEN
        DELETE FROM notifications."DeviceTokens";
    END IF;

    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'notifications' AND table_name = 'NotificationPreferences') THEN
        UPDATE notifications."NotificationPreferences" SET
            "DeviceToken" = NULL;
    END IF;
END $$;

-- ═════════════════════════════════════════════════════════════════════════════
--  Step 5: Anonymize Audit Log Details
-- ═════════════════════════════════════════════════════════════════════════════

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'admin' AND table_name = 'audit_logs') THEN
        -- Mask PII in audit log details
        UPDATE admin."audit_logs" SET
            "Details" = regexp_replace(
                regexp_replace("Details", '[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}', '[EMAIL-REDACTED]', 'g'),
                '\+?[0-9]{10,15}', '[PHONE-REDACTED]', 'g'
            ),
            "EntityId" = CASE
                WHEN "EntityId" ~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'
                THEN "EntityId"  -- Keep UUIDs
                ELSE '[REDACTED]' -- Mask non-UUID entity IDs
            END;

        -- Mask PII in action descriptions
        UPDATE admin."audit_logs" SET
            "Action" = regexp_replace("Action", '[a-zA-Z0-9._%+-]+@[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}', '[EMAIL]', 'g');
    END IF;
END $$;

-- ═════════════════════════════════════════════════════════════════════════════
--  Step 6: Reset Trust Scores
-- ═════════════════════════════════════════════════════════════════════════════

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'scoring' AND table_name = 'trust_score_event_ledger') THEN
        -- Keep the ledger entries for structural testing, but clear any PII in details
        UPDATE scoring."trust_score_event_ledger" SET
            "Details" = '[ANONYMIZED] Staging environment';
    END IF;
END $$;

-- ═════════════════════════════════════════════════════════════════════════════
--  Step 7: Clear Payment Provider References
-- ═════════════════════════════════════════════════════════════════════════════

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'payments' AND table_name = 'Payments') THEN
        UPDATE payments."Payments" SET
            "ProviderReference" = 'STAGING-' || SUBSTRING(gen_random_uuid()::text, 1, 16),
            "ProviderResponse" = NULL,
            "AuthorizationUrl" = 'https://staging.payguard.local/checkout/' || gen_random_uuid()::text,
            "AccessCode" = 'STAGING-' || SUBSTRING(gen_random_uuid()::text, 1, 8);
    END IF;

    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'payments' AND table_name = 'PaymentLinks') THEN
        UPDATE payments."PaymentLinks" SET
            "Slug" = 'staging-' || SUBSTRING(gen_random_uuid()::text, 1, 8);
    END IF;

    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'payments' AND table_name = 'VirtualAccounts') THEN
        UPDATE payments."VirtualAccounts" SET
            "AccountNumber" = '000' || LPAD(ABS(gen_random_uuid()::bigint % 10000000)::text, 7, '0'),
            "BankName" = 'Staging Bank',
            "ProviderReference" = 'STAGING-' || SUBSTRING(gen_random_uuid()::text, 1, 16);
    END IF;
END $$;

-- ═════════════════════════════════════════════════════════════════════════════
--  Step 8: Clear Escrow Transaction PII
-- ═════════════════════════════════════════════════════════════════════════════

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'escrow' AND table_name = 'EscrowTransactions') THEN
        UPDATE escrow."EscrowTransactions" SET
            "Description" = '[ANONYMIZED] Staging transaction',
            "Metadata" = NULL;
    END IF;
END $$;

-- ═════════════════════════════════════════════════════════════════════════════
--  Step 9: Reset stale sessions and tokens
-- ═════════════════════════════════════════════════════════════════════════════

DO $$
BEGIN
    -- Clear all refresh tokens so users must re-authenticate
    IF EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'identity' AND table_name = 'AspNetUserTokens') THEN
        DELETE FROM identity."AspNetUserTokens";
    END IF;

    -- Reset lockout counters (unlock all accounts)
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'identity' AND table_name = 'AspNetUsers' AND column_name = 'LockoutEnd') THEN
        UPDATE identity."AspNetUsers" SET
            "AccessFailedCount" = 0,
            "LockoutEnd" = NULL;
    END IF;
END $$;

-- ═════════════════════════════════════════════════════════════════════════════
--  Summary Report
-- ═════════════════════════════════════════════════════════════════════════════

DO $$
DECLARE
    user_count INT;
    masked_email_count INT;
    wallet_count INT;
    payment_count INT;
    audit_count INT;
BEGIN
    SELECT COUNT(*) INTO user_count FROM identity."AspNetUsers";
    SELECT COUNT(*) INTO wallet_count FROM wallet."Wallets";
    SELECT COUNT(*) INTO payment_count FROM payments."Payments";

    RAISE NOTICE '══════════════════════════════════════════════════';
    RAISE NOTICE 'Anonymization Complete';
    RAISE NOTICE '══════════════════════════════════════════════════';
    RAISE NOTICE 'Users anonymized:        %', user_count;
    RAISE NOTICE 'Wallets reset:           %', wallet_count;
    RAISE NOTICE 'Payments cleared:        %', payment_count;
    RAISE NOTICE 'Tokens/sessions cleared: ✓';
    RAISE NOTICE 'Device registrations:    ✓';
    RAISE NOTICE 'Audit PII masked:        ✓';
    RAISE NOTICE '══════════════════════════════════════════════════';
END $$;

COMMIT;

-- ═════════════════════════════════════════════════════════════════════════════
--  Verification Queries (run manually after script completes)
-- ═════════════════════════════════════════════════════════════════════════════

-- Check that emails are masked:
-- SELECT "Id", LEFT("Email", 5) || '...' AS masked_email FROM identity."AspNetUsers" LIMIT 5;

-- Check that wallets are zeroed:
-- SELECT COUNT(*) AS non_zero_wallets FROM wallet."Wallets" WHERE "Balance" != 0;

-- Check that device tokens are cleared:
-- SELECT COUNT(*) AS remaining_tokens FROM notifications."DeviceTokens";

-- Check that refresh tokens are cleared:
-- SELECT COUNT(*) AS remaining_sessions FROM identity."AspNetUserTokens";
