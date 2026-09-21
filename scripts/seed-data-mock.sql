-- ============================================================================
-- PayGuard — Mock Test User Seed Data
-- ============================================================================
-- ⚠️  LEGACY / NOT REFERENCED. Nothing in the repo, CI or the compose stack runs this file,
--     and it has drifted from the product:
--       · it inserts a password hash for the 8-character "Test@123", which the Identity policy
--         (Password.RequiredLength = 12) will not set through any API — the hash only works
--         because hashing pre-dates the policy, so these are accounts with a sub-policy password
--       · OTPs are the 4-digit "1111"; VerifyEmailRequest/VerifyPhoneRequest require exactly 6
--       · it inserts identity rows directly, bypassing the registration, consent and KYC flows
--     Prefer the mock flow (POST /api/mock/flow) or provision users through the API — see
--     scripts/lib/e2e-provision.js, which the maintained E2E suites use. Kept only for
--     reference; do not run it against a shared database.
-- ============================================================================
-- This script inserts 5 pre-registered mock users for end-to-end testing.
-- Each user has:
--   - A verified NIN and BVN (matching the PremblyIdentityAdapter mock profiles)
--   - A verified email and phone (mock OTP: 1111)
--   - A pre-verified KYC document
--   - Seller role assigned
--   - A single 9-character EscrowIdentityId (valid checksum, spec §2.1: one
--     escrow identity per user — buyer/seller are transaction roles, not
--     separate identities)
--
-- Mock OTP password: 1111 (accepted universally by OtpService)
--
-- Usage:
--   psql -h localhost -U payguard -d payguard -f scripts/seed-data-mock.sql
-- ============================================================================

-- ============================================================================
-- USER 1: "User One" — NIN 91234567891, BVN 22123456781
-- Email: userone@test.com, Phone: 09012345671
-- Bank: First Bank (011) — 0123456789
-- ============================================================================
INSERT INTO "AspNetUsers" (
    "Id", "UserName", "NormalizedUserName", "Email", "NormalizedEmail",
    "EmailConfirmed", "PhoneNumber", "PhoneNumberConfirmed",
    "FirstName", "LastName", "KYCStatus",
    "NinVerified", "NinVerificationRef", "NinNumber",
    "BvnVerified", "BvnVerificationRef",
    "FaceMatched", "FaceMatchRef",
    "EmailVerified", "PhoneVerified",
    "BankName", "BankAccountNumber", "BankAccountName", "BankVerificationRef",
    "BuyerTrustScore", "TrustScore",
    "EscrowIdentityId",
    "SecurityStamp", "ConcurrencyStamp",
    "LockoutEnabled", "AccessFailedCount",
    "PasswordHash", "RequireOtp",
    "CreatedAt", "UpdatedAt"
)
SELECT
    '00000000-0000-0000-0000-000000000001'::uuid,
    'userone', 'USERONE',
    'userone@test.com', 'USERONE@TEST.COM',
    TRUE, '09012345671', TRUE,
    'Adebayo', 'Okafor', 1,            -- KYCStatus = Verified
    TRUE, 'MOCK-NIN-USERONE-001', '91234567891',
    TRUE, 'MOCK-BVN-USERONE-001',
    TRUE, 'MOCK-FACE-USERONE-001',
    TRUE, TRUE,
    'First Bank', '0123456789', 'Adebayo Okafor', 'MOCK-BANK-USERONE-001',
    38, 38,                             -- Max buyer trust score
    'USERAA22Z',
    'SEC' || gen_random_uuid()::text, 'CON' || gen_random_uuid()::text,
    FALSE, 0,
    -- Password hash for "Test@123" (same as seed data convention)
    'AQAAAAIAAYagAAAAEMxYqJ0vK3R8hL9z2W5b7c4d6e8f0g1h2i3j4k5l6m7n8o9p0q1r2s3t4u5v6w7x8y9z0',
    FALSE,
    NOW() - INTERVAL '7 days', NOW()
WHERE NOT EXISTS (SELECT 1 FROM "AspNetUsers" WHERE "Email" = 'userone@test.com');

-- Assign Seller role
INSERT INTO "AspNetUserRoles" ("UserId", "RoleId")
SELECT '00000000-0000-0000-0000-000000000001'::uuid, r."Id"
FROM "AspNetRoles" r
WHERE r."Name" = 'Seller'
  AND NOT EXISTS (
    SELECT 1 FROM "AspNetUserRoles" ur
    WHERE ur."UserId" = '00000000-0000-0000-0000-000000000001'::uuid
      AND ur."RoleId" = r."Id"
  );

-- Pre-verified KYC document
INSERT INTO "KycDocuments" ("Id", "UserId", "DocumentType", "FileUrl", "Status", "SubmittedAt", "ReviewedAt", "ReviewerId")
SELECT
    gen_random_uuid(), '00000000-0000-0000-0000-000000000001'::uuid,
    'NationalId', 'https://placehold.co/800x600?text=User+One+ID', 'Verified',
    NOW() - INTERVAL '6 days', NOW() - INTERVAL '5 days',
    '99999999-9999-9999-9999-999999999999'::uuid
WHERE NOT EXISTS (
    SELECT 1 FROM "KycDocuments" WHERE "UserId" = '00000000-0000-0000-0000-000000000001'::uuid
);

-- ============================================================================
-- USER 2: "User Two" — NIN 91234567892, BVN 22123456782
-- Email: usertwo@test.com, Phone: 09012345672
-- Bank: GTBank (058) — 0234567890
-- ============================================================================
INSERT INTO "AspNetUsers" (
    "Id", "UserName", "NormalizedUserName", "Email", "NormalizedEmail",
    "EmailConfirmed", "PhoneNumber", "PhoneNumberConfirmed",
    "FirstName", "LastName", "KYCStatus",
    "NinVerified", "NinVerificationRef", "NinNumber",
    "BvnVerified", "BvnVerificationRef",
    "FaceMatched", "FaceMatchRef",
    "EmailVerified", "PhoneVerified",
    "BankName", "BankAccountNumber", "BankAccountName", "BankVerificationRef",
    "BuyerTrustScore", "TrustScore",
    "EscrowIdentityId",
    "SecurityStamp", "ConcurrencyStamp",
    "LockoutEnabled", "AccessFailedCount",
    "PasswordHash",
    "RequireOtp",
    "CreatedAt", "UpdatedAt"
)
SELECT
    '00000000-0000-0000-0000-000000000002'::uuid,
    'usertwo', 'USERTWO',
    'usertwo@test.com', 'USERTWO@TEST.COM',
    TRUE, '09012345672', TRUE,
    'Chiamaka', 'Eze', 1,
    TRUE, 'MOCK-NIN-USERTWO-002', '91234567892',
    TRUE, 'MOCK-BVN-USERTWO-002',
    TRUE, 'MOCK-FACE-USERTWO-002',
    TRUE, TRUE,
    'GTBank', '0234567890', 'Chiamaka Eze', 'MOCK-BANK-USERTWO-002',
    38, 38,
    'USERBB33F',
    'SEC' || gen_random_uuid()::text, 'CON' || gen_random_uuid()::text,
    FALSE, 0,
    'AQAAAAIAAYagAAAAEMxYqJ0vK3R8hL9z2W5b7c4d6e8f0g1h2i3j4k5l6m7n8o9p0q1r2s3t4u5v6w7x8y9z0',
    FALSE,
    NOW() - INTERVAL '7 days', NOW()
WHERE NOT EXISTS (SELECT 1 FROM "AspNetUsers" WHERE "Email" = 'usertwo@test.com');

INSERT INTO "AspNetUserRoles" ("UserId", "RoleId")
SELECT '00000000-0000-0000-0000-000000000002'::uuid, r."Id"
FROM "AspNetRoles" r
WHERE r."Name" = 'Seller'
  AND NOT EXISTS (
    SELECT 1 FROM "AspNetUserRoles" ur
    WHERE ur."UserId" = '00000000-0000-0000-0000-000000000002'::uuid
      AND ur."RoleId" = r."Id"
  );

INSERT INTO "KycDocuments" ("Id", "UserId", "DocumentType", "FileUrl", "Status", "SubmittedAt", "ReviewedAt", "ReviewerId")
SELECT
    gen_random_uuid(), '00000000-0000-0000-0000-000000000002'::uuid,
    'NationalId', 'https://placehold.co/800x600?text=User+Two+ID', 'Verified',
    NOW() - INTERVAL '6 days', NOW() - INTERVAL '5 days',
    '99999999-9999-9999-9999-999999999999'::uuid
WHERE NOT EXISTS (
    SELECT 1 FROM "KycDocuments" WHERE "UserId" = '00000000-0000-0000-0000-000000000002'::uuid
);

-- ============================================================================
-- USER 3: "User Three" — NIN 91234567893, BVN 22123456783
-- Email: userthree@test.com, Phone: 09012345673
-- Bank: UBA (033) — 0345678901
-- ============================================================================
INSERT INTO "AspNetUsers" (
    "Id", "UserName", "NormalizedUserName", "Email", "NormalizedEmail",
    "EmailConfirmed", "PhoneNumber", "PhoneNumberConfirmed",
    "FirstName", "LastName", "KYCStatus",
    "NinVerified", "NinVerificationRef", "NinNumber",
    "BvnVerified", "BvnVerificationRef",
    "FaceMatched", "FaceMatchRef",
    "EmailVerified", "PhoneVerified",
    "BankName", "BankAccountNumber", "BankAccountName", "BankVerificationRef",
    "BuyerTrustScore", "TrustScore",
    "EscrowIdentityId",
    "SecurityStamp", "ConcurrencyStamp",
    "LockoutEnabled", "AccessFailedCount",
    "PasswordHash",
    "RequireOtp",
    "CreatedAt", "UpdatedAt"
)
SELECT
    '00000000-0000-0000-0000-000000000003'::uuid,
    'userthree', 'USERTHREE',
    'userthree@test.com', 'USERTHREE@TEST.COM',
    TRUE, '09012345673', TRUE,
    'Emeka', 'Okonkwo', 1,
    TRUE, 'MOCK-NIN-USERTHREE-003', '91234567893',
    TRUE, 'MOCK-BVN-USERTHREE-003',
    TRUE, 'MOCK-FACE-USERTHREE-003',
    TRUE, TRUE,
    'United Bank for Africa (UBA)', '0345678901', 'Emeka Okonkwo', 'MOCK-BANK-USERTHREE-003',
    38, 38,
    'USERCC44T',
    'SEC' || gen_random_uuid()::text, 'CON' || gen_random_uuid()::text,
    FALSE, 0,
    'AQAAAAIAAYagAAAAEMxYqJ0vK3R8hL9z2W5b7c4d6e8f0g1h2i3j4k5l6m7n8o9p0q1r2s3t4u5v6w7x8y9z0',
    FALSE,
    NOW() - INTERVAL '7 days', NOW()
WHERE NOT EXISTS (SELECT 1 FROM "AspNetUsers" WHERE "Email" = 'userthree@test.com');

INSERT INTO "AspNetUserRoles" ("UserId", "RoleId")
SELECT '00000000-0000-0000-0000-000000000003'::uuid, r."Id"
FROM "AspNetRoles" r
WHERE r."Name" = 'Seller'
  AND NOT EXISTS (
    SELECT 1 FROM "AspNetUserRoles" ur
    WHERE ur."UserId" = '00000000-0000-0000-0000-000000000003'::uuid
      AND ur."RoleId" = r."Id"
  );

INSERT INTO "KycDocuments" ("Id", "UserId", "DocumentType", "FileUrl", "Status", "SubmittedAt", "ReviewedAt", "ReviewerId")
SELECT
    gen_random_uuid(), '00000000-0000-0000-0000-000000000003'::uuid,
    'NationalId', 'https://placehold.co/800x600?text=User+Three+ID', 'Verified',
    NOW() - INTERVAL '6 days', NOW() - INTERVAL '5 days',
    '99999999-9999-9999-9999-999999999999'::uuid
WHERE NOT EXISTS (
    SELECT 1 FROM "KycDocuments" WHERE "UserId" = '00000000-0000-0000-0000-000000000003'::uuid
);

-- ============================================================================
-- USER 4: "User Four" — NIN 91234567894, BVN 22123456784
-- Email: userfour@test.com, Phone: 09012345674
-- Bank: Access Bank (044) — 0456789012
-- ============================================================================
INSERT INTO "AspNetUsers" (
    "Id", "UserName", "NormalizedUserName", "Email", "NormalizedEmail",
    "EmailConfirmed", "PhoneNumber", "PhoneNumberConfirmed",
    "FirstName", "LastName", "KYCStatus",
    "NinVerified", "NinVerificationRef", "NinNumber",
    "BvnVerified", "BvnVerificationRef",
    "FaceMatched", "FaceMatchRef",
    "EmailVerified", "PhoneVerified",
    "BankName", "BankAccountNumber", "BankAccountName", "BankVerificationRef",
    "BuyerTrustScore", "TrustScore",
    "EscrowIdentityId",
    "SecurityStamp", "ConcurrencyStamp",
    "LockoutEnabled", "AccessFailedCount",
    "PasswordHash",
    "RequireOtp",
    "CreatedAt", "UpdatedAt"
)
SELECT
    '00000000-0000-0000-0000-000000000004'::uuid,
    'userfour', 'USERFOUR',
    'userfour@test.com', 'USERFOUR@TEST.COM',
    TRUE, '09012345674', TRUE,
    'Funmilayo', 'Balogun', 1,
    TRUE, 'MOCK-NIN-USERFOUR-004', '91234567894',
    TRUE, 'MOCK-BVN-USERFOUR-004',
    TRUE, 'MOCK-FACE-USERFOUR-004',
    TRUE, TRUE,
    'Access Bank', '0456789012', 'Funmilayo Balogun', 'MOCK-BANK-USERFOUR-004',
    38, 38,
    'USERDD557',
    'SEC' || gen_random_uuid()::text, 'CON' || gen_random_uuid()::text,
    FALSE, 0,
    'AQAAAAIAAYagAAAAEMxYqJ0vK3R8hL9z2W5b7c4d6e8f0g1h2i3j4k5l6m7n8o9p0q1r2s3t4u5v6w7x8y9z0',
    FALSE,
    NOW() - INTERVAL '7 days', NOW()
WHERE NOT EXISTS (SELECT 1 FROM "AspNetUsers" WHERE "Email" = 'userfour@test.com');

INSERT INTO "AspNetUserRoles" ("UserId", "RoleId")
SELECT '00000000-0000-0000-0000-000000000004'::uuid, r."Id"
FROM "AspNetRoles" r
WHERE r."Name" = 'Seller'
  AND NOT EXISTS (
    SELECT 1 FROM "AspNetUserRoles" ur
    WHERE ur."UserId" = '00000000-0000-0000-0000-000000000004'::uuid
      AND ur."RoleId" = r."Id"
  );

INSERT INTO "KycDocuments" ("Id", "UserId", "DocumentType", "FileUrl", "Status", "SubmittedAt", "ReviewedAt", "ReviewerId")
SELECT
    gen_random_uuid(), '00000000-0000-0000-0000-000000000004'::uuid,
    'NationalId', 'https://placehold.co/800x600?text=User+Four+ID', 'Verified',
    NOW() - INTERVAL '6 days', NOW() - INTERVAL '5 days',
    '99999999-9999-9999-9999-999999999999'::uuid
WHERE NOT EXISTS (
    SELECT 1 FROM "KycDocuments" WHERE "UserId" = '00000000-0000-0000-0000-000000000004'::uuid
);

-- ============================================================================
-- USER 5: "User Five" — NIN 91234567895, BVN 22123456785
-- Email: userfive@test.com, Phone: 09012345675
-- Bank: Stanbic IBTC (221) — 0567890123
-- ============================================================================
INSERT INTO "AspNetUsers" (
    "Id", "UserName", "NormalizedUserName", "Email", "NormalizedEmail",
    "EmailConfirmed", "PhoneNumber", "PhoneNumberConfirmed",
    "FirstName", "LastName", "KYCStatus",
    "NinVerified", "NinVerificationRef", "NinNumber",
    "BvnVerified", "BvnVerificationRef",
    "FaceMatched", "FaceMatchRef",
    "EmailVerified", "PhoneVerified",
    "BankName", "BankAccountNumber", "BankAccountName", "BankVerificationRef",
    "BuyerTrustScore", "TrustScore",
    "EscrowIdentityId",
    "SecurityStamp", "ConcurrencyStamp",
    "LockoutEnabled", "AccessFailedCount",
    "PasswordHash",
    "RequireOtp",
    "CreatedAt", "UpdatedAt"
)
SELECT
    '00000000-0000-0000-0000-000000000005'::uuid,
    'userfive', 'USERFIVE',
    'userfive@test.com', 'USERFIVE@TEST.COM',
    TRUE, '09012345675', TRUE,
    'Ibrahim', 'Musa', 1,
    TRUE, 'MOCK-NIN-USERFIVE-005', '91234567895',
    TRUE, 'MOCK-BVN-USERFIVE-005',
    TRUE, 'MOCK-FACE-USERFIVE-005',
    TRUE, TRUE,
    'Stanbic IBTC Bank', '0567890123', 'Ibrahim Musa', 'MOCK-BANK-USERFIVE-005',
    38, 38,
    'USEREE66M',
    'SEC' || gen_random_uuid()::text, 'CON' || gen_random_uuid()::text,
    FALSE, 0,
    'AQAAAAIAAYagAAAAEMxYqJ0vK3R8hL9z2W5b7c4d6e8f0g1h2i3j4k5l6m7n8o9p0q1r2s3t4u5v6w7x8y9z0',
    FALSE,
    NOW() - INTERVAL '7 days', NOW()
WHERE NOT EXISTS (SELECT 1 FROM "AspNetUsers" WHERE "Email" = 'userfive@test.com');

INSERT INTO "AspNetUserRoles" ("UserId", "RoleId")
SELECT '00000000-0000-0000-0000-000000000005'::uuid, r."Id"
FROM "AspNetRoles" r
WHERE r."Name" = 'Seller'
  AND NOT EXISTS (
    SELECT 1 FROM "AspNetUserRoles" ur
    WHERE ur."UserId" = '00000000-0000-0000-0000-000000000005'::uuid
      AND ur."RoleId" = r."Id"
  );

INSERT INTO "KycDocuments" ("Id", "UserId", "DocumentType", "FileUrl", "Status", "SubmittedAt", "ReviewedAt", "ReviewerId")
SELECT
    gen_random_uuid(), '00000000-0000-0000-0000-000000000005'::uuid,
    'NationalId', 'https://placehold.co/800x600?text=User+Five+ID', 'Verified',
    NOW() - INTERVAL '6 days', NOW() - INTERVAL '5 days',
    '99999999-9999-9999-9999-999999999999'::uuid
WHERE NOT EXISTS (
    SELECT 1 FROM "KycDocuments" WHERE "UserId" = '00000000-0000-0000-0000-000000000005'::uuid
);

-- ============================================================================
-- Summary
-- ============================================================================
SELECT '✅ Mock users seeded:' AS "Info"
UNION ALL
SELECT '- userone@test.com / userone / Test@123 / NIN 91234567891 / BVN 22123456781'
UNION ALL
SELECT '- usertwo@test.com / usertwo / Test@123 / NIN 91234567892 / BVN 22123456782'
UNION ALL
SELECT '- userthree@test.com / userthree / Test@123 / NIN 91234567893 / BVN 22123456783'
UNION ALL
SELECT '- userfour@test.com / userfour / Test@123 / NIN 91234567894 / BVN 22123456784'
UNION ALL
SELECT '- userfive@test.com / userfive / Test@123 / NIN 91234567895 / BVN 22123456785';
