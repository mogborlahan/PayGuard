-- PayGuard — Rate Limit Configuration Keys
-- Run this script to seed default rate limit values into the SuperAdmin Configuration System.
-- These are Tier 2 (Sensitive) items — changes require dual SuperAdmin approval.
--
-- Uses only confirmed columns (Id, Key, Value, Description, UpdatedAt, UpdatedBy)
-- which exist in all schema versions. Tier/IsSecret/Version columns may not be present
-- on databases where the AddConfigGovernance migration hasn't been applied yet.
--
-- Usage:
--   psql -h localhost -U payguard -d payguard -f scripts/seed-rate-limit-configs.sql

-- ============================================================
-- USER API (PayGuard.Web) Rate Limits
-- ============================================================

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt", "UpdatedBy")
SELECT gen_random_uuid(), 'RATE_LIMIT_USER_GLOBAL_PER_MIN', '200',
       'User API global rate limit: max requests per minute per IP (default: 200)', NOW(), NOW(), '00000000-0000-0000-0000-000000000000'
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'RATE_LIMIT_USER_GLOBAL_PER_MIN');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt", "UpdatedBy")
SELECT gen_random_uuid(), 'RATE_LIMIT_USER_AUTH_PER_MIN', '10',
       'User API auth endpoints rate limit: max requests per minute per IP (default: 10)', NOW(), NOW(), '00000000-0000-0000-0000-000000000000'
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'RATE_LIMIT_USER_AUTH_PER_MIN');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt", "UpdatedBy")
SELECT gen_random_uuid(), 'RATE_LIMIT_USER_LOGIN_PER_MIN', '5',
       'User API login endpoint: max requests per minute per IP (default: 5)', NOW(), NOW(), '00000000-0000-0000-0000-000000000000'
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'RATE_LIMIT_USER_LOGIN_PER_MIN');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt", "UpdatedBy")
SELECT gen_random_uuid(), 'RATE_LIMIT_USER_REGISTER_PER_MIN', '3',
       'User API register endpoint: max requests per minute per IP (default: 3)', NOW(), NOW(), '00000000-0000-0000-0000-000000000000'
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'RATE_LIMIT_USER_REGISTER_PER_MIN');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt", "UpdatedBy")
SELECT gen_random_uuid(), 'RATE_LIMIT_USER_FORGOT_PASSWORD_PER_5MIN', '3',
       'User API forgot-password endpoint: max requests per 5-minute window per IP (default: 3)', NOW(), NOW(), '00000000-0000-0000-0000-000000000000'
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'RATE_LIMIT_USER_FORGOT_PASSWORD_PER_5MIN');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt", "UpdatedBy")
SELECT gen_random_uuid(), 'RATE_LIMIT_USER_RESET_PASSWORD_PER_5MIN', '5',
       'User API reset-password endpoint: max requests per 5-minute window per IP (default: 5)', NOW(), NOW(), '00000000-0000-0000-0000-000000000000'
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'RATE_LIMIT_USER_RESET_PASSWORD_PER_5MIN');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt", "UpdatedBy")
SELECT gen_random_uuid(), 'RATE_LIMIT_USER_WEBHOOK_PER_MIN', '100',
       'User API webhook endpoint: max requests per minute per IP (default: 100)', NOW(), NOW(), '00000000-0000-0000-0000-000000000000'
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'RATE_LIMIT_USER_WEBHOOK_PER_MIN');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt", "UpdatedBy")
SELECT gen_random_uuid(), 'RATE_LIMIT_USER_PAYLINK_PER_MIN', '20',
       'User API payment link endpoints: max requests per minute per IP (default: 20)', NOW(), NOW(), '00000000-0000-0000-0000-000000000000'
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'RATE_LIMIT_USER_PAYLINK_PER_MIN');

-- ============================================================
-- ADMIN API (PayGuard.AdminApi) Rate Limits
-- ============================================================

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt", "UpdatedBy")
SELECT gen_random_uuid(), 'RATE_LIMIT_ADMIN_GLOBAL_PER_MIN', '300',
       'Admin API global rate limit: max requests per minute per IP (default: 300)', NOW(), NOW(), '00000000-0000-0000-0000-000000000000'
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'RATE_LIMIT_ADMIN_GLOBAL_PER_MIN');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt", "UpdatedBy")
SELECT gen_random_uuid(), 'RATE_LIMIT_ADMIN_LOGIN_PER_MIN', '10',
       'Admin API login endpoint: max requests per minute per IP (default: 10)', NOW(), NOW(), '00000000-0000-0000-0000-000000000000'
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'RATE_LIMIT_ADMIN_LOGIN_PER_MIN');

-- ============================================================
-- Failed Login Lockout
-- ============================================================

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt", "UpdatedBy")
SELECT gen_random_uuid(), 'FAILED_LOGIN_LOCKOUT_THRESHOLD', '5',
       'Failed login attempts before account lockout (default: 5)', NOW(), NOW(), '00000000-0000-0000-0000-000000000000'
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'FAILED_LOGIN_LOCKOUT_THRESHOLD');

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt", "UpdatedBy")
SELECT gen_random_uuid(), 'FAILED_LOGIN_LOCKOUT_WINDOW_MINUTES', '15',
       'Time window for tracking failed login attempts in minutes (default: 15)', NOW(), NOW(), '00000000-0000-0000-0000-000000000000'
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'FAILED_LOGIN_LOCKOUT_WINDOW_MINUTES');

-- ============================================================
-- KYC Verification Rate Limit
-- ============================================================

INSERT INTO admin.system_configurations ("Id", "Key", "Value", "Description", "CreatedAt", "UpdatedAt", "UpdatedBy")
SELECT gen_random_uuid(), 'NIN_BVN_MAX_ATTEMPTS_PER_24H', '5',
       'Maximum KYC verification attempts per user per 24 hours (default: 5)', NOW(), NOW(), '00000000-0000-0000-0000-000000000000'
WHERE NOT EXISTS (SELECT 1 FROM admin.system_configurations WHERE "Key" = 'NIN_BVN_MAX_ATTEMPTS_PER_24H');
