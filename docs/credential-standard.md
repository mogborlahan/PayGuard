# PayGuard Credential Standard

## Overview

This document specifies the uniform credential standards for all account types in the PayGuard system: web users, mobile clients, admin users, and test accounts. All credentials follow a consistent pattern to simplify onboarding, testing, and production deployment.

---

## 1. Password Policy

| Requirement | Value | Notes |
|---|---|---|
| **Minimum Length** | 12 characters | enforced via `RegularExpression` attribute in `AuthRequests.cs` |
| **Uppercase Required** | At least 1 | `/^(?=.{12}$)(?=.{0,999}*[A-Z])/` |
| **Lowercase Required** | At least 1 | `/(?=.{0,999}*[a-z])/` |
| **Digit Required** | At least 1 | `/(?=.{0,999}*[0-9])/` |
| **Special Character** | At least 1 | `/(?=.{0,999}*[^A-Za-z0-9])/` |
| **Password Regex** | `/^(?=.{12}$)(?=.{0,999}*[A-Z])(?=.{0,999}*[a-z])(?=.{0,999}*[0-9])(?=.{0,999}*[^A-Za-z0-9]).*$/` | Applied to `ChangePasswordRequest.NewPassword` |

**Example compliant passwords:**
- `PayGuard2024!`
- `Secure@Pay123`
- `AdminPass42!`

**Non-compliant:** `password`, `123456789012`, `abcdefghijkl`

---

## 2. Uniform Credential Schemes

### 2.1 Admin (SuperAdmin) Bootstrap Credentials

| Field | Value | Source |
|---|---|---|
| **Email** | `admin@payguard.com` | Hardcoded in `SeedDefaultAdminAsync` |
| **Password** | Configured via `Admin:BootstrapPassword` in `.env` | Read from config in `Program.cs` line 1290 |
| **Default (if not set)** | Generated strong password (logged as warning) | `AdminController.GenerateStrongPassword()` |
| **MustChangePassword** | `true` on first login | Set by `MustChangePasswordFilter` |
| **Role** | `SuperAdmin` | Assigned during seed |

**Production .env setup:**
```
Admin:BootstrapPassword=PayGuard2024!
```

**Development default:** A strong random password is generated on first run and logged warning.

---

### 2.2 Web/Mobile Regular User

| Field | Value | Notes |
|---|---|---|
| **Email** | User-provided during registration | No default |
| **Password** | Must meet 12-char complexity regex | Validated on `ChangePassword` and registration |
| **Password (initial set)** | Provided by onboarding flow or temp password | See `ForgotPassword` flow |
| **OTP (SendVoiceOtp)** | Rate-limited to `RATE_LIMIT_USER_AUTH_PER_MIN` | `[EnableRateLimiting("Auth")]` on controller |

**Registration:** Users create credentials via the web/mobile signup flow. No uniform default.

---

### 2.3 Test/Mock Accounts (Development Only)

| Account Type | Email | Password | Role |
|---|---|---|---|
| **Admin Mock** | `admin-mock@payguard.com` | `PayGuard2024!` | `SuperAdmin` |
| **Buyer Mock** | `buyer-mock@payguard.com` | `PayGuard2024!` | (no role) |
| **Seller Mock** | `seller-mock@payguard.com` | `PayGuard2024!` | (no role) |

**Location:** `src/PayGuard.AdminApi/Controllers/MockController.cs` line 813
**Usage:** Integration tests and manual development testing.

**Note:** These passwords meet the 12-char Identity policy with uppercase, lowercase, digit, and special character. Selected from `MockProfiles.cs` for end-to-end registration/KYC verification testing.\
\
**Profile-to-Credential Mapping (by last digit):**
| Profile | Name | NIN (last digit) | BVN (last digit) | Email | Phone | Bank Account |
|---|---|---|---|---|---|---|
| 0 / 5 | Adebayo Okafor | 12345678910 | 22345678910 | adebayo.okafor@test.com | 08011111111 | 0123456780 |
| 1 / 6 | Chiamaka Eze | 12345678921 | 22345678921 | chamaaka.eze@test.com | 08022222222 | 0234567891 |
| 2 / 7 | Emeka Okonkwo | 12345678932 | 22345678932 | emeka.okonkwo@test.com | 08033333333 | 0345678922 |
| 3 / 8 | Funmilayo Balogun | 12345678943 | 22345678943 | funmilayo.balogun@test.com | 08044444444 | 0456789033 |
| 4 / 9 | Ibrahim Musa | 12345678954 | 22345678954 | ibrahim.musa@test.com | 08055555555 | 0567890144 |

These profiles are selected from `MockProfiles.cs` by the last digit of the NIN/BVN/account number, ensuring consistent names across all identity data for end-to-end testing without name mismatches.

---

### 2.4 API Client Credentials (Mobile)

| Field | Value | Notes |
|---|---|---|
| **API Base URL (dev)** | `http://10.0.2.2:5001` (Android emulator) <br> `http://localhost:5001` (iOS simulator/web) | Defined in `src/PayGuard.Mobile/src/utils/network.ts` |
| **Reduce-Motion** | `shouldShowNetworkDiscoveryLogs()` gates console logs | respects `AccessibilityInfo.isReduceMotionEnabled()` |
| **CORS Allow Origins** | `localhost:5000-5002`, `127.0.0.1:5000-5002`, `localhost:3000`, `localhost:5173` | See `src/PayGuard.Web/Middleware/CorsMiddleware.cs` |

---

## 3. Seed/Init Flow

The admin seed flow runs during application startup (Program.cs, after scope creation):

1. **Bootstrap KYC columns** on `AspNetUsers` table (adds `UserType`, `DeviceId`, `Username`, `NinVerified`, etc.)
2. **Bootstrap consent_acceptances table**
3. **Bootstrap escrow tables** (delivery_records, return_records, rider_reputation)
4. **Bootstrap session management tables** (user_sessions, session_event_logs, refresh_token_usage_log)
5. **Bootstrap trust score tables** (scoring.trust_score_snapshots, scoring.trust_score_event_ledger)
6. **Seed roles** (`SuperAdmin`, `SupportAgent`, `Admin`, `ConfigApprover`) via `SeedRolesAsync`
7. **Seed default admin** via `SeedDefaultAdminAsync` — creates `admin@payguard.com` with bootstrap password
8. **Seed admin accounts** via `SeedAdminAccountsAsync` — creates additional admin accounts

**To re-seed with uniform credentials:**
1. Set `Admin:BootstrapPassword` in `.env` (e.g., `PayGuard2024!`)
2. Restart the admin API — the default admin will be created/reset with this password
3. All new users must register with passwords meeting the 12-char complexity regex

---

## 4. Credential Migration / Reset

### 4.1 Reset the Admin Bootstrap Password

1. Update `Admin:BootstrapPassword` in your `.env` file
2. Restart the Admin API container/process
3. The default admin (`admin@payguard.com`) will be recreated with the new password
4. `MustChangePassword` is set to `true` — admin must change password on first login

### 4.2 Reset All Test Mock Passwords

1. Edit `src/PayGuard.AdminApi/Controllers/MockController.cs`
2. Change `private const string MockPassword = "PayGuard2024!";` — the uniform 12-char compliant password for all mock/test accounts
3. Rebuild and restart

### 4.3 Web/Mobile User Password Reset

Use the `ForgotPassword` / `SendVoiceOtp` flow with rate limiting enforced via `[EnableRateLimiting("Auth")]`.

---

## 5. Security Notes

- ⚠️ **Never commit real credentials to version control.** Keep `.env` values out of git.
- ✅ Use the password regex `/^(?=.{12}$)(?=.{0,999}*[A-Z])(?=.{0,999}*[a-z])(?=.{0,999}*[0-9])(?=.{0,999}*[^A-Za-z0-9]).*$/` to validate all new passwords.
- ✅ Rate limiting is enforced on `ForgotPassword` and `SendVoiceOtp` via `[EnableRateLimiting("Auth")]`.
- ✅ CSP headers are configured in `SecurityHeadersMiddleware.cs` (P3 #11).
- ✅ StatusBadge accessibility includes `accessibilityLabel` (P3 #10).
- ✅ Reduce-motion gating prevents console spam for users who have enabled this system setting.

---

## 6. Changelog

| Date | Change |
|---|---|
| 2026-11-06 | Initial credential standard documentation — unified password regex, admin bootstrap, mock credentials, test flow |
| 2026-11-05 | Password complexity regex added to `ChangePasswordRequest.NewPassword` in `AuthRequests.cs` |
| 2026-11-05 | `[EnableRateLimiting("Auth")]` added to `SendVoiceOtp` in `AuthController.cs` |

---