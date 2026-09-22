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
| Full .NET test matrix | **PASS with 1 skip** | 1,004 passed, 1 skipped, 0 failed across 9 backend test projects |
| Web static JavaScript | **PASS** | `node --check` passed for the web application JavaScript files checked |
| Mobile TypeScript | **PASS** | `npm run typecheck` completed successfully |
| Mobile Jest | **FAIL** | 12 suites passed, 1 failed, 1 skipped; 93 tests passed, 5 failed, 2 skipped. All failures are in `__tests__/ToastContext.test.tsx` |
| Mobile ESLint | **FAIL** | 23 errors and 132 warnings (155 total problems) |
| Base Docker Compose | **PASS parse** | `docker compose -f docker-compose.yml config --quiet` |
| ~~Staging Docker Compose~~ | **REMOVED** | `docker-compose.staging.yml` was merged into `docker-compose.yml` (single "payguard" project; roadmap item 29) |
| Mobile Docker Compose | **BLOCKED** | Missing required `src/PayGuard.Mobile/.env` |
| Production Docker Compose by itself | **FAIL parse** | `payguard-admin-api` depends on undefined service `postgres`; use the intended deployment overlay or correct the dependency definition before treating this file as standalone-valid |
| Root Asterisk smoke Compose path | **UNVERIFIED/FAIL** | `asterisk-smoke.compose.yml` is absent at the repository root; the CI workflow references `.github/asterisk-smoke.compose.yml` instead |
| Configured Dev Tunnel | **UNREACHABLE during audit** | Health, Swagger, and SignalR negotiate probes all returned HTTP 000 after a 15-second timeout |

### Backend test breakdown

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

## Known mobile failure

`src/PayGuard.Mobile/src/context/ToastContext.tsx` currently defines empty toast icons (`icon: ''`) for success, error, warning, and info. The corresponding tests expect `✅`, `❌`, `⚠️`, and `ℹ️`, which accounts for the five failing assertions. This is a product/test mismatch, not a TypeScript compilation failure.

ESLint is also not clean. The 23 errors and 132 warnings should be triaged separately; do not describe the mobile project as lint-clean until that work is complete.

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
| Scratch databases | Not previously checked | ⚠️ **Found and cleaned: 17 orphaned `payguard_race_*` databases plus `payguard_migcheck`.** The payment race fixture drops its database on dispose, so a *normal* run is clean (re-verified: count unchanged after a green run) — the orphans accumulated from test hosts killed mid-run, including by command timeouts. Cleaned all 18; the migration-clone test again left nothing behind. Left open: an aborted test host can still leak one, since `DROP` cannot run after `SIGKILL`. |

Carried forward unchanged: production cutover still requires `scripts/validate-production-readiness.sh` against the real environment, and telephony credentials are still required in the prod `.env`.
