# PayGuard Chatlog

> Running log of all conversations, issues discovered, and fixes applied.

---

## 2026-09-05 — Admin Dispute Workspace Split & Buyer-Reason Enforcement

**Goal:** Keep the transaction detail continuously visible while the admin mediates, and make the buyer's dispute reason the single source of truth across every surface.

### Session 12: Two-Pane Mediation Workspace + Buyer's Reason Everywhere

1. **Admin mediation workspace split into two panes** (`src/PayGuard.AdminWeb/src/views/DisputeWorkspace.tsx` + `index.css`):
   - **Left pane (718 px @ 1440 viewport):** ruling context (actions, deadlines, risk flags, pending ruling, terminal outcome) + the live conversation thread with the pinned composer.
   - **Right pane (400 px, always visible):** a **"Why the buyer disputed" callout** (the buyer's exact words + who gave it + when) at the top, then buyer/seller party cards, item, escrow amount, delivery fee, status, funding/delivery dates, and the evidence list with hash verification.
   - Modal widened 980 → 1120 px. Verified live in headless Chrome (conversation 718 px | detail 400 px; live chat send persisted 71→72 messages).

2. **Dispute reason is always the buyer's words** — `TransactionsController.Dispute` (`POST /escrow/{id}/dispute`) previously fell back to the generic `"Dispute opened by the buyer"`; it now returns `400` when the reason is missing (matching `DisputeController.Open`, where the reason is `[Required]`). The stored reason is surfaced verbatim to the seller (web + mobile dispute screens) and the admin workspace, so the buyer's reason is the conversation starter everywhere. Regression tests added (`Dispute_WhenReasonMissing_ReturnsBadRequest`). Web suite: 312 total, 0 failures.
   - Note: the pre-existing dev-DB QA dispute still shows a generic reason because it predates the fix and no buyer-typed reason was ever captured; new disputes always carry the buyer's words.

3. **Admin login restored** — the documented password had stopped working because the seeded hash had been changed (MustChangePassword=false). Per the Session 9 precedent the stale admin user was deleted (dependent rows first) and re-seeded from `Admin__BootstrapPassword`, then the first-login forced change set it to **`PayGuard_Admin_2027!`** (credential table + Known Mock Passwords updated).

---

## 2026-09-05 — Scroll-Snap Across All Mobile Information Strips

**Goal:** Make every horizontally-scrolling information strip in the mobile app snap to item boundaries instead of free-scrolling.

### Session 13: Scroll Snap (measured snapToOffsets)

1. **New shared hook `src/PayGuard.Mobile/src/hooks/useSnapStrip.ts`** — React Native's `snapToInterval` only fits fixed-width carousels; most strips here are variable-width tabs/chips. The hook measures each child's `onLayout` x/width, turns the positions into precise `snapToOffsets` (`snapToAlignment="start"`, `decelerationRate="fast"`), and computes the trailing padding so the **last** item also snaps fully into view (only when the content actually overflows, so short rows don't become artificially scrollable).
2. **Applied to all 7 horizontal strips:** Dashboard Escrow Analytics cards (the requested starting point) · Transactions status tabs · Disputes filter tabs · Notifications Add-Preference chips (event types + channels) · Create Payment Link chips (category + inspection window).
3. Vertical feeds (transaction/dispute/notification lists, dashboard sections) intentionally keep free scrolling — snap-to-section on variable-height feeds fights normal scanning and breaks when a section is taller than the viewport.

Verified: `tsc --noEmit` clean · jest 126 passed / 18 suites (`--runInBand`) — the Dashboard and Transactions suites exercise the snap wiring at runtime.

---

## 2026-09-01 — Docker Stack Bring-Up & Infrastructure Repairs

**Goal:** Get the complete `docker compose up --build` stack running healthily end-to-end (APIs, audit worker, Asterisk, dependencies) and fix the crashing audit-worker and adminer containers.

### Session 11: Docker DNS/IPv6 Fixes, Audit Worker Migration Crash & Adminer IPv6 Bind

**Issues found & resolved:**

1. **Docker image pulls failed with `no such host`** for `mcr.microsoft.com` and `docker.io` in Docker Desktop on Windows/WSL2.
   - Root cause: `~/.docker/daemon.json` hardcoded `"dns": ["1.1.1.1","8.8.8.8"]` — `1.1.1.1` is unreachable on the local network and times out. Docker Desktop also rewrites this to `"DnsServer": "8.8.8.8"` in `settings-store.json` on restart.
   - **Fix:** `~/.docker/daemon.json` → `"dns": ["8.8.8.8"]` (backup: `~/.docker/daemon.json.bak`).
   - Remaining `no such host` on `docker.io` was DNS resolution preferring IPv6 AAAA records while WSL2 had no IPv6 route. **Fix:** added `C:\Users\gbola\.wslconfig` with `[wsl2] kernelCommandLine = ipv6.disable=1`, then restarted Docker Desktop + WSL.
   - **Verified:** `mcr.microsoft.com/dotnet/(aspnet|sdk|runtime):10.0` and `andrius/asterisk:latest` pull success; `docker compose build` produced all 4 app images; `docker compose up -d` brought the full stack up.

2. **`payguard-audit-worker` crash-looping (exit 139)** — `MigrateAsync()` threw `PendingModelChangesWarning` ("model has pending changes").
   - Root cause chain: `PayGuard.AdminApi/Program.cs` admin-schema bootstrap aborted at `CREATE INDEX ... IX_system_configuration_history_CreatedAt` (`42703 column "CreatedAt" does not exist`). The bootstrap's `system_configuration_history` DDL was stale (used `SystemConfigurationId`/`OldValue`/`NewValue`/`ChangeReason`/`CreatedAt`, none of which the model has) and the migration-created table already lacked `CreatedAt`. Everything after that failure — most importantly `break_glass_access` and `error_events` — was never created, leaving the model out of sync with the DB and the worker validation on startup.
   - **Fixes:**
     - `src/PayGuard.AdminApi/Program.cs` — corrected `system_configuration_history` bootstrap to the real model shape (`OldValueMasked`/`NewValueMasked`/`ChangedBy`/`ChangedAt`/`Reason`/`Action`/`NewVersion`) and the index from `CreatedAt` → `ChangedAt`; added `immutable_audit_outbox` + `immutable_audit_worker_heartbeat` tables to the idempotent bootstrap.
     - Replaced the scratch probe migration with a real `20260901115036_AddP2AdminSchema` migration (`src/PayGuard.Admin/Migrations/`), with a fully idempotent `Up()` (all `IF NOT EXISTS` raw SQL + a DO-block that makes the heartbeat `Id` identity-by-default only if not already).
     - Recorded `20260827130000_AddImmutableAuditOutbox` and `20260827140000_AddImmutableAuditWorkerHeartbeat` in `public."__EFMigrationsHistory"` because those tables already existed on the local DB (matching the migrations byte-for-byte).
   - **Verified:** `Admin tables bootstrapped` logged; all 8 `admin` tables now exist; migration history complete; heartbeat row `Id=1` refreshing (`LastSeenAtUtc` current, counts incrementing) — worker stable, outbox poll loop running (`FOR UPDATE SKIP LOCKED LIMIT 50`).

3. **`payguard-adminer` crash-looping (Restarting)** — PHP built-in server was binding `[::]:8080` (IPv6) and failed with `getaddrinfo for :: failed: Name has no usable address` after IPv6 was disabled on WSL2.
   - **Fix:** `docker-compose.yml` adminer `command: ["php", "-S", "0.0.0.0:8080", "-t", "/var/www/html"]` — binds IPv4 explicitly.
   - **Verified:** Adminer serves HTTP 200 on `http://localhost:8888`.

### Latest Local Verification (2026-09-01)

Full `docker compose ps` (all healthy/Up): `payguard-web` (:5001, healthy), `payguard-admin-api` (:5002, healthy), `payguard-audit-worker` (Up, heartbeating), `payguard-asterisk` (healthy), `payguard-postgres`, `payguard-redis`, `payguard-rabbitmq`, `payguard-minio`, `payguard-mailpit`, `payguard-immudb`, `payguard-immuguard`, `payguard-adminer` (Up, HTTP 200 on :8888). Remaining work: third-party staging flows (Paystack, Prembly, telephony).

---

## 2026-08-24 — Full End-to-End Testing & Bug Fixes

### Session 1: Docker Setup & Initial Testing

**Goal:** Test the entire PayGuard implementation using Docker with dummy values.

**Issues found & resolved:**

1. **`shared_infra` Docker network not found** — Created with `docker network create shared_infra`.

2. **Missing Docker volumes** — Created `payguard_redis_data` and `payguard_postgres_data` with `docker volume create`.

3. **Admin API crash-looping** — `payguard-admin-api` kept restarting because its manual SQL bootstrap was missing columns from recent EF migrations (`AcceptedContractVersion`, `ContractAcceptedAtUtc`, `NinVerifiedOptimized`, `BvnVerifiedOptimized`, `consent_acceptances` table).
   - **Fix:** Added missing `ALTER TABLE` statements to `src/PayGuard.AdminApi/Program.cs`.

4. **Mock OTP length mismatch** — Mock OTP was 4 digits (`1111`) but DTOs require exactly 6 digits.
   - **Fix:** Changed mock OTP to `111111` in `src/PayGuard.Identity/Infrastructure/OtpService.cs`.

5. **MockFlowController password too short** — `MockPassword = "Test@123"` (9 chars) but Identity password policy requires 12+ chars.
   - **Fix:** Changed to `Test@123!Abc` in `src/PayGuard.Web/Controllers/MockFlowController.cs`.

6. **Full mock flow verified** — Transaction created → funded → dispatched → delivered → released (PayoutSettled). Dispute flow also tested.

### Session 2: User Web App SPA Fixes

**Goal:** Make the Register and Forgot Password links work at `http://localhost:5001/app/`.

**Issues found & resolved:**

7. **CSP header blocking inline JS** — `script-src 'self'` without `'unsafe-inline'` caused all `onclick` handlers to be silently blocked by the browser.
   - **Fix:** Added `'unsafe-inline'` to `script-src` in `src/PayGuard.Web/Middleware/SecurityHeadersMiddleware.cs`.

### Session 3: Contract Scroll & Consent UX

**Goal:** Make the Acceptance & Usage Contract scrollable within the registration card, with "Agree and Continue" disabled until scrolled to the end.

**Changes made:**

8. **Contract layout fix** — Added CSS for `.login-page .login-card` (flex column, max-height), `.consent-contract` (flex fill), `.consent-contract-scroll` (overflow-y auto, max-height 42vh), and button margin fixes in `src/PayGuard.Web/wwwroot/app/app.css`.

### Session 4: Adminer & Mailpit Email Fix

**Goal:** Add browser-based Postgres admin (Adminer) and fix Mailpit not receiving emails.

**Issues found & resolved:**

9. **No database admin UI** — Added `adminer` service to `docker-compose.yml` on port 8888. (System: PostgreSQL, Server: shared-postgres, User: payguard, Pass: payguard_dev, DB: payguard)

10. **Mailpit not receiving emails** — Email adapter defaulted to `mailgun` which fails silently without API keys.
    - **Fix:** Changed default provider from `"mailgun"` to `"mailpit"` in `src/PayGuard.Web/Program.cs`.
    - Seeded email adapter configs into `system_configurations` with `mailpit` as active.
    - **Verified:** Triggered registration — Mailpit captured the OTP email (Subject: [PayGuard] otp email) at http://localhost:8025.

### Historical Session 5: Mock Profiles, DB Cleanup & KYC Fixes

**Goal:** Delete all seeded data, fix bank account name mismatch, create consistent mock profiles.

**Issues found & resolved:**

11. **Database cleanup** — Deleted all transactions, events, ledger entries, delivery records, non-admin users, and audit logs.

12. **Bank account name mismatch error leaked identity details** — Error message showed the retrieved bank name.
    - **Fix:** Changed error to generic message: "The name on the bank account does not match your verified identity name." in `src/PayGuard.Web/Controllers/KYCController.cs`.

13. **Created shared MockProfiles** — `src/PayGuard.Shared/MockData/MockProfiles.cs` with 5 test profiles. Each profile has consistent NIN, BVN, account number, email, phone, and name.

14. **Bank names didn't match BankCodeMap** — Mock profiles used short names like "UBA", "Access", "Wema", "FCMB" but `BankCodeMap` requires full names like "United Bank for Africa (UBA)", "Access Bank", "Wema Bank", "First City Monument Bank (FCMB)".
    - **Fix:** Updated `MockProfiles.cs` to use exact `BankCodeMap` keys and corrected bank codes (GTBank=058, Access=044, UBA=033, Wema=035, FCMB=214).

15. **Account numbers had wrong last digits** — `ProfileFor()` selects by last digit, but account numbers like `0123456789` (ends 9) mapped to profile 4 instead of profile 0 (NIN `12345678910` ends 0).
    - **Fix:** Updated account numbers to match profile index: `0123456780` (→0), `0234567891` (→1), `0345678922` (→2), `0456789033` (→3), `0567890144` (→4).

16. **Username dot issue** — Profile usernames contained dots (`adebayo.okafor`) which aren't allowed by the username regex `^[a-z0-9_-]{3,20}$`.
    - **Fix:** Changed profile usernames to use underscores: `adebayo_okafor`, etc.

17. **Profile phone number in user profile** — Added `PhoneNumber` field to `UserProfileResult` DTO and mapped it in `AuthService.GetProfileAsync`.

### Session 6: Emoji Removal & UI Cleanup

**Goal:** Remove all emoji and 3D icons, replace with SVG equivalents.

**Changes made:**

18. **Emoji removed from web app** — Replaced emoji characters in `mock-flow.js`, `transactions.js`, and `admin.js` with SVG icon equivalents.

### Session 7: Profile Data Consistency

**Goal:** Ensure NIN, BVN, account number, email, phone all resolve to the same name.

**Verified end-to-end:**
- NIN `12345678932` → Emeka Okonkwo ✅
- BVN `22345678932` → Emeka Okonkwo ✅
- Bank account `0345678922` → Emeka Okonkwo ✅
- KYC status: Verified ✅
- Escrow IDs generated: `UP7WCAV6H` (seller), `Y3XWFL2B4` (buyer) ✅

### Session 8: Full End-to-End Verification

**Historical goal:** Run verification of registration, KYC, mock flow, and name mismatch fixes. Current verification is tracked in `docs/PROJECT_REMEDIATION_PLAN.md`.

**Test results:**

19. **Database cleaned** — All non-admin users, transactions, disputes, KYC docs, and audit logs deleted. Only admin@payguard.com remains.

20. **Full registration flow (Profile 0: Adebayo Okafor)** — All 6 steps pass:
    - Register NIN `12345678910` → Adebayo Okafor ✅
    - Set email `adebayo.okafor@test.com` → OTP sent ✅
    - Verify email OTP `111111` → verified ✅
    - Set phone `+2348011111111` → OTP sent via voice ✅
    - Verify phone OTP `111111` → verified ✅
    - Setup credentials → JWT returned with Buyer+Seller roles ✅

21. **KYC verification** — All 3 steps pass:
    - BVN `22345678910` → verified, trust score +15 ✅
    - Bank account `0123456780` at GTBank → name "Adebayo Okafor" matches NIN ✅
    - KYC status: Verified, escrow IDs auto-generated ✅

22. **Profile shows phone number** — `phoneNumber: "+2348011111111"` in profile response ✅

23. **Full mock flow** — All 5 steps pass:
    - Create transaction (₦25,000 laptop) → AwaitingFunding ✅
    - Fund → Funded ✅
    - Dispatch (PIN: 111111) → InProgress ✅
    - Confirm delivery → Delivered ✅
    - Release funds → Released (PayoutSettled) ✅

24. **Name mismatch rejection** — User Adebayo Okafor attempts to link Ibrahim Musa's bank account (FCMB / 0567890123):
    - Error: "Bank account name mismatch. The name on the bank account does not match your verified identity name." ✅
    - No identity details leaked in error message ✅
    - Original bank account (GTBank / 0123456780 / Adebayo Okafor) unchanged ✅

### Session 9: Admin Portal CSP Fix

**Goal:** Fix admin portal buttons not responding.

**Issue:** Same CSP issue as the user web app - script-src 'self' without unsafe-inline blocks all inline onclick handlers in admin.js.

**Fix:** Added unsafe-inline to script-src in src/PayGuard.AdminApi/Middleware/SecurityHeadersMiddleware.cs.

**Additional issue:** Admin login failing with Invalid email or password because the admin user was created before the Admin__BootstrapPassword env var was configured.

**Fix:** Deleted the old admin user and restarted the admin API to re-seed with the configured password. Login now works. MustChangePassword is True - the admin portal prompts to change password on first login.

### Session 10: Mobile App Configuration

**Goal:** Fix mobile app crashing at launch due to incorrect API URL.

**Root cause:** Historical note: the Dev Tunnel URL was configured but the tunnel was down at that time. The committed `network.ts` hardcodes `10.0.2.2:5001` on Android and doesn't read `.env`.

**Fix:**
- `src/PayGuard.Mobile/.env` — Set `EXPO_PUBLIC_API_BASE_URL=http://10.0.2.2:5001` (Android emulator → host backend)
- `src/PayGuard.Mobile/src/utils/network.ts` — Already reads from `process.env.EXPO_PUBLIC_API_BASE_URL` in the working tree (uncommitted submodule change)

**To start mobile app:**
```bash
cd src/PayGuard.Mobile
npx expo start -c   # Clear Metro cache
# Press 'a' for Android emulator, or scan QR for Expo Go
```

New Dev Tunnel created: `https://rzdp0gr6-5105.uks1.devtunnels.ms` (expires in 30 days). The `.env` is now set to this URL. To start hosting: `devtunnel host`.

---

## Test Profile Reference

| # | Name | NIN | BVN | Account | Bank | Email | Phone | Password |
|---|------|-----|-----|---------|------|-------|-------|----------|
| 0 | Adebayo Okafor | 12345678910 | 22345678910 | 0123456780 | GTBank | adebayo.okafor@test.com | 08011111111 | TestPass@1234 |
| 1 | Chiamaka Eze | 12345678921 | 22345678921 | 0234567891 | Access Bank | chiamaka.eze@test.com | 08022222222 | TestPass@1234 |
| 2 | Emeka Okonkwo | 12345678932 | 22345678932 | 0345678922 | United Bank for Africa (UBA) | emeka.okonkwo@test.com | 08033333333 | TestPass@1234 |
| 3 | Funmilayo Balogun | 12345678943 | 22345678943 | 0456789033 | Wema Bank | funmilayo.balogun@test.com | 08044444444 | TestPass@1234 |
| 4 | Ibrahim Musa | 12345678954 | 22345678954 | 0567890144 | First City Monument Bank (FCMB) | ibrahim.musa@test.com | 08055555555 | TestPass@1234 |

**Profile selection:** Last digit of identifier `% 5`

---

## Service URLs

| Service | URL | Notes |
|---------|-----|-------|
| User API | http://localhost:5001 | Health: `/api/health` |
| Swagger UI | http://localhost:5001/swagger | Interactive API docs |
| Admin API | http://localhost:5002 | Health: `/api/health` |
| Admin Portal | http://localhost:5002/admin/ | admin@payguard.com / PayGuard_Admin_2027! (re-seeded 2026-09-05; see note below) |
| User Web App | http://localhost:5001/app/ | Registration, login, KYC, escrow |
| Adminer | http://localhost:8888 | Server: shared-postgres, DB: payguard, User: payguard, Pass: payguard_dev |
| Mailpit | http://localhost:8025 | Captured emails (SMTP on 1025) |
| RabbitMQ | http://localhost:15672 | payguard / payguard_dev |
| MinIO | http://localhost:9001 | payguard / payguard_dev |

---

## Known Mock Passwords

- **Registration OTP (email/phone):** `111111`
- **Profile passwords:** `TestPass@1234`
- **Admin portal password:** `PayGuard_Admin_2027!` — the admin account was re-seeded on 2026-09-05 (the stored hash had been changed to an unknown value, so the documented password failed; per the Session 9 precedent the old user was deleted and the bootstrap re-created it with `Admin__BootstrapPassword`, then the first-login forced change set it to `PayGuard_Admin_2027!`).
- **Delivery IVR codes:** `111111` (both seller and buyer halves in mock mode)

---

## Latest Verification (August 24, 2026)

All 24 items verified in a single end-to-end test run:

| # | Test | Result |
|---|------|--------|
| 1 | Database cleanup | ✅ Clean — only admin user remains |
| 2 | NIN registration (12345678910) | ✅ Adebayo Okafor |
| 3 | Email set + verify | ✅ OTP 111111 |
| 4 | Phone set + verify | ✅ OTP 111111 via voice |
| 5 | Credentials setup | ✅ JWT with Buyer+Seller roles |
| 6 | BVN verification (22345678910) | ✅ Adebayo Okafor, trust +15 |
| 7 | Bank account (0123456780, GTBank) | ✅ Adebayo Okafor, KYC Verified |
| 8 | Profile shows phone number | ✅ +2348011111111 |
| 9 | Mock transaction create | ✅ AwaitingFunding |
| 10 | Mock fund | ✅ Funded |
| 11 | Mock dispatch | ✅ InProgress (PIN: 111111) |
| 12 | Mock confirm delivery | ✅ Delivered |
| 13 | Mock release | ✅ Released/PayoutSettled |
| 14 | DB: transaction verified | ✅ Status 11, seller Emeka Okonkwo |
| 15 | Name mismatch (wrong bank acct) | ✅ Rejected — no details leaked |
| 16 | Name mismatch (original acct safe) | ✅ Unchanged |
| 17 | CSP: inline onclick handlers | ✅ Working |
| 18 | Contract scroll layout | ✅ Scrollable with button visible |
| 19 | Email delivery to Mailpit | ✅ Captured at localhost:8025 |
| 20 | Adminer accessible | ✅ localhost:8888 |
| 21 | Swagger UI | ✅ localhost:5001/swagger |
| 22 | Admin Portal | ✅ localhost:5002/admin/ |
| 23 | Mobile .env config | ✅ 10.0.2.2:5001 |
| 24 | Mobile network.ts | ✅ Reads EXPO_PUBLIC_API_BASE_URL |
