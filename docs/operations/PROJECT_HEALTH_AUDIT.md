# PayGuard — Project Health Audit

> **Status:** Historical snapshot. The findings below are superseded where they overlap by the re-audit addenda at the end of this document (latest: **September 21, 2026**) — notably the mobile Jest and lint results, which are now green.
>
> **Audit date:** August 7, 2026  
> **Scope:** Current checkout of the .NET backend, F# projects, React Native mobile app, web/admin assets, Docker Compose files, tests, and operational documentation.  
> **Method:** Repository inspection plus local build, test, lint, syntax, Compose-parse, and external HTTP probes. No production deployment or source-code changes were made as part of this audit.

## Executive summary

The backend is in a strong, locally verifiable state: the complete .NET solution builds in Release with warnings treated as errors, and the complete .NET test matrix passes with one intentionally skipped repository test. The mobile app type-checks, but its quality gate is not clean: five Jest tests fail in `ToastContext.test.tsx`, and ESLint reports 23 errors and 132 warnings. Web JavaScript syntax checks pass.

The local base and staging Compose definitions parse. The mobile Compose definition requires a developer-created `src/PayGuard.Mobile/.env`; the production Compose definition currently references an undefined `postgres` service when parsed by itself. The configured Microsoft Dev Tunnel timed out during this audit, so live readiness, Swagger availability, SignalR negotiation, and end-to-end payment/identity provider connectivity are **not currently verified**.

**Overall classification: locally buildable backend; backend tests passing; mobile partially passing; web syntax passing; infrastructure configuration requires fixes/overlays; production and external integrations not proven by this audit.**

## Verification results

| Area | Result | Evidence from this audit |
|---|---|---|
| Full .NET Release build | **PASS** | `dotnet build PayGuard.slnx --configuration Release -p:TreatWarningsAsErrors=true --no-restore`; 0 warnings, 0 errors |
| User solution tests | **PASS** | 874 passed, 1 skipped, 0 failed; the skipped test is `EscrowRepositoryTests.Update_SavesChanges` |
| Admin solution tests | **PASS** | 717 passed, 0 skipped, 0 failed |
| Full .NET test matrix | **PASS with 11 skips** | 1,663 passed, 11 skipped, 0 failed across 9 backend test projects |
| Web static JavaScript | **PASS** | `node --check` passed for the web application JavaScript files checked |
| Mobile TypeScript | **PASS** | `npm run typecheck` completed successfully |
| Mobile Jest | **PASS** | 209 passed, 2 skipped, 33 suites |
| Mobile ESLint | **PASS** | 0 errors, 16 warnings (was 122; see addendum pass 8) |
| Base Docker Compose | **PASS parse** | `docker compose -f docker-compose.yml config --quiet` |
| ~~Staging Docker Compose~~ | **REMOVED** | `docker-compose.staging.yml` was merged into `docker-compose.yml` (single "payguard" project; roadmap item 29) |
| Mobile Docker Compose | **BLOCKED** | Missing required `src/PayGuard.Mobile/.env` |
| Production Docker Compose by itself | **FAIL parse** | `payguard-admin-api` depends on undefined service `postgres`; use the intended deployment overlay or correct the dependency definition before treating this file as standalone-valid |
| Root Asterisk smoke Compose path | **UNVERIFIED/FAIL** | `asterisk-smoke.compose.yml` is absent at the repository root; the CI workflow references `.github/asterisk-smoke.compose.yml` instead |
| Configured Dev Tunnel | **UNREACHABLE during audit** | Health, Swagger, and SignalR negotiate probes all returned HTTP 000 after a 15-second timeout |

### Backend test breakdown

> The counts in this section are the **original** audit snapshot and have been superseded. The
> authoritative current figures, re-run on each pass, are in the addenda at the end of this document.

The full solution run covered these projects:

| Test project | Passed | Skipped | Failed |
|---|---:|---:|---:|
| `PayGuard.EscrowEngine.Tests` | 27 | 0 | 0 |
| `PayGuard.Shared.Tests` | 51 | 0 | 0 |
| `PayGuard.Dispute.Tests` | 55 | 0 | 0 |
| `PayGuard.Payments.Tests` | 132 | 0 | 0 |
| `PayGuard.Escrow.Tests` | 132 | 0 | 0 |
| `PayGuard.Identity.Tests` | 179 | 0 | 0 |
| `PayGuard.AdminApi.Tests` | 130 | 0 | 0 |
| `PayGuard.SignalR.Tests` | 11 | 0 | 0 |
| `PayGuard.Web.Tests` | 287 | 1 | 0 |
| **Total** | **1,004** | **1** | **0** |

The isolated checks for the previously suspected Web test failures were also repeated: the KYC submission test and KYC expiry test passed; `EscrowRepositoryTests.Update_SavesChanges` remains skipped.

## Known mobile failure — RESOLVED

`src/PayGuard.Mobile/src/context/ToastContext.tsx` used to define empty toast icons (`icon: ''`) while the tests expected `✅`, `❌`, `⚠️`, and `ℹ️`. The icons are now defined (lines 81-84) and the suite passes.

ESLint has **0 errors** and 16 warnings. The 122 `react-native/no-inline-styles` warnings were hoisted into StyleSheet factories or split into static entries + dynamic array members — history below — and that rule now reports once, on `App.tsx:30`. The other 15 are in test files, not app code: 8 `no-shadow` (`React`/`Text` re-declared inside `mockScreenStub` helpers), 4 `unused-disable` (an `eslint-disable` for a rule that never fires on that line), 3 `dot-notation` in `SignalRService.test.ts`. **Correction, 2026-09-27:** this line previously claimed 0 warnings. Re-measured with `npm run lint` at commit time it is 16, and the discrepancy is recorded here rather than left in the table.

## What is implemented but not live-verified

The repository contains implementations and automated coverage for the following, but this audit did not have successful live dependency access or production credentials to prove them operational:

- Paystack payment initialization, verification, transfers, and webhooks.
- Prembly NIN/BVN/face verification.
- Africa's Talking and Twilio telephony adapters.
- Asterisk lab IVR, ARI monitoring, and WebRTC signaling.
- Mailpit/local SMTP capture, production email providers, SMS, and Firebase push.
- PostgreSQL, Redis, RabbitMQ, MinIO, and their health checks running as a complete stack.
- Live User API/Admin API readiness and SignalR connectivity through the Dev Tunnel.
- k6 smoke/load tests and the live payment-link E2E script.

These are **implemented, mocked, optional, or environment-dependent** capabilities—not proof of a successful live deployment.

## Documentation corrections made with this audit

The following documentation was corrected to distinguish implementation from verification:

- `PAYGUARD_MASTER_REFERENCE.md` — current test totals, status wording, mobile limitations, and live verification caveat.
- `PAYGARD_COMPLETE_REFERENCE.md` — current status and test metrics.
- `PAYGARD_SETUP_AND_OPS.md` — actual expected validation results, mobile transport note, and Compose caveats.
- `SYSTEM_AS_BUILT.md` — current testing results, session UI wording, and verification limitations.
- `missing.md` — current delivery-code format and audit evidence reference.
- `audit-outstanding-items.md` — corrected heading/count language so the file no longer says that 19 findings remain while its own summary says zero core items remain.

## Recommended next actions

1. Fix the ToastContext icon/test mismatch and rerun the complete mobile Jest suite.
2. Reduce the 23 mobile lint errors, then address warnings according to the team’s lint policy.
3. Decide whether `docker-compose.prod.yml` is standalone or intentionally an overlay; make its service dependencies valid for the documented invocation.
4. Add or document the correct Asterisk Compose overlay path consistently (`.github/asterisk-smoke.compose.yml` versus the absent root path).
5. Restore the Dev Tunnel/API and rerun readiness, Swagger, SignalR negotiate, and live E2E probes.
6. Update the audit date and rerun this report after any of the above changes; do not reuse these results as a production readiness sign-off.

---

## Re-audit addendum — September 18, 2026

> This addendum supersedes the August 7 findings below where they overlap. It records the state after the September hardening program (error-triage closure, audit-chain fixes, unified Docker stack, docs reorganization). Method: full-solution builds, targeted test-suite runs, live container/health probes, and live API verification on the unified `payguard` stack.

### Current state (verified 2026-09-18)

| Area | August 7 finding | September 18 state |
|---|---|---|
| Mobile Jest suite | 5 failures in `ToastContext.test.tsx` | ✅ Green — 18/18 suites (127 passed, 2 skipped live-network); `maxWorkers=2` pinned to stop Windows worker-contention flakes (submodule commit `3de5a75`) |
| Mobile lint errors | 23 errors, 132 warnings | Not fully re-baselined this cycle — still tracked in the remediation plan |
| .NET build/tests | Green (Release, warnings-as-errors) | ✅ Still green and grown: 10 test projects, ~1,500 .NET tests (Web.Tests 425, Identity 254, AdminApi 205, Shared 58, …) |
| Compose definitions | staging file referenced undefined service; prod file standalone-parse issues | ✅ Simplified — `docker-compose.staging.yml` deleted; single unified `payguard` stack (compose merge `652af6b`) parses and runs healthy (13 containers) |
| Live readiness probes | Dev Tunnel timed out — not verified | ✅ Verified on the unified local stack: both health endpoints 200 (web :5001, admin-api :5002), immudb health fail-fast verified 200-in-93ms, admin smoke 14/14, mobile-contract delegation E2E green incl. audit deep-link |
| Error-event backlog | (feature did not exist) | ✅ `admin.error_events` triaged 1,377 → **0 unresolved** across 11 groups; time-to-fix dashboard widget live; per-group history in `ERROR_EVENTS_TRIAGE.md` |
| Audit hash chain | (pre-hardening) | ✅ 0 forks under 30-way concurrent append bursts; worker verifies 4,254/4,254 records; `FixedAt` trackability shipped |

### Carried-forward actions

1. Mobile lint errors/warnings reduction (item 2 above) — still open.
2. Production cutover still requires running `scripts/validate-production-readiness.sh` against the real production environment; the unified-stack probes above do not constitute a production sign-off.
3. Telephony credentials (`AfricaTalking__ApiKey` / `Twilio__AuthToken`) still required in prod `.env` (gap flags in SYSTEM_AS_BUILT §13).

---

## Re-audit addendum — September 21, 2026

> Supersedes the September 18 addendum where the two overlap. Method: full-solution build with warnings-as-errors, the complete .NET matrix, mobile typecheck/ESLint/Jest, AdminWeb typecheck plus production build, the opt-in real-stack governance suite against real Postgres and Redis, and live API probes on the unified local stack.

| Area | Prior finding | September 21 state |
|---|---|---|
| Backend test matrix | ~1,500 tests, green | ✅ **1,593 passed, 11 skipped, 0 failed** across 9 projects |
| Mobile Jest | 127 passed, 18 suites | ✅ **205 passed, 2 skipped, 0 failed** across 33 suites (32 passed, 1 skipped) |
| Mobile lint | 23 errors, 132 warnings — carried forward as open | ✅ **0 errors**, 121 warnings (style-only, mostly inline-style hints) |
| Real-stack coverage | None — every test ran on the in-memory EF provider with Redis mocked | ✅ `RealStackGovernanceTests` (10 tests) run against real Postgres/Redis in the `admin-build-test` CI job; verified 10/10 locally against a freshly created database. |
| Migration drift | Reported as open drift: "`dispute.dispute_messages` exists only via the raw bootstrap in `Program.cs`" | ✅ **Withdrawn — the finding was wrong.** The harness applied only the Admin migrations, so an absent dispute table was read as drift. With the Dispute migrations applied, the schema the host assumes is fully present; `MigrationsAloneCreateTheDisputeMessageTable` asserts it. |
| Admin controller authorization | Policies audited against mutations | ✅ Re-audited every `[Authorize]` in AdminApi. Fixed an **anonymous `PaymentOpsController`** (read + retry mutation), mutations gated by read-only permissions, and unbounded role creation in team management. |
| Least-privilege approvals | Both approve permissions SuperAdmin-only, so the tier gate was never exercised | ✅ `ConfigApprover` role added (4 permissions, no config edit); the gate now covers **rejection** as well as approval and resolves a non-null required permission per request type. |
| Web provider endpoints | Not previously covered | ✅ `POST /api/v1/reconciliation/provider-confirmation` was anonymous with **no signature check**; it now verifies `x-paystack-signature` over the raw body in constant time and fails closed (503) when the secret is unset. |
| Auth request validation | `RegisterRequest`/`SetupCredentialsRequest` carried a `MinimumLength = 8` password rule against Identity's `RequiredLength = 12`, so a client could accept a password the server then rejected; `deviceId` was unbounded free text persisted verbatim | ✅ Both rules raised to 12 to match Identity, and `deviceId` bounded to 1–128 characters from `[A-Za-z0-9_.:-]`. A `<script>` deviceId that previously returned 200 is now refused with a named field error, verified against the rebuilt stack. Pinned by `AuthRequestValidationTests` and `PasswordPolicyAlignmentTests` so the two policies cannot drift apart again. |
| E2E harnesses | Four suites logged in as `alice@test.com`-style demo accounts that **no seeding step creates**, and the payment-link CI job could not pass; the smoke runner aborted silently on a missing JSON field (`set -e` + `pipefail` on an empty `extract_json`) so a drifted response produced no tally at all | ✅ Every harness now provisions its own accounts through the live registration contract and deletes them via the audited admin endpoint. The smoke runner no longer aborts on an empty field and prints its tally from an EXIT trap, so a run cannot end without reporting. Verified against the rebuilt stack: smoke 32/32, payment-link 23/23, sessions 11/11, role-switch 14/14, registration→KYC→delegation all pass. |

Carried forward unchanged: production cutover still requires `scripts/validate-production-readiness.sh` against the real environment, and telephony credentials are still required in the prod `.env`. This addendum is a verification record, not a production readiness sign-off.

---

## Re-audit addendum — September 22, 2026

> Scope: the QA harness, CI coverage of the live route contract, the BVN failure notice, and a
> documentation reconciliation. Method: the same matrix as September 21 plus the QA harness run
> end to end on the local stack.

| Area | Prior finding | September 22 state |
|---|---|---|
| QA harness fixture | `qa-mobile-e2e.cjs` required a pre-existing live dispute (fixture accounts only), so it could not run unattended — it failed with "no dispute found" on any database without one | ✅ It now builds its **own** fixture through the mobile endpoints: seller role switch → directed payment link → redeem → initialize → verify → Funded → dispute opened with step-up. It provisions both parties, seeds the fixture, and deletes the accounts on the way out. Verified **ALL CHECKS PASSED** (28 checks) with no manual setup. |
| Role switch and the hub | The harness appeared to connect the seller to the SignalR hub but the join was rejected with `Not authenticated.` | ✅ **Root cause found and fixed in the harness.** `POST /api/v1/auth/switch-role` mints a new access token **and retires the previous one** — the old token 401s on its very next request. The harness was connecting the hub with the pre-switch token. It now carries the rotated token forward. The rotation itself is correct, deliberate behaviour (proved directly: `me(original)` 401 after switch, `me(switched)` 200); the harness was holding a dead credential. |
| Live route contract in CI | The smoke runner existed but nothing ran it, so contract drift could only be found by hand | ✅ New `endpoint-smoke-e2e` CI job boots `PayGuard.Web` and runs `scripts/e2e-smoke-test.sh` on every push and PR; `deploy-production` now depends on it. |
| BVN failure notice | Could not be reached on the emulator because the mock identity adapter always succeeds, and the notice test raised the notice itself — so it would still pass if the screen stopped reporting failures | ✅ `KycBvnFailureNotice.test.tsx` drives the real path (open modal → BVN → consent → Verify with the vendor call rejecting) against the **real** `NoticeProvider` and asserts the octagon notice, its 96px danger-coloured rendering and the friendly copy are on screen. Screen-to-notice wiring is now pinned, not assumed. |
| Documentation routes | 27 auth paths had been corrected on September 21, but the same class of error remained elsewhere | ✅ Reconciled against the controllers. `/api/transactions/*` → `/api/v1/escrow/*` (and `/deliver`,`/confirm` → `/start-delivery`,`/confirm-delivery`); `/api/kyc/*`, `/api/disputes/*` (resource is singular `dispute`), `/api/notifications/*`, `/api/payments/*`, `/api/admin/*` → `/api/v1/...`. Removed endpoints that do not exist: `users/{id}/kyb/verify`, `users/{id}/reset-kyc`, `users/{id}/rotate-buyer-escrow`, `config/{key}`, `kill-switch/{action}` (it is `lockdown/{status,toggle,global}`), `config/reload`, `notifications/read-all`, `notifications/devices`. |
| **Documented wallet** | The support playbook documented a wallet with balance, transfers, withdrawals and `/api/wallet/*` endpoints | ✅ **Removed — the feature does not exist.** No wallet controller, no wallet table, no `/api/wallet/*` route on either host. The section now states this explicitly so support does not chase 404s. |
| Documented admin credentials | The playbook printed `admin@payguard.com` / `Admin@123` as the auto-seeded default | ✅ Corrected. The seed reads `Admin__BootstrapPassword` (no hardcoded fallback; Production refuses to start without it), otherwise generates and logs a random password once, and sets `MustChangePassword`. The doc no longer carries a working default credential. |
| Scratch databases | Not previously checked | ⚠️ **Found and cleaned: 17 orphaned `payguard_race_*` databases plus `payguard_migcheck`.** The payment race fixture drops its database on dispose, so a *normal* run is clean (re-verified: count unchanged after a green run) — the orphans accumulated from test hosts killed mid-run, including by command timeouts. Cleaned all 18; the migration-clone test again left nothing behind. Left open: an aborted test host can still leak one, since `DROP` cannot run after `SIGKILL`. **Update (Sept 22):** one leaked from a *fully green* full-solution run, which the earlier claim did not cover. It is not reproducible on demand — running `PayGuard.Payments.Tests` alone went 0 → 0 (`before: 0 … after: 0`) — and the startup sweep reclaims it on the next run, so the leak is bounded, not cumulative. I did not reproduce it under the full solution and am recording it as unexplained rather than guessing at a cause. **Update 2 (Sept 22, later):** found — see "Sixth pass" below. It was reproducing on every single green run; the earlier 0 → 0 had been read off a run whose leftovers the same run's sweep had already reclaimed. |

### Second pass — the CI jobs, run on a database built from nothing

The smoke job was validated by booting `PayGuard.Web` against a **virgin database** created with
`CREATE DATABASE ... TEMPLATE template0`, seeding, and running the smoke runner — which is what
the job does. It failed four times before it passed:

| # | Defect | Evidence | Fixed |
|---|--------|----------|-------|
| 1 | The job never set `Database__ApplyMigrationsOnStartup`, and migrations are opt-in | The host threw at startup: `relation "identity.AspNetRoles" does not exist` from `SeedRolesAsync`; the job's own gate would have reported "PayGuard.Web failed to start" | Set to `true` in both jobs |
| 2 | The health gate was `/api/health/ready`, which aggregates MinIO and immudb — services neither job runs | `ready` returned 503 on the fresh database while the app was fully serving; no flow in either runner touches MinIO or immudb | Gate moved to `/api/health` (liveness) |
| 3 | `seed-data-mock-comprehensive.sql` failed under `ON_ERROR_STOP=1` | `column "id" of relation "system_configurations" does not exist` — the columns are PascalCase, and unquoted identifiers fold to lowercase; `Category`/`Tier`/`IsSecret`/`ValueType` are NOT NULL with defaults and were never supplied | Identifiers quoted and `ON CONFLICT ("Key")` corrected; the file now exits 0 |
| 4 | The job never set `Otp__AllowMockValidation`, so no registration could pass | `verify-email` → `400 Invalid or expired OTP`. `appsettings.json` ships `false`; compose only has `true` because docker-compose loads `.env`, which `dotnet run` does not | Set to `true` in both jobs |

After those fixes the smoke job passes on a virgin database — **ALL 31 TESTS PASSED** with no
`ADMIN_PASSWORD` (cleanup is skipped by design and the database is discarded) — and the account it
creates appears in that database, proving the run really targeted the job's host rather than some
other server. Both jobs now also pass `--no-launch-profile`, so `ASPNETCORE_URLS` is authoritative
instead of coincidentally matching `launchSettings.json`, which binds 5105 as well.

**CLOSED — the `payment-link-e2e` 409 was a config-cache bug, and it was misattributed.** The note
here said `initialize` returned 409; reproducing it on a from-scratch CI-shaped database showed the
409 comes from **`/payments/verify`**, and logs alone could not identify it because
`ExceptionHandlingMiddleware` logs 4xx exceptions at Warning *without the message*. The message was
recovered from the error-events sink via the response `correlationId`:
`Provider '' is not registered for prefix 'payment'`.

Mechanism: `AdapterConfigurationProvider.GetConfigAsync` caches an absent key as `string.Empty`, and
`GetStringAsync` returned that cached value instead of the caller's default — so
`payment.active_provider` resolved to the registered default on the first read of each 30-second
window and to `""` on every read inside it, at which point
`ConfigDrivenAdapterSelector.GetAdapterByName("")` threw and the middleware turned
`InvalidOperationException` into a `409 CONFLICT`. The compose stack hid it because its seed writes a
real `payment.active_provider` row; the CI job seeds only mock configuration, and `verify` was
the first payment call to fall inside that window.

Fixed at the source (blank/absent → the supplied default, for all four selector prefixes) plus a
blank-name guard in the selector; an explicit *unknown* provider still throws. 7 regression tests in
`PayGuard.Shared.Tests`. Verified **23/23** on a virgin database with the job's own env and no `.env`.

Open item that replaces it: none for this job — `payment-link-e2e` now passes on a from-scratch
database. (Still unverified: the job's behaviour on GitHub's runners, which is what the next push
will show.)

Carried forward unchanged: production cutover still requires `scripts/validate-production-readiness.sh` against the real environment, and telephony credentials are still required in the prod `.env`.

### Third pass — the mobile client's paths, checked against the live route table

Every API path referenced by the mobile app and admin web was diffed against the authoritative route
templates derived from controller source, then probed against a running host. Fourteen calls were
hitting routes that do not exist — each a production 404 that axios turns into a generic screen
failure, with no compiler or test error anywhere:

| Client call | Live route | Impact |
|---|---|---|
| `POST /api/v1/auth/revoke` (`auth.ts`) | *none — the route was never written* | Mobile Sign Out destroyed the device's tokens but left the server session **live for the full 7-day refresh TTL**. A sign-out that does not sign out. |
| 5 calls under `/api/payments/*` (`payments.ts`, `escrow.ts`) | `/api/v1/payments/*` | Escrow funding via card, payment verification, receipts, and virtual-account assign/get all 404'd. `POST /api/v1/payments/initialize` returns 401 unauthenticated — proof the versioned path is the real one. |
| 8 calls under `/api/mock/{id}/*` (`escrow.ts`) | `/api/v1/mock/{id}/*` | The mock-flow escrow helpers 404'd while `mockCreate` two lines above used the versioned path correctly — invisible to inspection. |
| `POST /api/v1/score-appeal` (`trustScore.ts`) | `POST /api/v1/trust-score/appeals` | Wrong path **and** wrong body key (`reason`; the record is `Statement`), so it failed even with the right URL. |

The controller route prefix is versioned for everything except the Paystack webhook and the health
endpoints, so `/api/x` is always wrong unless the server declares it with an absolute `~/api/...`
template. `/api/trust-score/me` and `/api/users/{id}/trust-badge` are the only two paths in the mobile
API layer that are correctly unversioned, and they are now allow-listed by name in a test.

Fixes: the missing endpoint was implemented (see below); the other thirteen paths were corrected.
`__tests__/ApiPathContract.test.ts` pins the exact URL and body of every affected call **and** scans
the whole API layer for any unversioned `/api/` literal, with an assertion that the scan found more
than 20 literals so it cannot pass vacuously.

### Fourth pass — the API documentation did not describe the API

`docs/api/PayGuard.postman_collection.json` was reconciled request-by-request against the live route
table (Web + AdminApi swagger, which is served in Development): **13 of 37** requests pointed at
routes that do not exist.

| Stale entry | Reality |
|---|---|
| 9 requests under `/api/v1/transactions/*` | The controller's route is `api/escrow` — corrected to `/api/v1/escrow/*` |
| The whole **Wallet** folder (balance, transfers, transactions) | No such controller, route, or table exists. Removed from the collection, matching the support playbook fix from the previous pass. |
| `POST /api/v1/notifications/notification-id-here/read` | A literal placeholder where a `{{notificationId}}` variable belongs |
| Description: "all 107 endpoints", spec "generated in project root" | Count removed (it rots); location corrected to `docs/api/swagger-spec.json`; the Development-only gating of `/swagger` noted |

The collection also had no way to obtain a refresh token, so its Refresh Token request could never
be run twice — `Login` and `Refresh Token` now both capture the rotated token into a `refreshToken`
variable, and a `Revoke Refresh Token (Sign Out)` request was added. After the fixes: **35 requests,
0 mismatches**, with the check re-run against the live spec.

`docs/api/swagger-spec.json` is a stale **generated** artifact (107 paths against 125 served by
`PayGuard.Web` alone, because 73 endpoints — chat, sessions, switch-role, delivery, the whole Dispute
surface — were added without regeneration, and it is meant to cover AdminApi's 133 as well). It was
not regenerated: a UI-only dump would silently drop the 55 admin paths and re-case every key. The
`/auth/revoke` path was added surgically instead, and the broader regeneration is recorded here as
open. **Treat the live `/swagger/v1/swagger.json` as the reference, not this file.**

### The Sign Out endpoint

`POST /api/v1/auth/revoke` was implemented rather than worked around on the client, because the
alternative the client had was to call `logout-all`, which is wrong for "Sign Out" on one device. It
is anonymous and idempotent on purpose: the client also calls it from the auth-expired force-logout,
when the access token is already dead, and possession of the refresh token is itself the credential
(there is no session id to present). Unknown and already-rotated handles return `200` so the endpoint
cannot be used to test whether a stolen token is still live.

The DB revoke, REVOKED audit event, Redis cache/jti cleanup, and jti blacklisting are now shared with
`RevokeSessionAsync` through one helper, so the two revocation paths cannot drift — an asymmetry
there would be a security bug, not a tidiness one. Verified against a running host: **10/10** — the
route responds (was 404), the presented token is rejected afterwards (401), the access token minted
from that session dies with it (401), repeated calls are idempotent, and an unknown token does not
produce a distinguishable response.

One boundary is documented rather than "fixed": revoking a handle that has already been rotated away
is a no-op, because rotation is precisely what makes a token untraceable to its session. The mobile
client persists the rotated token to SecureStorage on every refresh (single-flight), so Sign Out
always presents the live handle. The residual race — Sign Out landing between a refresh's rotate and
its persist — leaves an orphan token that is erased from the device and therefore held by nobody; it
is recorded, not papered over.

### Fifth pass — making the first four passes repeatable, and a lockdown control that gated nothing

The four passes above each found drift by hand. This pass turned the two useful techniques into
guards that run without a human, and the process of doing so surfaced a security defect.

**A lockdown aspect that enforced nothing.** `LockdownMiddleware` maps lockdown aspects to route
patterns, and `EnforcedAspects` reports those aspects to the admin UI — so an operator setting
`lockdown.releases` during a funds-release incident is told the aspect is active. Two entries named
routes the app does not serve:

| Aspect | Pattern in the table | Reality |
|---|---|---|
| `releases` | `escrow/{id}/(confirm-delivery\|release-funds)` | The route is `/release`, not `/release-funds`. **Only `confirm-delivery` matched.** |
| `releases` | `/api/(v1/)?transactions/{id}/release` | `/api/transactions/*` does not exist — the controller's route is `api/escrow`. Dead. |
| `disputes` | `/api/(v1/)?disputes$` | Dispute creation is `POST /api/v1/dispute/{transactionId}` (singular). **Matched nothing.** |
| `disputes` | `/api/(v1/)?delivery/{id}/open-dispute` | The route is `/dispute-return`. Dead. |

So `lockdown.releases` left `POST /api/v1/escrow/{id}/release` open, and `lockdown.disputes` gated
nothing at all while still being advertised as enforced. Both middleware copies (Web and AdminApi)
carried the same stale table. Corrected to the real routes, create-only for disputes so a disputes
lockdown does not also block messaging or admin resolution.

A pattern that stops matching is silent — no exception, no log — so the fix is guarded by
`LockdownRouteTableTests` (21 cases), which asserts each aspect against a **real** route taken from
the served OpenAPI document, asserts the four dead paths are no longer claimed by any aspect, and
pins the create-only dispute boundary. Reverting the `releases` pattern to its buggy form was
verified to fail 3 of those cases, so the test detects the defect rather than merely accompanying
the fix.

**Client-facing text that named dead paths.** 56 `/api/...` mentions in C# source (response strings,
log messages, and XML doc comments that Swagger renders as endpoint descriptions) were checked
against the live route table. The ones a client would actually follow were wrong, which is worse
than a stale markdown file because the API itself hands them out:

| Where | Said | Real |
|---|---|---|
| `PaymentService` (observed in a live 404 response) | `POST /api/payments/virtual-account/assign` | `/api/v1/...` |
| `RequireStepUpAttribute`, `DelegationsController` (7 strings) | `POST /api/auth/step-up/initiate` | `/api/v1/...` |
| `MockController` mock-flow guide (7 steps) | `/api/auth/register`, `/api/payment-links/create`, `/api/delivery/{id}/dispatch`, `/api/transactions/{id}/confirm-delivery` | All versioned, and `payment-links/create` was never a route (create is `POST` on the collection) |
| Swagger-visible doc comments | `/api/score-appeal-admin/*`, `/api/scoring-config-admin/*` | The real paths are PascalCase (`/api/v1/ScoreAppealAdmin/*`) — `[Route("api/[controller]")]` keeps the controller name |

All corrected. The remaining mentions are deliberate: the two absolute `~/api/...` routes, the
unversioned health and Paystack-webhook paths, an external Termii URL, and the versioning
convention's own documentation of the `api/x → api/v1/x` transformation.

**The spec is now generated, and cannot silently rot.** `docs/api/swagger-spec.json` is built by
`scripts/generate-api-spec.mjs` from both apps (neither documents the other's routes, so a
Web-only dump would drop all 133 AdminApi paths). It went from 107 paths to **258**, and the
`endpoint-smoke-e2e` job now runs `--check-coverage` against the host it already boots.

**Client paths are checked without a host.** `scripts/check-api-path-contract.mjs` compares client
source against controller source; the new `api-path-contract` CI job runs it in seconds with no
services and no `npm install`. It covers 108 client references against 259 routes.

**Verification, this pass**

| Run | Result |
|---|---|
| Backend matrix | **1,617 passed, 11 skipped, 0 failed** (9 projects; +21 from the lockdown table tests) |
| Client-path contract check | **OK** — 108 client paths, 259 routes, 0 mismatches |
| C# API-string drift | **56 → 0** actionable (the remainder are deliberate) |
| Postman collection vs live routes | **0 mismatches** of 35 requests |
| Lockdown route table | **21/21**, and reverting the pattern fails 3 |

**CLOSED — the IVR webhook that was never implemented is now served.**
`DeliveryService` handed the telephony provider `callbackUrl = "/api/delivery/ivr-webhook"` in three
places (dispatch call, delivery call, re-announce) and nothing served that path: the Asterisk lab
worked around it by replaying hangups in-process from the ARI monitor, the mock path went through
`/api/v1/delivery/mock-enter-dtmf`, and on a real Twilio / Africa's Talking deployment the provider
had nowhere to deliver the Gather result — so call logs never received a real duration, recording or
outcome.

`IvrWebhookController` now serves it. Design decisions worth recording:

- **The path stays unversioned** (added to `VersionPrefixConvention.ExcludedControllers` alongside
  the Paystack webhook) because it is configured in an external system; the route is asserted against
  `DeliveryService.IvrWebhookPath` by a test, so the two cannot drift apart into dead code again.
- **Anonymous, authenticated by signature, and fail-closed.** Twilio's native
  `X-Twilio-Signature` (HMAC-SHA1 over URL + sorted params) is verified against `Twilio:AuthToken`;
  providers that cannot sign use `X-Payguard-Signature` (HMAC-SHA256 over the raw body) keyed by
  `Ivr:WebhookSecret`. With neither configured the endpoint answers **503** rather than accepting an
  unsigned callback that could confirm a delivery.
- **DTMF is routed through `VerifyDtmfAsync`,** the same verifier the in-app flow uses, and the leg
  is derived from the delivery record's status — a caller-supplied leg would let a dispatch-code
  callback claim the delivery leg. `IsDispatchLeg` on the command is unused by design.
- **Unknown call SIDs are acknowledged with 200** (providers retry non-2xx; an unknown SID would be
  retried until it aged out). Other failures return 500 so the provider does retry.
- **`Ivr:PublicBaseUrl` makes the callback absolute.** Both providers require an absolute
  `callBackUrl`, and Twilio signs that exact URL — a relative path was rejected/unusable. Unset, it
  stays relative, which is what the mock/Asterisk lab gateways need.

Covered by 39 new tests: parser/signature units, controller behaviour (400/503/500 semantics, DTMF
routing, unknown-SID acknowledgement), and end-to-end calls through the real pipeline that assert a
signed callback updates the append-only call log with the reported duration and outcome. Verified
live as well: unversioned path reachable (400/503, never 404), `/api/v1/delivery/ivr-webhook` **404**
(so the exemption is what serves it), signed unknown SID → `200 ignored`.

**Verification, this pass**

| Run | Result |
|---|---|
| Backend matrix | **1,663 passed, 11 skipped, 0 failed** (9 projects; +46 from these changes) |
| Client-path contract check | **OK** — 108 client paths, 260 routes, 0 mismatches |
| API spec vs live host | **0 missing** of 125 served paths |
| `payment-link-e2e` on a from-scratch CI-shaped database | **23/23** (was failing at `/payments/verify`) |
| New webhook route, against a live host | 400 / 500 / 503 / 200-ignored as designed; versioned path 404 |
| Mobile | typecheck clean · lint 0 errors / 16 warnings · Jest **209 passed**, 33 suites |
| AdminWeb | typecheck + production build clean, committed bundle byte-identical |

**Two client CI jobs added** (`mobile-client`, `admin-web-build`). The mobile app is a submodule and
had no job anywhere in the pipeline — nothing compiled, linted or tested it, so a change breaking its
build was discoverable only on a device, and its API-path/wire-contract suites (the client half of
the drift guard) never ran. `admin-web-build` covers the React SPA, which `admin-build-test` does not
build either.

### Sixth pass — the pipeline that had never run, and the leak that reproduced every time

The previous two passes added CI jobs and checked them by reading `.github/workflows/ci.yml`. This
pass asked the runners instead (`gh run list`), and the answer was that **every push has been red,
and every backend job has been dying at `Initialize containers` in ~12 seconds** — before the
checkout, before the restore, before a single test. The E2E jobs I had "verified locally" had never
executed in CI at all. Three independent defects, none visible in the workflow text:

| Defect | Symptom | Root cause |
|---|---|---|
| postgres `--health-cmd pg_isready -U payguard` unquoted in `options:` | `unknown shorthand flag: 'U' in -U`, exit 125 | The runner passes `options` as arguments, so the unquoted value ends at `pg_isready` and `-U payguard` is parsed as docker flags. The redis and rabbitmq entries were already quoted; only postgres was not. |
| the mobile submodule is a *separate private* repository | `fatal: repository 'https://github.com/PayGuard-NG/PayGuard-Mobile.git/' not found` | `actions/checkout` clones submodules with the workflow's own `GITHUB_TOKEN`, which cannot read a different repository — private or not. It needs a PAT. |
| `asterisk-config/entrypoint.sh` committed **mode 100644** | `exec: "/usr/local/bin/entrypoint.sh": permission denied` | The file is bind-mounted as the container's entrypoint, so the exec bit is the whole contract. It works on Windows because a Windows bind mount ignores the mode and presents 0755, which is why years of local Asterisk lab runs never showed it. |

Each mechanism was reproduced before it was fixed, and each fix verified:

- `docker create --health-cmd pg_isready -U payguard …` → `unknown shorthand flag: 'U' in -U` (the
  CI's exact error); the quoted form creates the container.
- The two client jobs now assert `MOBILE_SUBMODULE_TOKEN` and fail with that instruction instead of
  an opaque clone error, then clone `PayGuard-NG/PayGuard-Mobile` explicitly at the SHA the parent
  pins (`git ls-tree HEAD src/PayGuard.Mobile`) — so the PAT needs read access to the mobile repo
  only, never to this one.
- An image built with the entrypoint at 0644 fails with the CI's exact message; at 0755 it runs. The
  index is now 100755.

**The leak that reproduced every time.** `PaymentLinkSponsorshipTests` held
`private readonly PostgresRaceFixture _fixture = new();` — a field initializer, and xUnit constructs
a test class **once per test method**. Six Postgres-backed tests meant six throwaway databases per
run and **zero** disposals (xUnit does not dispose plain fields). Counting inside one green run of
that project settles it: before 6, after 6, delta 6 created / 0 dropped. The earlier "0 → 0, not
reproducible" reading was taken against a run whose sweep had just reclaimed the previous run's six,
with this file's six not yet counted — the sweep was hiding the leak it was cleaning up.

Fixed at the source: the fixture is now created per test with `using` in that one test. A green run of
the project leaves **0**.

A second, independent leak class was closed in the fixture itself: `Dispose` began with
`if (!IsAvailable) return;`, which skips the only drop the fixture can perform when `CREATE DATABASE`
succeeded but the schema step then failed — the tests log SKIP, the run stays green, and the database
stays behind. It now tracks creation separately from initialization and drops whenever the database
was created. `Fixture_Drops_A_Database_It_Created_But_Could_Not_Initialize` injects a post-creation
failure through an internal seam and asserts the database is gone; reverting the guard to
`if (!IsAvailable) return;` makes it fail and leaves a real leaked database behind, so it detects the
defect rather than accompanying it.

**Verification, this pass**

| Run | Result |
|---|---|
| Full matrix (`PayGuard.slnx`, the pre-push shape) | **1,664 passed, 11 skipped, 0 failed** (9 projects; +1 from the new regression test) |
| `dotnet build PayGuard.slnx -p:TreatWarningsAsErrors=true` | 0 warnings, 0 errors |
| `payguard_race_*` databases, full-solution green run | **before 0 → after 0**; the same count was 6 → 6 before the fix, in one run |
| Leak regression test, `Fixture_Drops…` | passes; with the old guard restored it fails and leaks a database (mutation-checked) |
| `--health-cmd` quoting | reproduced the CI error unquoted; quoted form creates the container |
| entrypoint exec bit, 0644 vs 0755 (Linux container) | 0644 → the CI's exact `permission denied`; 0755 → the wrapper runs |
| **GitHub runners, after the fixes** (`e92390f`) | **8 of 9 CI jobs green** — `api-path-contract`, `mobile-client`, `admin-web-build`, `user-build-test`, `admin-build-test`, `payment-link-e2e`, `endpoint-smoke-e2e`, `qa-validation-gate` all pass; the first time any backend job has ever reached a test in CI |
| Asterisk Lab Smoke on the runners | **green** (the exec-bit fix) |

Two follow-on findings from the runner verification itself, both fixed in the same pass:

- **The first `mobile-client` run died at `npm ci` with ERESOLVE**: commit `ea6fd18` had bumped
  `react-native` 0.86.2 → 0.86.3 in `package.json` without regenerating `package-lock.json`, and
  the lock's `@react-native/jest-preset@0.86.2` (react-native's optional peer) cannot satisfy
  0.86.3's exact-peer requirement. Fixed in the submodule (`cc818f5`) by pinning the preset as an
  explicit devDependency and regenerating the lock; the job then passed on the runners. This is
  exactly the class of break the new job exists to catch — nothing local had noticed because
  `node_modules` predates the bump.
- **`deploy-production` is the one red job, and it is red by design.** The fail-closed credential
  gate refuses to deploy while the `production` environment secrets are unset (all eight map to
  empty), which is the correct state for a project that has not cut over: better a blocked deploy
  than live traffic on placeholder credentials. It turns green when production secrets are added —
  listed in the `deploy-production` job and validated by `scripts/validate-production-config.py`.

Carried forward unchanged: production cutover still requires
`scripts/validate-production-readiness.sh` against the real environment, telephony credentials are
still required in the prod `.env`, and G8b role swap is a per-environment ops step.
`MOBILE_SUBMODULE_TOKEN` is now set (Sept 22) and the client jobs run green with it.

## Addendum — pass 8 (September 22, 2026): lint zero, outbox events, migration alignment

Four remediation items closed in one pass, with one new defect the verification loop itself caught:

- **Mobile lint: 122 → 16 warnings, 0 errors.** A hoister script (`scripts/lint-inline-styles.py`)
  moved static inline style objects into the StyleSheet factory JSX resolves against (deduped,
  collision-checked) and replaced them with `styles.X` refs; objects with dynamic members were
  split manually (static part hoisted, dynamic part left as an array member, which the rule
  permits). The script's first version had two real bugs found by typechecking its own output:
  brace matching started one level shallow (silently hoisting nothing), and entries went into a
  module-level `styles` block that themed files shadow — the target must be the `makeStyles`
  factory. `eslint --fix` cleaned the auto-fixable remainder; the last nested-component warning
  (`tabBar={props => <FloatingTabBar/>}`) is pinned with an inline disable because bottom-tabs
  *calls* `tabBar` as a function — passing the component type (the rule's suggestion) throws
  "Invalid hook call" at runtime, which the Dashboard test suites caught immediately.
- **Skipped backend test repaired, not documented.** `EscrowRepositoryTests.Update_SavesChanges`
  was skipped for an InMemory `DbUpdateConcurrencyException` on tracked-entity navigation changes.
  `EscrowRepository.UpdateAsync` has since been hardened to reconcile child-event states against
  the database — the exact fix for that failure — so the skip was obsolete. The test now runs and
  asserts the behavior (aggregate update + new child event persisted, verified on a fresh
  context). Backend skips drop 11 → 10; the remaining two are the opt-in real-stack test and the
  documented InMemory cluster quorum case.
- **Schema bootstrap → EF migrations (remainder closed).** The six tables that existed only as
  idempotent `Program.cs` bootstrap SQL (4× scoring, `session_event_logs`,
  `refresh_token_usage_log`) are now created by `AddBootstrapOnlyTables` (IdentityDbContext);
  the escrow outbox table ships in `AddQueuedDomainEventsOutbox`. Verified on a virgin database:
  migrations alone produce every previously bootstrap-only table.
- **Domain events now publish through a transactional outbox.** `IEventBus` in composition is
  `OutboxEventBus` over `RabbitMqEventBus`: publishes are committed as
  `escrow.queued_domain_events` rows in the SAME transaction as the state change, and
  `DomainEventOutboxWorker` drains them to RabbitMQ with claim/retry/delivery semantics. A crash
  can no longer separate an event from the state it announces (the old in-memory bus lost events
  on any post-commit crash; RabbitMQ loss now costs a redelivery, not a lost event).
- **Defect caught by verification:** DI scope validation refused the fresh host — the singleton
  `TransactionAutoCancelService` consumed the now-scoped `IEventBus` from the root provider. Fixed
  by resolving the bus from the sweep's own scope, so auto-cancel events flow through the same
  transactional path as controller-driven ones. Only reachable on a real host boot, not in the
  unit tests (they construct the service directly).

| Run | Result |
|---|---|
| Full matrix (`PayGuard.slnx`, pre-push shape) | **1,665 passed, 10 skipped, 0 failed** (9 projects) |
| `dotnet build PayGuard.slnx -p:TreatWarningsAsErrors=true` | 0 warnings, 0 errors |
| Fresh-DB boot (`Database__ApplyMigrationsOnStartup=true`) | all contexts migrate; bootstrap-only tables verified present; DI validation clean |
| Mobile | typecheck clean · lint **0 errors / 16 warnings** · Jest **209 passed**, 33 suites |
| `check-api-path-contract.mjs` | OK — 108 client paths, 260 routes |

Remaining open (unchanged, and not closable from a dev machine): the four staging-validation
battery items, the full user/admin journey sign-offs, EAS store submission (runbook now in
`MOBILE_RELEASE_PIPELINE.md`; credentials are account-owner work), and crash-reporting SDK
selection.

---

## Re-audit addendum - November 11, 2026

> Supersedes the error-event backlog row in the September 18 addendum. Method: live PostgreSQL and immudb queries, admin API probes on the unified local stack, and the full `PayGuard.Web.Tests` suite.

| Area | Prior finding | November 11 state |
|---|---|---|
| Error-event backlog | 1,377 -> 0 unresolved across 11 groups (2026-09-18) | 6,420 fixed, 31 open, 6,451 total. The 31 are the reviewed historical `other` remainder: 15 Sep-28 DB connection errors, 12 Nov-7 schema-drift rows, 2 Paystack DVA failures, 2 regex timeouts. No confirmed fix date exists for them |
| Break-glass expiry | Live P12 signature emitting every 60 seconds | Fixed with EF `ExecuteUpdateAsync`; 30-minute quiet gate passed; all 2,222 P12 rows resolved |
| Immutable error-event mirror | Status appends could silently miss rows | 6,420 distinct fixed ids match PostgreSQL with 0 missing Fixed status rows; 18 historical rows backfilled through the audited API |
| Error-event functionality | Time-to-fix widget and P1-P11 classifier | `P12 break-glass-expiry` added; classifier now checks message and stack trace; immudb count failures fall back to PostgreSQL; dry-run resolver supports audited bulk cleanup |
| Test state | Web.Tests 425 in September | `PayGuard.Web.Tests` 535 passed, 0 failed; AdminApi 286 passed, 11 skipped |

**Known discrepancies:** seven pre-existing 2026-09-03 rows have `ResolvedAt`/`ResolvedBy` but NULL `FixedAt`; immudb's `error_events` total is 6,439 vs PostgreSQL 6,451 (pre-existing 12-row total mismatch), while open and distinct-fixed counts match.

## Re-audit addendum - November 11, 2026 (mobile)

> Scope: mobile submodule commits `ebde6fd` and `3cbac2b`. Method: mobile TypeScript check, targeted Jest suites for the changed screens/components, and a full mobile Jest run.

| Area | November 11 state |
|---|---|
| Mobile TypeScript | ✅ `npm run typecheck -- --pretty false` passes with 0 errors |
| Changed Jest suites | ✅ `OtpInput`, `RegisterScreen`, and `DashboardReleaseAndAnalytics`: 12 passed, 0 failed |
| Full mobile Jest | ⚠️ 241 passed, 2 skipped, 6 failed across 36 of 37 suites (1 skipped suite) |
| OTP verification | ✅ Animated six-digit tiles, `idle/error/success` states, reduced-motion handling, platform autofill hints, and six-digit gating on the Register screen |
| Dashboard activity | ✅ 7-day escrow chart built from the full transaction list, with today highlight and accessibility summary; regression test pins the full-list behaviour |
| Button styling | ✅ Shadows removed from 11 mobile button styles; OTP tiles and cards retain elevation |

**Known failure:** all six Jest failures are in the pre-existing stale `SettingsServerUrl.test.tsx`, which still expects `server-editor-input` inside `SettingsScreen`. Commit `04ea124` removed the embedded `ServerAddressEditor` but left the component import in `SettingsScreen.tsx`; the test file was not changed by this work. Resolve by restoring the editor or updating/removing the suite to match the pre-login `ServerSettingsScreen` flow.
