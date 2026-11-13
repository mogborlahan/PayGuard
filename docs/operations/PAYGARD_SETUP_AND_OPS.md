# PayGuard — Setup & Operations Guide

> **Consolidated guide** covering development setup, local runbook, mobile app setup, QA test plan, production deployment, operations runbook, and contributing guidelines.
>
> **Generated:** July 20, 2026
> **Validation update:** August 7, 2026 — see `PROJECT_HEALTH_AUDIT.md` for verified results and known blockers.
>
> **Source documents merged:** `README.md`, `CONTRIBUTING.md`, `RUNBOOK.md`, `DEV_SETUP.md`, `QA_TEST_PLAN.md`, `PRODUCTION_DEPLOYMENT.md`, `operational-runbook.md`
>
> | Old File | Content Now In |
> |----------|---------------|
> | `README.md` | Sections 1, 2, 4, 6, 7 |
> | `RUNBOOK.md` | Sections 1, 2, 3, 4, 6, 7, 8 |
> | `CONTRIBUTING.md` | Section 12 |
> | `DEV_SETUP.md` | Section 5 |
> | `QA_TEST_PLAN.md` | Section 9 |
> | `PRODUCTION_DEPLOYMENT.md` | Section 10 |
> | `operational-runbook.md` | Section 11

---

## Table of Contents

1. [Quick Start](#1-quick-start)
2. [Prerequisites](#2-prerequisites)
3. [Start Infrastructure (Docker)](#3-start-infrastructure-docker)
4. [Run the APIs](#4-run-the-apis)
5. [Mobile App Setup](#5-mobile-app-setup)
6. [Run Tests](#6-run-tests)
7. [Common Commands Reference](#7-common-commands-reference)
8. [Troubleshooting](#8-troubleshooting)
9. [QA Test Plan](#9-qa-test-plan)
10. [Production Deployment](#10-production-deployment)
11. [Operations Runbook](#11-operations-runbook)
12. [Contributing Guidelines](#12-contributing-guidelines)
13. [Environment Variables Reference](#13-environment-variables-reference)

---

## 1. Quick Start

One-liner to get everything running:

```bash
# Clone and enter project
git clone git@github.com:mogborlahan/PayGuard.git
cd PayGuard

# Copy environment config
copy .env.example .env

# Start Docker services (PostgreSQL, Redis, RabbitMQ, MinIO)
docker compose up -d

# Apply database migrations
dotnet ef database update --project src/PayGuard.Web

# Build and run
dotnet build PayGuard.User.slnx

# Start the User API (in terminal 1)
dotnet run --project src/PayGuard.Web

# Start the Admin API (in terminal 2)
dotnet run --project src/PayGuard.AdminApi
```

> **🚀 Recommended startup:** Use `bash scripts/start-dev.sh` to auto-kill stale processes, rebuild, and start both APIs with a single command. See [Section 4.5](#45-startup-script-recommended) for details.

### Verify Everything Works

| Check | Command/URL |
|-------|------------|
| Health Check | `curl http://localhost:5001/api/health` |
| Readiness Check | `curl http://localhost:5002/api/health/ready` |
| Swagger UI | Open `http://localhost:5001/swagger` in browser |
| Admin Health | `curl http://localhost:5002/api/health/ready` |

### All Running Services

| Service | URL | How to Start |
|---------|-----|-------------|
| PostgreSQL | `localhost:5432` | `docker compose up -d` |
| Redis | `localhost:6379` | `docker compose up -d` |
| RabbitMQ | `localhost:5672` / `15672` | `docker compose up -d` |
| MinIO | `localhost:9000` / `9001` | `docker compose up -d` |
| immudb (+ console) | `localhost:3322` / `8082` | `docker compose up -d` |
| Mailpit | `localhost:8025` (SMTP `1025`) | `docker compose up -d` |
| Asterisk | `localhost:5060` (SIP) | `docker compose up -d` |
| Adminer | `localhost:8888` | `docker compose up -d` |
| PayGuard.Web (User API) | `localhost:5001` | `docker compose up -d` *or* `dotnet run --project src/PayGuard.Web` |
| PayGuard.AdminApi | `localhost:5002` | `docker compose up -d` *or* `dotnet run --project src/PayGuard.AdminApi` |
| PayGuard.AuditWorker | — (background) | `docker compose up -d` — polls `admin.immutable_audit_outbox` and writes immutable audit entries to immudb; keeps an `admin.immutable_audit_worker_heartbeat` row |

---

## 2. Prerequisites

| Tool | Version | Check Command |
|------|---------|---------------|
| .NET SDK | 10.0+ | `dotnet --version` |
| Docker Desktop | Latest | `docker --version` |
| Git | Latest | `git --version` |

### Installing .NET 10 SDK

```bash
# Windows (winget)
winget install Microsoft.DotNet.SDK.10

# macOS (homebrew)
brew install dotnet-sdk

# Ubuntu/Debian
wget https://dot.net/v1/dotnet-install.sh
chmod +x dotnet-install.sh
./dotnet-install.sh --channel 10.0
```

### Installing Docker Desktop

Download from [docker.com/products/docker-desktop](https://www.docker.com/products/docker-desktop/)

### Mobile App Prerequisites

| Tool | Version | Check Command |
|------|---------|---------------|
| Node.js | 22.11+ | `node --version` |
| npm | 10+ | `npm --version` |
| Java JDK | **17+** | `java -version` |
| Android SDK | 34+ | See SDK setup below |

---

## 3. Start Infrastructure (Docker)

### 3.1 Start All Services

```bash
docker compose up -d
```

### 3.2 Verify Services Are Healthy

```bash
docker compose ps
# All services should show 'healthy' status
```

### 3.3 View Logs

```bash
docker compose logs --tail=50
docker compose logs postgres --tail=20
```

### 3.4 Stop Infrastructure

```bash
docker compose down          # Stop containers
docker compose down -v      # Stop and delete volumes (data loss!)
```

### 3.5 Access Management UIs

| Service | URL | Credentials |
|---------|-----|-------------|
| RabbitMQ Dashboard | http://localhost:15672 | `payguard` / `payguard_dev` |
| MinIO Console | http://localhost:9001 | `payguard` / `payguard_dev` |

---

## 4. Run the APIs

### 4.1 Apply Database Migrations

```bash
dotnet ef database update --project src/PayGuard.Web
```

### 4.2 Start the User API

```bash
dotnet run --project src/PayGuard.Web
```

The User API starts on **http://localhost:5001** (via `launchSettings.json`).

Key URLs:
| Page | URL |
|------|-----|
| Swagger UI | `http://localhost:5001/swagger` |
| Health Check | `http://localhost:5001/api/health` |
| Readiness | `http://localhost:5001/api/health/ready` |
| Escrow Landing | `http://localhost:5001/pay/{token}` |

### 4.3 Start the Admin API

```bash
dotnet run --project src/PayGuard.AdminApi
```

The Admin API starts on **http://localhost:5002** (via `launchSettings.json`).

All admin endpoints are at `/api/v1/admin/*` and require JWT authentication with an admin role.

### 4.4 Hot Reload (Optional)

```bash
dotnet watch run --project src/PayGuard.Web
dotnet watch run --project src/PayGuard.AdminApi
```

### 4.5 Startup Script (Recommended)

The `scripts/start-dev.sh` script provides a single-command startup that:
- Auto-kills stale `dotnet.exe` and `VBCSCompiler.exe` processes
- Checks that ports 5001 and 5002 are free (force-kills any conflicting processes)
- Rebuilds the User API and optionally the Admin API
- Starts both servers in background with `--no-build`
- Waits for health checks to pass before reporting success
- Saves PIDs to `/tmp/payguard_user.pid` and `/tmp/payguard_admin.pid`

```bash
# Start both User + Admin APIs
bash scripts/start-dev.sh

# Start only the User API
bash scripts/start-dev.sh user
```

> **Why use this?** The script prevents the common "stale server" issue where an old process continues serving old code. This was the root cause of registration returning "Email is invalid" errors after the NIN-only registration update (see §8.6).

### 4.6 Seed Demo Data

```bash
psql -h localhost -U payguard -d payguard -f scripts/seed-data.sql
```

**Test Credentials:**
```json
{
  "buyer": { "email": "chiamaka.eze@test.com", "password": "PayGuard2024!" },
  "seller": { "email": "emeka.okonkwo@test.com", "password": "PayGuard2024!" },
  "admin": { "email": "admin@payguard.com", "password": "Admin@123" }
}
```

---

## 5. Mobile App Setup

> *Source: DEV_SETUP.md*

### 5.1 Quick Start

```bash
# Navigate to the mobile app
cd src/PayGuard.Mobile

# Install npm dependencies
npm install

# Link font assets to native projects
npx react-native-asset

# Start Metro bundler (keep this terminal open)
npx expo start

# In another terminal, run the app:
npm run android   # for Android
# or
npx expo start --ios       # for iOS (macOS only)
```

### 5.2 Java 17+ JDK Installation

React Native 0.86 requires **Java 17 or later**.

**Windows:**
```powershell
winget install Microsoft.OpenJDK.17
[Environment]::SetEnvironmentVariable("JAVA_HOME", "C:\\Program Files\\Microsoft\\jdk-17.0.19.10-hotspot", "User")
```

**macOS:**
```bash
brew install openjdk@17
export JAVA_HOME=$(/usr/libexec/java_home -v 17)
```

### 5.3 Android SDK Installation

**Option A: Via Android Studio (Recommended)**
1. Install [Android Studio](https://developer.android.com/studio)
2. Open SDK Manager → Install **Android 13/14 (API 33/34)** + **Build-Tools 34.0.0**

**Option B: Via Command Line**
```powershell
mkdir C:\Android
cd C:\Android
curl -L -o cmdline-tools.zip https://dl.google.com/android/repository/commandlinetools-win-11076708_latest.zip
# Extract and install SDK components
cmdline-tools\latest\bin\sdkmanager.bat --sdk_root=C:\Android "platforms;android-34" "build-tools;34.0.0"
```

### 5.4 Font Assets

Ubuntu fonts are pre-installed in the repository:

| File | Font Name | Weight |
|------|-----------|--------|
| `assets/fonts/Ubuntu-Regular.ttf` | `Ubuntu-Regular` | 400 (Regular) |
| `assets/fonts/Ubuntu-Medium.ttf` | `Ubuntu-Medium` | 500 (Medium) |
| `assets/fonts/Ubuntu-Bold.ttf` | `Ubuntu-Bold` | 700 (Bold) |

Link with: `npx react-native-asset`

### 5.5 Building the APK

```bash
# Debug build
cd src/PayGuard.Mobile/android
./gradlew assembleDebug
# APK: android/app/build/outputs/apk/debug/app-debug.apk

# Release build (first time: generate signing key)
keytool -genkey -v -keystore app/release.keystore -alias payguard -keyalg RSA -keysize 2048 -validity 10000
./gradlew assembleRelease
# APK: android/app/build/outputs/apk/release/app-release.apk
```

---

## 6. Run Tests

### 6.1 By Solution

```bash
dotnet test PayGuard.User.slnx        # User API + shared tests
dotnet test PayGuard.Admin.slnx       # Admin API + shared tests
dotnet test PayGuard.slnx             # Everything
```

### 6.2 Specific Test Projects

```bash
dotnet test tests/PayGuard.Web.Tests
dotnet test tests/PayGuard.AdminApi.Tests
dotnet test tests/PayGuard.Payments.Tests
dotnet test tests/PayGuard.SignalR.Tests
```

### 6.3 With Code Coverage

```bash
dotnet test --collect:"XPlat Code Coverage"
```

### 6.4 Mobile Tests

```bash
cd src/PayGuard.Mobile
npx jest --passWithNoTests --verbose
npx tsc --noEmit
```

### 6.5 E2E Smoke Tests

The maintained endpoint smoke pass is the bash runner — it drives the live API end to end
(registration → KYC → login → role switch → payment links → escrow → notifications → profile),
provisioning its own account and deleting it again at the end:

```bash
# Both APIs running (5001 user, 5002 admin), then:
ADMIN_PASSWORD=PayGuard_Admin_2026! bash scripts/e2e-smoke-test.sh

# It exits 0 only when every check passed AND the account was cleaned up.
# Without ADMIN_PASSWORD the account is kept behind and reported as such.
```

Two properties of this runner are worth keeping: a missing JSON field yields an empty string
rather than aborting the run (`set -e` + `pipefail` used to end the script mid-flight, so a drifted
response produced a silent exit with no tally), and the result summary is printed from an EXIT trap,
so a run can never end without saying how many checks passed. A cleanup that cannot run is counted
as a failure, since it leaves an account on a shared environment.

**This runner is a CI gate.** The `endpoint-smoke-e2e` job in `.github/workflows/ci.yml` boots
`PayGuard.Web` against the job's Postgres/Redis/RabbitMQ, seeds mock-mode config, and runs the
script on every push and pull request. It exists because the runner is a *route-existence*
contract test, and it catches a class of drift no unit test sees: documented paths missing their
`/v1` segment, renamed or removed resources (`/api/transactions` → `/api/v1/escrow`), endpoints
that were deleted but stayed in the docs, and a registration payload shape the API had rejected
for several releases. Each of those is a 404/400 here and a green unit run everywhere else.
The job passes no `ADMIN_PASSWORD`, so the audited cleanup step is skipped by design — the job's
database is discarded. `deploy-production` depends on this job, so a broken contract blocks a
deploy.

Three settings in the job's start step are load-bearing; dropping any of them makes the job fail
in a way that looks unrelated to its cause:

| Setting | Why it is required |
|---------|--------------------|
| `Database__ApplyMigrationsOnStartup: "true"` | Migrations are opt-in. Without it `SeedRolesAsync` queries `identity.AspNetRoles` on an empty database and the host throws at startup — the log says `relation "identity.AspNetRoles" does not exist`, and the job reports "PayGuard.Web failed to start". |
| `Otp__AllowMockValidation: "true"` | `appsettings.json` ships this `false`; the compose stack only has `true` because docker-compose loads `.env`, and `dotnet run` does not. Without it every registration stops at `verify-email` with `Invalid or expired OTP`. Production rejects the flag regardless of config. |
| gate on `/api/health`, not `/api/health/ready` | Readiness aggregates postgres, redis, rabbitmq, **MinIO and immudb**. These jobs run the first three, so `ready` returns 503 forever. No flow in either runner touches MinIO or immudb. Liveness still fails when the host does not start, which is the case that matters. |

### 6.6 API contract checks

Two scripts keep the clients, the docs and the routes from drifting apart. Both are wired into CI.

```bash
# Client paths vs controller routes — hermetic, no running host, seconds to run.
node scripts/check-api-path-contract.mjs

# Regenerate the combined OpenAPI file from BOTH apps (Web 5001 + AdminApi 5002).
node scripts/generate-api-spec.mjs
node scripts/generate-api-spec.mjs --check           # is the committed file current?
node scripts/generate-api-spec.mjs --check-coverage  # does it document everything served?
```

**Route prefix rule.** `VersionPrefixConvention` rewrites `api/x` → `api/v1/x` for every controller
except `PaystackWebhook`, `IvrWebhook` and `Health` — the two webhook URLs are configured in
external systems (Paystack's dashboard, the telephony provider's callback field), so they must stay
stable. The IVR webhook's route is asserted against `DeliveryService.IvrWebhookPath` by a test. A client path that forgets `v1` is a production 404 that no
compiler, test or build reports — axios rejects, the screen shows a generic failure. Fourteen mobile
calls were in exactly that state, several of them two lines below a sibling call that had it right.
`check-api-path-contract.mjs` reads the route templates out of controller source and the paths out of
client source, so it needs no host and runs in the `api-path-contract` CI job on every push and PR.
The only legitimately unversioned paths are the two the server declares with an absolute `~/api/...`
template (`/api/trust-score/me`, `/api/users/{id}/trust-badge`); they are allow-listed by name so
adding another is a deliberate edit. The script refuses to pass if it finds suspiciously few routes
or client paths, so a moved directory fails loudly instead of silently checking nothing.

**Regenerating the spec.** `docs/api/swagger-spec.json` is generated, and neither app documents the
other's routes, so it must be merged from both — dumping `PayGuard.Web` alone silently drops every
`/api/v1/Admin/*` path. Swagger is served in Development only, so start the stack (or run the two
apps) first. The committed info block is curated in the script rather than taken from the apps,
because neither configures one. Regeneration refuses to run if the two documents define the same
schema name differently, rather than silently preferring one and producing a spec that is wrong
about the other.

The `endpoint-smoke-e2e` job also runs `--check-coverage` against the `PayGuard.Web` instance it
already boots, so the committed file cannot slide behind the API again — it had drifted 73 endpoints
(chat, sessions, switch-role, delivery, the whole Dispute surface) before this existed. AdminApi is
not part of that job, and the script skips an unreachable source instead of failing on it.

**When the live document is the reference.** If the committed file and a running app disagree, the
running app wins: `http://localhost:5001/swagger/v1/swagger.json` is generated from the code.

The start step also passes `--no-launch-profile`, so `ASPNETCORE_URLS` is authoritative: plain
`dotnet run` reads `launchSettings.json`, which binds 5105 as well and would silently ignore a
changed port.

> **CLOSED — `payment-link-e2e` (the 409).** The four defects above were found by running that
> job's database from scratch, and all four are fixed. The remaining failure was reported here as
> "`POST /api/v1/Payments/initialize` returns 409"; reproducing it on a CI-shaped database showed
> the 409 is actually on **`POST /api/v1/Payments/verify`**, and the cause was not provider routing
> at all but a **config-read caching bug**:
>
> 1. `AdapterConfigurationProvider.GetConfigAsync` caches an absent key as `string.Empty`.
> 2. `GetStringAsync` returned that cached value verbatim instead of the caller's default, so
>    `payment.active_provider` resolved to `"paystack"` on the *first* read in each 30-second
>    window and to `""` on every read after it.
> 3. `ConfigDrivenAdapterSelector.GetAdapterByName("")` then threw
>    `InvalidOperationException: Provider '' is not registered for prefix 'payment'`, which
>    `ExceptionHandlingMiddleware` maps to `409 CONFLICT`.
>
> The compose stack never showed it because `seed-data.sql` inserts a real
> `payment.active_provider` row; the CI job seeds only mock-mode configuration, so the key is
> absent. `verify` was simply the first payment call to land inside the cache window.
>
> **Proof:** the underlying message (`Provider '' is not registered for prefix 'payment'`) is in the
> error-events sink, keyed by the response's `correlationId` — the middleware logs 4xx exceptions at
> Warning *without* their message, which is why the body alone could not identify it. After the fix
> the flow is **23/23 on a from-scratch CI-shaped database** (virgin database + mock seed + the
> job's env, no `.env`).
>
> Fixes shipped: an absent-or-blank value now falls back to the supplied default (all four adapter
> selectors, not just payments), and the selector treats a blank active-provider name as "unset"
> rather than a provider literally named `''`. An explicitly configured *unknown* name still throws,
> so a typo keeps failing loudly instead of silently routing payments elsewhere. Regression tests:
> `AdapterConfigurationProviderTests` (7).

**Two client-side CI jobs also exist now** (`mobile-client`, `admin-web-build`): the mobile app is a
submodule and had no job at all, so nothing compiled or tested it, while `admin-build-test` builds
only C#. The mobile job runs typecheck, lint and its 33 Jest suites (including the API-path and
wire-contract tests); the AdminWeb job runs the same `npm run build` a release uses. Both need
Node 22.

> **CI prerequisite — `MOBILE_SUBMODULE_TOKEN`.** `src/PayGuard.Mobile` lives in a *separate
> private* repository (`PayGuard-NG/PayGuard-Mobile`), and a workflow's `GITHUB_TOKEN` can only read
> its own repository, so `submodules: recursive` fails with `fatal: repository ... not found` on
> every job that needs the submodule. Set a repository secret `MOBILE_SUBMODULE_TOKEN` — a
> fine-grained PAT with **read** access to `PayGuard-NG/PayGuard-Mobile` (it does not need access to
> this repo; the parent is checked out with the built-in token). The two client jobs check for it
> first and fail with that instruction rather than an opaque clone error. Without it,
> `api-path-contract` and `mobile-client` stay red.
>
> **CI has been red on every push for a different, silent reason — now fixed.** Three defects meant
> no job but `admin-web-build` ever reached a single step:
>
> | Defect | Symptom | Fix |
> |---|---|---|
> | `--health-cmd pg_isready -U payguard` was **unquoted** in the `options:` of every postgres service | `unknown shorthand flag: 'U' in -U`, exit 125 in *Initialize containers* — the runner splits the unquoted value, so docker reads `-U` as a flag. Killed `user-build-test`, `admin-build-test`, `payment-link-e2e`, `endpoint-smoke-e2e` in ~12s, i.e. **no backend test or E2E job had ever run in CI** | quoted (the redis/rabbitmq health-cmds already were) |
> | the mobile submodule is a *different private* repo | `repository not found` at checkout | explicit clone with `MOBILE_SUBMODULE_TOKEN` |
> | `asterisk-config/entrypoint.sh` was committed **mode 100644** | `exec: "/usr/local/bin/entrypoint.sh": permission denied` in the Asterisk Lab Smoke | `git update-index --chmod=+x` (100755) — it works locally on Windows only because a Windows bind mount ignores the mode bit, which is why it was never seen |
>
> Both mechanisms were reproduced locally before being fixed, and the fixes verified: the quoted
> `--health-cmd` creates the container where the unquoted form exits 125 with the CI's exact error,
> and an image built with the entrypoint at 0644 fails with the CI's exact message while 0755 runs
> it.
>
> **Runner-verified (Sept 22):** with the fixes pushed, 8 of 9 CI jobs pass — including
> `mobile-client`, which surfaced one more latent break on its first real run: `react-native` had
> been bumped to 0.86.3 without regenerating `package-lock.json`, so `npm ci` failed with ERESOLVE
> (the lock's jest-preset 0.86.2 cannot satisfy 0.86.3's exact peer requirement). Fixed by pinning
> `@react-native/jest-preset@0.86.3` and regenerating the lock (submodule `cc818f5`). The only red
> job is `deploy-production`, whose fail-closed credential gate correctly refuses to deploy while
> the `production` environment secrets are unset — it turns green at production cutover.

Load profiles run under k6 for the places where latency matters:

```bash
k6 run scripts/e2e-mobile-flow-test.js
k6 run scripts/load-test.js
```

### 6.6 E2E Payment-Link Flow Test

```bash
# Ensure the User API (port 5001) + Postgres are running, then:
# (nothing to seed — the script provisions its own accounts through the registration flow)
node scripts/e2e-payment-link-flow-test.js

# Optional: point at a different base URL
BASE_URL=http://localhost:5001 node scripts/e2e-payment-link-flow-test.js
```

Exercises the exact API sequence the mobile app drives for the payment-link flow end-to-end:

1. Provision 2 KYC-verified buyers + 1 seller through the registration flow (no seeding needed;
   set BUYER_A_LOGIN / BUYER_B_LOGIN / SELLER_LOGIN to reuse existing accounts instead)
2. Seller switches to the Seller role and creates **two** payment links locked to different buyers
3. Buyer verifies link A (item info + seller profile enrichment)
4. Buyer declines link A → seller's link list shows **Cancelled**
5. Buyer redeems link B → escrow created (**AwaitingFunding**)
6. Buyer pays via `/payments/initialize` + `/payments/verify` (mock adapter auto-succeeds)
7. Both buyer and seller see the transaction as **Funded** (+ timeline events)

Exit code `0` if all checks pass, `1` otherwise. Re-running for the same buyer/seller pair requires the deterministic token slots to be freed — the script cleans prior `E2E Item %` links from the `payments.payment_links` table on startup (non-fatal if the Postgres container isn't reachable).

### 6.7 Latest verified test results (September 22, 2026)

| Test Suite | Expected |
|------------|----------|
| Backend tests | **1,663 passed, 11 skipped, 0 failed** in latest full run across 9 projects |
| Real-stack governance tests | **10 passed** against real Postgres/Redis (`PAYGUARD_TEST_REAL_STACK=true`); skipped in the default run |
| Payment-link E2E | **23/23** against a database built from nothing with the CI job's env (`BASE_URL=http://localhost:<port> node scripts/e2e-payment-link-flow-test.js`) |
| Mobile Jest tests | **209 passed, 2 skipped, 0 failed** (33 suites passed, 1 skipped, 34 total) |
| TypeScript compilation | **0 errors** |
| Mobile ESLint | **0 errors, 122 warnings** |
| AdminWeb | typecheck + `vite build` clean |
| AdminWeb typecheck + build | **Clean**, served SPA bundle rebuilt from source |
| E2E smoke tests | **32/32 passed** against the rebuilt local stack, including its own cleanup |
| E2E payment-link flow | **23/23 passed** — provisioned accounts, funded escrow, cleaned up |
| E2E sessions / role-switch | **11/11** and **14/14 passed** |
| E2E registration→KYC→delegation | **ALL PASS** (`scripts/mobile-delegation-e2e.cjs`) |
| E2E mobile QA transport | **Provisioning verified; needs a live dispute fixture** — see §6.8 |

Of the 11 skips, 10 are `RealStackGovernanceTests` (opt-in infrastructure) and 1 is
`EscrowRepositoryTests.Update_SavesChanges` (needs a live Postgres transaction). Any other
skip is a regression in test hygiene.

> The e2e harnesses provision their own accounts and clean them up through the audited admin
delete, so they leave nothing behind. Run them with `ADMIN_PASSWORD=PayGuard_Admin_2026!` (the
bootstrap admin's local default); without it the smoke script skips cleanup by design.

### 6.8 Mobile QA transport harness (needs a fixture it cannot create)

`scripts/qa-mobile-e2e.cjs` now provisions both parties through the real registration flow
(`scripts/lib/e2e-provision.js`) instead of logging in as hardcoded demo accounts — those accounts
were never created by any seeding step, so the harness used to fail at its first login.

It still cannot seed its own **dispute**. It verifies the app's dispute transport against a live
one, so it needs a funded escrow between the two parties with a dispute raised on it. Without one
it now says so explicitly and cleans up the accounts it made:

```bash
BASE_URL=http://localhost:5001 ADMIN_URL=http://localhost:5002 \
  ADMIN_PASSWORD=PayGuard_Admin_2026! node scripts/qa-mobile-e2e.cjs

# No open dispute found for qa-mobile-buyer-1-…@test.payguard.local.
# … Create one (drive the trade in the app, or raise a dispute on an escrow from a prior run).
```

Point it at accounts that already have a dispute with `E2E_BUYER_LOGIN` / `E2E_SELLER_LOGIN`.

---

## 7. Common Commands Reference

### Build & Restore

```bash
dotnet restore PayGuard.User.slnx
dotnet restore PayGuard.Admin.slnx
dotnet build PayGuard.User.slnx
dotnet build PayGuard.Admin.slnx
dotnet build PayGuard.User.slnx -p:TreatWarningsAsErrors=true  # CI mode
```

### Docker Management

```bash
docker compose up -d                    # Start infra services
docker compose down                     # Stop services
docker compose down -v                  # Stop and delete volumes (data loss!)
docker compose logs -f                  # Follow logs
docker compose ps                       # Check health
docker compose restart postgres         # Restart specific service
```

### Database Migrations

```bash
dotnet ef migrations list --project src/PayGuard.Web
dotnet ef database update --project src/PayGuard.Web
dotnet ef migrations add MigrationName --project src/PayGuard.Payments --context PaymentDbContext
dotnet ef migrations remove --project src/PayGuard.Payments --context PaymentDbContext
```

**Production:** APIs do **not** migrate at startup. Run a one-shot migration job before rolling the APIs, then verify its exit code (`scripts/apply-migrations.sh`, or run `PayGuard.AuditWorker` with `Database__ApplyMigrationsOnStartup=true` once). Never enable startup migrations on multiple replicas. The Compose `payguard-audit-worker` applies the `AdminDbContext` migrations at startup (local dev); the admin-schema chain is `InitialCreate` → `AddConfigGovernance` → `AddImmutableAuditOutbox` → `AddImmutableAuditWorkerHeartbeat` → `AddP2AdminSchema`. See `scripts/verify-audit-outbox.sql` and `scripts/verify-audit-worker-claims.sql` for read-only verification of the audit pipeline.

### Clean Build

```bash
dotnet clean && dotnet restore && dotnet build
```

---

## 8. Troubleshooting

### 8.1 Port Already in Use

```bash
netstat -ano | findstr :5001
taskkill /PID <PID> /F
dotnet run --project src/PayGuard.Web --urls "http://localhost:5050"
```

### 8.2 Docker Services Won't Start

```bash
docker info                              # Check Docker is running
docker compose up -d --force-recreate    # Rebuild containers
docker compose logs postgres             # Check logs
```

**Image pulls fail with `no such host` for `mcr.microsoft.com` / `docker.io` (Docker Desktop on Windows/WSL2):**
This is a DNS/IPv6 problem, not a network outage. Two parts:

1. A custom resolver (`1.1.1.1`) in `~/.docker/daemon.json` can block pulls on networks where Cloudflare DNS is unreachable. Set `"dns": ["8.8.8.8"]` (back up `daemon.json` first). Docker Desktop re-applies `"DnsServer": "8.8.8.8"` in `settings-store.json` on restart — that part is expected.
2. Even with a working resolver, pulls can still report `no such host` because Docker resolves AAAA (IPv6) records first while the WSL2 VM has no IPv6 route. Fix by disabling IPv6 in WSL2:
   ```ini
   # C:\Users\<you>\.wslconfig
   [wsl2]
   kernelCommandLine = ipv6.disable=1
   ```
   Then restart Docker Desktop (and WSL: `wsl --shutdown`).

**Adminer crashes with `Failed to listen on [::]:8080 (reason: ... Name has no usable address):`**
The `adminer:latest` image binds IPv6 (`php -S [::]:8080`) by default, which fails when IPv6 is disabled (see above). Override the command in `docker-compose.yml` to bind IPv4:
```yaml
adminer:
  command: ["php", "-S", "0.0.0.0:8080", "-t", "/var/www/html"]
```

**Audit worker crash-looping with `PendingModelChangesWarning`:**
Means the `AdminDbContext` model has changes with no corresponding migration (a misaligned manual bootstrap can also silently skip tables this way). Create/align the migration (`dotnet ef migrations add ... --context AdminDbContext`), and if bootstrap-created objects already exist in the DB, make the migration's DDL idempotent (`IF NOT EXISTS`) and record already-applied migration IDs in `public."__EFMigrationsHistory"`.

### 8.3 Database Connection Error

```bash
docker compose ps postgres               # Check PG is running
docker compose exec postgres psql -U payguard -d payguard -c "SELECT 1;"
```

### 8.4 Build Errors

```bash
dotnet clean && dotnet restore && dotnet build
```

### 8.5 Migration Errors

```bash
dotnet ef migrations list --project src/PayGuard.Web
dotnet ef database update <PreviousMigration> --project src/PayGuard.Web
```

### 8.6 Stale Server Process

If the API runs but returns errors about fields that no longer exist (e.g., `"Email '' is invalid"` after the NIN-only registration update), an old server process is still running with stale DLLs.

**Quick fix:**
```bash
# Kill all stale dotnet processes
taskkill /f /im dotnet.exe
# Or on PowerShell:
Get-Process dotnet | Stop-Process -Force

# Rebuild and restart using the startup script
bash scripts/start-dev.sh
```

**Prevention:** Always use `bash scripts/start-dev.sh` instead of manual `dotnet run`. The script automatically kills stale processes before starting new ones.

### 8.7 API Won't Start — Common Issues

| Issue | Fix |
|-------|-----|
| Stale server process | Kill old `dotnet.exe` processes, then use `bash scripts/start-dev.sh` |
| Missing .env file | Copy `.env.example` to `.env` |
| Docker not running | Start Docker Desktop |
| Wrong .NET version | Check with `dotnet --version` |
| Missing packages | Run `dotnet restore` |
| Port in use | Kill existing process or run `bash scripts/start-dev.sh` (auto-kills) |

### 8.8 Redis Connection Error

```bash
docker compose ps redis
docker compose exec redis redis-cli PING
# Expected: PONG
```

### 8.9 Mobile App Issues

**Gradle fails with "JVM 17 required":** Set `JAVA_HOME` to Java 17+ path in `android/local.properties`.

**TLS "bad_record_mac" errors:** Try different network, disable VPN, or use offline mode: `./gradlew assembleDebug --offline`.

**Metro bundler won't start:** `npx expo start --reset-cache`

**Android emulator not showing:** `emulator -list-avds` then `emulator -avd Pixel_6_API_34`

---

## 9. QA Test Plan

> *Source: QA_TEST_PLAN.md*

### 9.1 Test Environment

| Component | URL |
|-----------|-----|
| PostgreSQL | `localhost:5432` (Docker) |
| Redis | `localhost:6379` (Docker) |
| RabbitMQ | `localhost:5672` (Docker) |
| MinIO | `localhost:9000` (Docker) |
| User API | `http://localhost:5001` |
| Admin API | `http://localhost:5002` |
| Mobile App | React Native; current configured development endpoint is the Microsoft Dev Tunnel (live availability must be checked) |
| Swagger UI | `http://localhost:5001/swagger` |

### 9.2 Backend API Test Categories

| Category | Test Count | Key Tests |
|----------|-----------|-----------|
| Health Check | 2 | Basic + readiness probes |
| Auth | 17 | Register, login, refresh, email/phone verify, forgot/reset password, profile |
| Escrow | 10 | Create, fund, deliver, confirm, cancel, release, refund, dispute |
| KYC | 4 | Upload, list, status, resubmit |
| Dispute | 6 | Open, list, detail, evidence, messages, escalate |
| Notifications | 5 | List, unread count, mark-read, preferences |
| Payment Links | 6 | Create, list, get, redeem, analytics, fee preview |

### 9.3 Mobile App Test Categories

| Category | Tests | Description |
|----------|-------|-------------|
| App Launch & Navigation | M1-M7 | Splash, login, dashboard, tabs, pull-to-refresh, offline, theme |
| Auth Flow | M8-M14 | Register, login, errors, admin block, logout, session restore, token refresh |
| Escrow Flow | M15-M19 | Dashboard, detail, create, fund, delivery |
| Dispute Flow | M23-M26 | List, open, detail, messages |
| Notifications | M27-M29 | List, mark-read, real-time |
| KYC Flow | M30-M32 | Status, upload, resubmit |
| Payment Links | M33-M35 | List, create, copy |
| Settings & Profile | M36-M38 | Toggles, profile, about |

### 9.4 Auth & Security Tests

| # | Test | Expected |
|---|------|----------|
| S1 | Rate limiting on auth endpoints | 429 after limit |
| S2-S3 | Invalid/expired JWT | 401 Unauthorized |
| S4 | Admin endpoint with user JWT | 403 Forbidden |
| S5 | Endpoint without JWT | 401 Unauthorized |
| S6 | Refresh token rotation | Second use rejected |
| S7 | SQL injection attempt | Rejected (parameterized) |
| S8 | XSS attempt | Sanitized |
| S9 | Rate limiting on payment links | 429 after limit |
| S10 | Admin host restriction | 403 from external IP |

### 9.5 SignalR Real-Time Tests

| # | Test |
|---|------|
| R1 | Connect to `/hubs/transaction` — authenticated |
| R2 | Transaction status update → notification received |
| R3 | Connect to `/hubs/notification` — authenticated |
| R4 | New notification → alert received |
| R5 | Disconnect → auto-reconnect within 5s |
| R6 | Join transaction group → receives group events |

### 9.6 Admin API Tests

| # | Test |
|---|------|
| A1 | Admin login → JWT with admin role |
| A2 | Dashboard endpoint → stats returned |
| A3 | List all users → paginated result |
| A4 | Update user KYC status → changed |
| A5 | Review pending KYC → approve/reject |
| A6 | List all transactions → paginated + filters |
| A7 | Cancel any transaction → Cancelled |
| A8 | Release any escrow → Released |
| A9 | View dispute details → messages + evidence |
| A10 | Resolve dispute as admin → Resolved |
| A11 | Audit log → paginated event list |
| A12 | System configuration → get/set |
| A13 | Non-admin trying admin → 403 |

### 9.7 Payment Flow Tests

| # | Test |
|---|------|
| P1 | Initialize payment → Paystack URL returned |
| P2 | Verify payment → transaction funded |
| P3 | Payment receipt → receipt generated |
| P4 | Paystack webhook → HMAC-verified |
| P5 | Virtual account assignment → DVA returned |
| P6 | Payment link creation → link generated |
| P7 | Payment link redemption → redirect to payment |
| P8 | Payment link expiry → Expired |
| P9 | Payment link cancellation → Cancelled |
| P10 | Fee preview → correct calculation |

### 9.8 Test Data

```json
{
  "buyer": { "email": "chiamaka.eze@test.com", "password": "PayGuard2024!" },
  "seller": { "email": "emeka.okonkwo@test.com", "password": "PayGuard2024!" },
  "admin": { "email": "admin@payguard.com", "password": "Admin@123" }
}
```

---

## 10. Production Deployment

> *Source: PRODUCTION_DEPLOYMENT.md*

### 10.1 Architecture

Production uses a **high-availability multi-VPS infrastructure**:

```
Internet → Cloudflare → VPS 1 (Nginx, User API, Admin API)
                           ├── VPS 2 (PostgreSQL replica, Redis replica)
                           └── VPS 3 (RabbitMQ, MinIO, monitoring)

Managed Services:
├── PostgreSQL → Supabase (IPv4 Session Pooler)
├── Redis → Upstash (TLS encrypted)
├── RabbitMQ → CloudAMQP (HA cluster)
└── Object Storage → Supabase Storage (S3-compatible)
```

### 10.2 Docker Deployment

```bash
# Build images
docker compose -f docker-compose.prod.yml build

# Deploy
docker compose -f docker-compose.prod.yml up -d

# Run migrations
docker compose exec payguard-web dotnet ef database update
```

### 10.3 Production Checklist

| Item | Status |
|------|--------|
| JWT secret (min 32 chars) | ⬜ Set in .env |
| Paystack production keys | ⬜ Set in .env |
| Supabase connection pooler | ⬜ Configured |
| Upstash Redis connection | ⬜ TLS enabled |
| CloudAMQP RabbitMQ | ⬜ HA cluster |
| Supabase Storage buckets | ⬜ Created (kyc, evidence, receipts) |
| CORS origins | ⬜ Restricted to domain |
| Rate limiting tuned | ⬜ Production values |
| SSL/TLS termination | ⬜ Nginx/Caddy |

### 10.4 Environment Variables (Production)

| Variable | Required | Description |
|----------|----------|-------------|
| `ConnectionStrings__Default` | Yes | Supabase pooler connection string |
| `ConnectionStrings__Redis` | Yes | Upstash Redis with TLS |
| `Jwt__Secret` | Yes | Min 32 chars, production value |
| `NIN_HMAC_SECRET` | Yes | Min 32 chars; stable key for deterministic NIN hashes |
| `Paystack__SecretKey` | Yes | Production Paystack key |
| `Paystack__PublicKey` | Yes | Production Paystack key |
| `RabbitMQ__Host` | Yes | CloudAMQP endpoint |
| `MinIO__Endpoint` | Yes | Supabase Storage S3 endpoint |
| `Otlp__Endpoint` | No | OpenTelemetry endpoint |

---

## 11. Operations Runbook

> *Source: operational-runbook.md*

### 11.1 Deployment Procedures

**Standard Deployment:**
```bash
git pull origin main
docker compose -f docker-compose.prod.yml build
docker compose -f docker-compose.prod.yml up -d --no-deps payguard-web payguard-admin-api
docker compose exec payguard-web dotnet ef database update
```

**Rollback:**
```bash
git checkout <previous-tag>
docker compose -f docker-compose.prod.yml build
docker compose -f docker-compose.prod.yml up -d --no-deps payguard-web payguard-admin-api
```

### 11.2 Database Backup & Restore

```bash
# Backup
docker compose exec postgres pg_dump -U payguard -d payguard > backup_$(date +%Y%m%d_%H%M%S).sql

# Restore
cat backup.sql | docker compose exec -T postgres psql -U payguard -d payguard
```

### 11.3 Monitoring & Alerting

| Check | Threshold | Action |
|-------|-----------|--------|
| PostgreSQL health | Failed 3× | Alert on-call |
| Redis ping | Failed 3× | Alert on-call |
| Error rate | >10 errors/5min | PagerDuty alert |
| P95 latency | >5s | Performance review |
| Disk usage | >80% | Scale up storage |
| Failed login attempts | >50/min | Investigate possible attack |

### 11.4 Incident Response

| Severity | Definition | Response Time |
|----------|------------|---------------|
| P1 | Core flow broken (login, payment, escrow release) | Immediate |
| P2 | Major feature broken (KYC, disputes, notifications) | Within 1 hour |
| P3 | Non-critical feature issue | Within 1 day |
| P4 | Cosmetic (typo, alignment) | Next sprint |

### 11.5 Security Incident Handling

1. **Isolate** — Suspend affected accounts via admin panel
2. **Investigate** — Check audit logs, authentication events
3. **Contain** — Rotate API keys, revoke JWT tokens
4. **Recover** — Restore from backup if needed
5. **Post-mortem** — Document root cause and preventive measures

---

## 12. Contributing Guidelines

> *Source: CONTRIBUTING.md*

### 12.1 Git Hooks

This project uses version-controlled Git hooks in `.githooks/`:

**Pre-Push Hook:** Runs `dotnet restore` → `dotnet build -p:TreatWarningsAsErrors=true` → `dotnet test`. Blocks push if any step fails.

**Commit-Msg Hook:** Validates Conventional Commits format.

Enable hooks: `git config core.hooksPath .githooks`

### 12.2 Commit Message Convention

```
<type>(<scope>): <description>
```

Types: `feat`, `fix`, `refactor`, `test`, `docs`, `chore`, `style`, `perf`, `ci`, `build`

### 12.3 Branch Naming

```
feat/story-number-description
fix/issue-description
refactor/area-description
```

### 12.4 Pull Request Process

1. Create feature branch from `main`
2. Make changes following existing conventions
3. Ensure `dotnet build` passes with 0 warnings
4. Run `dotnet test` — all tests must pass
5. Create PR against `main`
6. Ensure CI pipeline passes
7. Request review from at least one team member

### 12.5 Coding Standards

- **Nullable reference types** enabled for all projects
- **XML documentation** on all public APIs
- **FluentValidation** for all request DTOs
- **Async all the way** — no `.Result` or `.Wait()`
- **Result<T> pattern** — never throw for expected failures
- **Domain entities** use private setters with behavior methods

---

## 13. Environment Variables Reference

| Variable | Required | Default | Description |
|----------|----------|---------|-------------|
| `ConnectionStrings__Default` | ✅ Yes | localhost PG | PostgreSQL connection |
| `ConnectionStrings__Redis` | ✅ Yes | localhost Redis | Redis connection |
| `Jwt__Secret` | ✅ Yes | (min 32 chars) | JWT signing key |
| `NIN_HMAC_SECRET` | ✅ Yes | (min 32 chars) | Stable HMAC key for NIN duplicate checks |
| `Jwt__Issuer` | ✅ Yes | PayGuard | JWT issuer |
| `Jwt__Audience` | ✅ Yes | PayGuard | JWT audience |
| `Paystack__SecretKey` | ⬜ Dev | — | Paystack secret |
| `Paystack__PublicKey` | ⬜ Dev | — | Paystack public key |
| `Prembly__SecretKey` | ⬜ Dev | — | Prembly identity verification key |
| `Prembly__PublicKey` | ⬜ Dev | — | Prembly public key |
| `RabbitMQ__Host` | ⬜ Dev | localhost | RabbitMQ host |
| `RabbitMQ__Username` | ⬜ Dev | guest | RabbitMQ username |
| `RabbitMQ__Password` | ⬜ Dev | payguard_dev | RabbitMQ password |
| `MinIO__Endpoint` | ⬜ Dev | localhost:9000 | MinIO endpoint |
| `MinIO__AccessKey` | ⬜ Dev | payguard | MinIO access key |
| `MinIO__SecretKey` | ⬜ Dev | payguard_dev | MinIO secret key |
| `Firebase__CredentialsPath` | ⬜ Dev | — | FCM service account JSON path |
| `Seq__ServerUrl` | ⬜ | — | Seq log server URL |
| `Otlp__Endpoint` | ⬜ | — | OpenTelemetry OTLP endpoint |
| `ASPNETCORE_ENVIRONMENT` | ⬜ | Development | Environment name |

> **For local development**, most defaults from `.env.example` work out of the box. Only `Jwt__Secret` and `NIN_HMAC_SECRET` need custom values (at least 32 characters each).

---

## 14. Backup & Disaster Recovery

> **Script:** `scripts/backup.sh` — Comprehensive backup automation for the entire infrastructure.
> **See also:** `docs/RUNBOOK.md` §11 (Operations Runbook)

### 14.1 Infrastructure Overview

| Component | Production (Cloud) | Data Criticality | Backup Strategy |
|---|---|---|---|
| PostgreSQL | Supabase Session Pooler | **Critical** — all users, escrows, transactions | pg_dump (daily) + PITR (continuous) |
| Redis (Upstash) | Upstash (TLS) | **Low** — transient sessions, rate limits | Not backed up (recreated on demand) |
| RabbitMQ (CloudAMQP) | CloudAMQP HA | **Medium** — message queues | Definitions export (weekly) |
| Object Storage | Supabase Storage (S3) | **High** — KYC docs, dispute evidence | Cross-region sync (daily) |
| immudb | — (local Docker) | **High** — immutable audit trail | Data snapshot (daily) |
| Application Code | Git + Docker | **Medium** — API binaries | Git tags + Docker images |

### 14.2 PostgreSQL Backup

**Auto-backup (cron):**

```bash
# Daily at 2:00 AM UTC
0 2 * * * /opt/payguard/scripts/backup.sh postgres >> /var/log/payguard-backup.log 2>&1
```

**Manual backup:**
```bash
./scripts/backup.sh postgres
```

**Supabase Point-in-Time Recovery (PITR):**
- Enabled via Supabase dashboard → Database → Backup
- Continuous WAL archiving with 7-day PITR window (free/pro tier)
- Allows rollback to any point within the retention window

**Dump file:**
- Format: Custom (`pg_dump --format=custom`) with compression level 9
- Location: `/backups/payguard/postgres/payguard_YYYYMMDD_HHMMSS.dump`
- Retention: 7 daily → 4 weekly → 3 monthly

### 14.3 Config Exports (RabbitMQ + Environment)

```bash
# Weekly at 3:00 AM Sunday
0 3 * * 0 /opt/payguard/scripts/backup.sh config >> /var/log/payguard-backup.log 2>&1
```

Exports:
1. **RabbitMQ definitions** — queues, exchanges, bindings (JSON via Management API)
2. **Config snapshot** — `.env` (sanitized), Git commit hash, Docker compose services

### 14.4 Object Storage Backup

**Supabase Storage:**
- Built-in redundancy (multi-AZ within region)
- For cross-region disaster recovery, enable bucket replication:
```bash
aws s3 sync s3://payguard-kyc/ s3://payguard-backups-kyc/
aws s3 sync s3://payguard-evidence/ s3://payguard-backups-evidence/
```

**Local MinIO (development):**
```bash
./scripts/backup.sh storage
```

### 14.5 immudb Backup (Immutable Audit Log)

```bash
./scripts/backup.sh immudb
```

immudb is **append-only** — data cannot be modified once written. Backup is primarily for off-site archival and forensic recovery. The integrity of immudb data can be cryptographically verified on restore.

### 14.6 Off-Site Storage

For production, configure an S3-compatible bucket for off-site backup storage:

> ⚠️ **Critical: Back up your `.env` file** — The `.env` file contains all production secrets
> (database passwords, JWT keys, API keys). Store it in a **password manager** (Bitwarden,
> 1Password) or encrypt it with GPG:
> ```bash
> gpg --symmetric --cipher-algo AES256 .env
> # Store the encrypted .env.gpg file with your off-site backups
> ```
> Without `.env`, you cannot restore the application on a new VPS even with valid database
> backups — the connection strings and JWT secrets will be missing.

| Variable | Description|
|---|---|
| `S3_BUCKET` | Target bucket URL (e.g., `s3://payguard-backups`)|
| `S3_ENDPOINT` | S3-compatible endpoint (e.g., Supabase Storage S3 endpoint)|
| `S3_ACCESS_KEY` | Access key with write permissions|
| `S3_SECRET_KEY` | Secret key|

Upload all backups with:
```bash
./scripts/backup.sh all-upload
```

### 14.7 Recovery Procedures

| Scenario | Recovery Steps | RTO |
|---|---|---|
| Single DB corruption | Supabase PITR (dashboard) → roll back to before corruption | 15 min |
| Accidental data deletion | PITR to 1 minute before deletion event | 30 min |
| Full VPS failure | Spin up new VPS → `git clone` → `.env` → `docker compose up -d` → Supabase handles data | 2 hours |
| Region failure | Restore from latest off-site pg_dump → Supabase alternative region | 4-6 hours |
| immudb audit query | immudb data is immutable + verifiable — no restore needed for reads | Instant |

**PostgreSQL restore (interactive):**
```bash
./scripts/backup.sh restore
# Select 'PostgreSQL' → choose a backup file → type 'RESTORE' to confirm
```

**Manual restore:**
```bash
pg_restore --no-owner --no-acl --clean --if-exists \
  -h "$SUPABASE_HOST" -U "$SUPABASE_USER" -d "$SUPABASE_DB" \
  /backups/payguard/postgres/payguard_latest.dump
```

### 14.8 Verification & Monitoring

**Verify latest backup integrity:**
```bash
./scripts/backup.sh verify
```

**Recommended monitoring alerts:**

| Check | Threshold | Action |
|---|---|---|
| Last pg_dump timestamp | > 28 hours old | Check cron + disk space |
| Dump file size | < 50% of 7-day average | Investigate corruption |
| S3 upload exit code | Non-zero | Check S3 credentials |
| Disk usage on backup volume | > 80% | Extend volume or prune old backups |

### 14.9 Cron Setup (One-Liner)

```bash
# Install cron job for daily backups
(crontab -l 2>/dev/null; echo "# PayGuard backups"; \
 echo "0 2 * * * /opt/payguard/scripts/backup.sh all-upload >> /var/log/payguard-backup.log 2>&1"; \
 echo "0 3 * * 0 /opt/payguard/scripts/backup.sh config >> /var/log/payguard-backup.log 2>&1") | crontab -
```

---

> **Document Version:** 2.0
> **Last Updated:** August 7, 2026 — validation refreshed; see `PROJECT_HEALTH_AUDIT.md`.
> **See Also:** `PAYGARD_COMPLETE_REFERENCE.md` | `docs/RUNBOOK.md` §11 | `scripts/backup.sh`
