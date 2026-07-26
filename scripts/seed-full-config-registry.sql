-- =============================================================================
-- PayGuard — Full Configuration Registry (§13.3)
-- =============================================================================
-- Seeds the admin.system_configurations table with ALL config keys defined
-- in the PAYGUARD_UNIFIED_HARDENING_SPEC_v4 §13.3.
--
-- Usage:
--   psql -h localhost -U payguard -d payguard -f scripts/seed-full-config-registry.sql
--
-- Each INSERT is idempotent (WHERE NOT EXISTS). Run as many times as needed.
-- =============================================================================

-- ============================================================
-- MONEY & FEES (Tier 2 — Sensitive, dual-approval)
-- ============================================================
INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'BUYER_FEE_BPS', '100',
       'Buyer platform fee in basis points (100 bps = 1%). Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'BUYER_FEE_BPS');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'SELLER_FEE_BPS', '100',
       'Seller platform fee in basis points (100 bps = 1%). Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'SELLER_FEE_BPS');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'MIN_TRANSACTION_AMOUNT_KOBO', '10000',
       'Minimum transaction amount in kobo (10000 kobo = NGN 100). Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'MIN_TRANSACTION_AMOUNT_KOBO');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'MAX_TRANSACTION_AMOUNT_KOBO', '1000000000',
       'Maximum transaction amount in kobo (1B kobo = NGN 10M). Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'MAX_TRANSACTION_AMOUNT_KOBO');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'REFUND_POLICY_MATRIX', '{"seller_fault":"full_refund","buyer_remorse":"partial_90pct","fraud":"full_refund"}',
       'Fault-based refund rules as JSON: seller_fault, buyer_remorse, fraud. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'REFUND_POLICY_MATRIX');

-- ============================================================
-- TIMING WINDOWS
-- ============================================================
INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'PAYMENT_WINDOW_MINUTES', '1440',
       'Time window for buyer to fund an escrow before auto-cancel (1440 min = 24h). Tier 1.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'PAYMENT_WINDOW_MINUTES');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'INSPECTION_WINDOW_MIN_HOURS', '24',
       'Minimum inspection window for buyer to check delivered item before auto-release. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'INSPECTION_WINDOW_MIN_HOURS');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'INSPECTION_WINDOW_MAX_HOURS', '168',
       'Maximum inspection window (168h = 7 days). Must be >= MIN. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'INSPECTION_WINDOW_MAX_HOURS');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'INSPECTION_WINDOW_BY_CATEGORY', '{"electronics":72,"fashion":48,"vehicles":168,"machinery":168}',
       'Per-category inspection window override map in hours. Empty object means use global. Tier 1.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'INSPECTION_WINDOW_BY_CATEGORY');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'AUTO_RELEASE_DAYS', '14',
       'Days after delivery confirmation before funds auto-release if buyer takes no action. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'AUTO_RELEASE_DAYS');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'DISPUTE_EVIDENCE_WINDOW_HOURS', '72',
       'Time window for each party to submit evidence after a dispute is opened. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'DISPUTE_EVIDENCE_WINDOW_HOURS');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'DISPUTE_AUTO_ESCALATION_DAYS', '7',
       'Days after dispute opened before it auto-escalates to senior admin if no resolution. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'DISPUTE_AUTO_ESCALATION_DAYS');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'APPEAL_WINDOW_HOURS', '48',
       'Time window for disputing a dispute resolution decision. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'APPEAL_WINDOW_HOURS');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'APPEAL_ELIGIBLE_MIN_KOBO', '500000',
       'Minimum transaction amount in kobo for appeal eligibility (500000 kobo = NGN 5000). Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'APPEAL_ELIGIBLE_MIN_KOBO');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'PAYMENT_LINK_DEFAULT_EXPIRY_DAYS', '30',
       'Default expiry days for generated payment links. Tier 1.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'PAYMENT_LINK_DEFAULT_EXPIRY_DAYS');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'PENDING_PAYMENT_REMINDER_INTERVAL_HOURS', '24',
       'Interval in hours between pending payment reminder notifications. Tier 1.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'PENDING_PAYMENT_REMINDER_INTERVAL_HOURS');

-- ============================================================
-- BaaS / PAYMENT PROVIDERS (Tier 3 — Critical)
-- ============================================================
INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'PROVIDER_PAYSTACK_ENABLED', 'true',
       'Enable/disable Paystack as a payment provider. Tier 3.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'PROVIDER_PAYSTACK_ENABLED');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'PROVIDER_PAYSTACK_PRIORITY', '1',
       'Routing priority for Paystack (lower = higher priority). Tier 3.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'PROVIDER_PAYSTACK_PRIORITY');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'PROVIDER_ROUTING_MODE', 'SingleActive',
       'BaaS routing mode: SingleActive, ManualFailover, AutomaticFailover, UserChoice. Tier 3.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'PROVIDER_ROUTING_MODE');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'AUTO_FAILOVER_ERROR_RATE_THRESHOLD', '0.1',
       'Error rate threshold (0.0-1.0) triggering automatic failover. Tier 3.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'AUTO_FAILOVER_ERROR_RATE_THRESHOLD');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'AUTO_FAILOVER_TIMEOUT_MS', '5000',
       'Timeout in ms triggering automatic failover. Tier 3.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'AUTO_FAILOVER_TIMEOUT_MS');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'WEBHOOK_IDEMPOTENCY_TTL_HOURS', '24',
       'TTL for webhook idempotency cache entries. Tier 1.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'WEBHOOK_IDEMPOTENCY_TTL_HOURS');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'OUTBOUND_RETRY_MAX_ATTEMPTS', '3',
       'Maximum retry attempts for outbound payment operations. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'OUTBOUND_RETRY_MAX_ATTEMPTS');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'OUTBOUND_RETRY_BACKOFF_MS', '1000',
       'Initial backoff in ms for retry (exponential: 1s, 2s, 4s...). Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'OUTBOUND_RETRY_BACKOFF_MS');

-- ============================================================
-- IDENTITY VERIFICATION (Tier 2, except vendor selection Tier 3)
-- ============================================================
INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'IDENTITY_ACTIVE_VENDOR', 'Prembly',
       'Active identity verification vendor name. Tier 3.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'IDENTITY_ACTIVE_VENDOR');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'FACE_MATCH_CONFIDENCE_THRESHOLD', '0.5',
       'Minimum confidence score (0.0-1.0) for face-match verification to pass. NEEDS BUSINESS DECISION. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'FACE_MATCH_CONFIDENCE_THRESHOLD');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'NAME_CROSS_MATCH_SIMILARITY_THRESHOLD', '0.6',
       'Minimum Jaccard similarity score (0.0-1.0) for name cross-match. NEEDS BUSINESS DECISION. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'NAME_CROSS_MATCH_SIMILARITY_THRESHOLD');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'DOB_MISMATCH_HANDLING', 'auto_review',
       'How to handle DOB mismatches: auto_review (flag for admin) or block. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'DOB_MISMATCH_HANDLING');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'REGISTRATION_EXPIRY_DAYS', '7',
       'Days before an incomplete registration expires and is purged. Tier 1.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'REGISTRATION_EXPIRY_DAYS');

-- ============================================================
-- FRAUD & RISK (Tier 2)
-- ============================================================
INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'FRAUD_AMOUNT_THRESHOLD_KOBO', '5000000',
       'Transaction amount in kobo above which triggers high-risk scoring (5M kobo = NGN 50K). Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'FRAUD_AMOUNT_THRESHOLD_KOBO');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'FRAUD_NEW_USER_POINTS', '15',
       'Fraud score points added for new users (created within 30 days). Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'FRAUD_NEW_USER_POINTS');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'FRAUD_VELOCITY_MAX_TXNS_PER_24H', '10',
       'Maximum transactions per 24h before velocity scoring triggers. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'FRAUD_VELOCITY_MAX_TXNS_PER_24H');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'FRAUD_DEVIATION_MULTIPLIER', '3.0',
       'Multiplier of average transaction amount above which triggers deviation flag. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'FRAUD_DEVIATION_MULTIPLIER');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'FRAUD_LOW_RISK_MAX_SCORE', '24',
       'Maximum score for Low risk classification (0-24). Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'FRAUD_LOW_RISK_MAX_SCORE');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'FRAUD_MEDIUM_RISK_MAX_SCORE', '49',
       'Maximum score for Medium risk classification (25-49). Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'FRAUD_MEDIUM_RISK_MAX_SCORE');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'FRAUD_HIGH_RISK_MAX_SCORE', '74',
       'Maximum score for High risk classification (50-74). 75+ is Critical. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'FRAUD_HIGH_RISK_MAX_SCORE');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'FRAUD_TRUST_SCORE_WEIGHT', '0.3',
       'Weight of user trust score in overall fraud calculation (0.0-1.0). Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'FRAUD_TRUST_SCORE_WEIGHT');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'VPN_DETECTION_ENABLED', 'true',
       'Enable VPN/proxy detection on registration and login. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'VPN_DETECTION_ENABLED');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'VPN_BLOCKING_MODE', 'fail_closed',
       'VPN detection mode: fail_closed (block if VPN), fail_open (warn only), strict (block). Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'VPN_BLOCKING_MODE');

-- ============================================================
-- SECURITY & ACCESS
-- ============================================================
INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'JWT_EXPIRY_MINUTES', '60',
       'JWT access token lifetime in minutes. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'JWT_EXPIRY_MINUTES');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'REFRESH_TOKEN_LIFETIME_DAYS', '7',
       'Refresh token lifetime in days. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'REFRESH_TOKEN_LIFETIME_DAYS');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'DEVICE_BINDING_REQUIRED', 'true',
       'Require cryptographic device binding for all user sessions. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'DEVICE_BINDING_REQUIRED');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'MAKER_CHECKER_THRESHOLD_KOBO', '0',
       'Amount in kobo above which fund movement requires dual approval. 0 = all amounts. ALWAYS Tier 3. Tier 3.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'MAKER_CHECKER_THRESHOLD_KOBO');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'PASSWORD_MIN_LENGTH', '8',
       'Minimum password length for all users. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'PASSWORD_MIN_LENGTH');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'PASSWORD_REQUIRE_SPECIAL_CHARS', 'true',
       'Require at least one special character in user passwords. Tier 2.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'PASSWORD_REQUIRE_SPECIAL_CHARS');

-- ============================================================
-- NOTIFICATIONS (Tier 1)
-- ============================================================
INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'NOTIFICATION_SMS_ENABLED', 'true',
       'Enable/disable SMS notification channel globally. Tier 1.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'NOTIFICATION_SMS_ENABLED');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'NOTIFICATION_EMAIL_ENABLED', 'true',
       'Enable/disable email notification channel globally. Tier 1.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'NOTIFICATION_EMAIL_ENABLED');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'NOTIFICATION_PUSH_ENABLED', 'true',
       'Enable/disable push notification channel globally. Tier 1.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'NOTIFICATION_PUSH_ENABLED');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt")
SELECT gen_random_uuid(), 'DIGEST_FREQUENCY_HOURS', '24',
       'Notification digest frequency in hours. Tier 1.', NOW(), NOW()
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'DIGEST_FREQUENCY_HOURS');

-- ============================================================
-- VERIFICATION
-- ============================================================
SELECT COUNT(*) AS "Config keys seeded" FROM admin.system_configurations;
