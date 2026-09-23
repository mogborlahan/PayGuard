# PayGuard

<p align="center">
  <img src="PayGuard_Logo.svg" alt="PayGuard logo — lowercase pg in Gibed on a gold circle" width="140">
</p>

**Transaction Protection Platform for Nigerian Online Commerce**

PayGuard enables individuals and businesses to buy and sell online with confidence. Funds are held in escrow and only released when both parties confirm satisfaction — *"Pay First Without Risk."*

> **Current Status (September 22, 2026):** The full .NET test matrix passes locally (1,664 passed, 11 skipped, 0 failed) and the solution builds clean with warnings-as-errors. Mobile TypeScript, ESLint and Jest pass (209 passed, 2 skipped; 0 lint errors), and every e2e harness provisions and cleans up its own accounts against a live stack — including `payment-link-e2e`, which now passes on a database built from nothing. The contract between clients, docs and routes is CI-gated twice over: the `endpoint-smoke-e2e` job runs the endpoint smoke runner against a booted API and verifies the committed OpenAPI file still covers everything that API serves, and a services-free `api-path-contract` job checks every client path against the controller route output. The clients are gated too — `mobile-client` (typecheck, lint, 33 Jest suites) and `admin-web-build` (typecheck + production build) — neither of which existed before, so the mobile app and admin SPA were uncompiled and untested by CI. Deploy depends on the smoke job. **CI was red on every push until September 22**, and not for a subtle reason: an unquoted postgres `--health-cmd` failed container initialization for all four backend jobs in ~12s (so no backend test or E2E job had ever actually run), the mobile submodule is a separate private repository that the workflow token cannot clone, and the Asterisk entrypoint was committed without its exec bit. All three are fixed and locally reproduced; `MOBILE_SUBMODULE_TOKEN` (read access to `PayGuard-NG/PayGuard-Mobile`) is required as a repository secret for the two client jobs. The full `docker compose up --build` stack runs and is verified healthy — `payguard-web` (:5001), `payguard-admin-api` (:5002), `payguard-audit-worker`, `payguard-asterisk`, and the shared dependency containers (`postgres`, `redis`, `rabbitmq`, `minio`, `immudb`/`immuguard`, `mailpit`, `adminer`). The earlier audit-worker and adminer crash-loops are fixed. Third-party staging flows (Paystack, Prembly, real telephony) remain deployment-dependent.

---

## Table of Contents

1. [Architecture](#architecture)
2. [Technology Stack](#technology-stack)
3. [Project Structure](#project-structure)
4. [Prerequisites](#prerequisites)
5. [Quick Start (Local Development)](#quick-start-local-development)
6. [Production Deployment](#production-deployment)
7. [Configuration](#configuration)
8. [API Documentation](#api-documentation)
9. [Testing](#testing)
10. [Contributing](#contributing)
11. [License](#license)

---

## Architecture

PayGuard is a **modular monolith** — a single .NET application with clearly separated modules, each following Clean Architecture:

```
Domain → Application (Interfaces) → Infrastructure (Implementations)
```

### Module Dependency Graph

```
                    ┌──────────────┐
                    │  PayGuard.Web │  (ASP.NET Core Host)
                    └──────┬───────┘
          ┌────────────────┼────────────────┐
          ▼                ▼                ▼
   ┌──────────┐    ┌────────────┐    ┌──────────────┐
   │ Identity │    │   Escrow   │    │   Payments   │
   │  Module  │    │  Module    │    │   Module     │
   └──────────┘    └────────────┘    └──────────────┘
                        │                 │
                        ▼                 ▼
   ┌──────────┐    ┌────────────┐    ┌──────────────┐
   │    KYC   │    │    Dispute    │
   │  Module  │    │  Module    │    │   Module     │
   └──────────┘    └────────────┘    └──────────────┘
   ┌──────────┐    ┌────────────┐    ┌──────────────┐
   │  Admin   │    │Notifications│   │   Shared     │
   │  Module  │    │  Module    │    │   (Kernel)   │
   └──────────┘    └────────────┘    └──────────────┘
   ┌──────────┐    ┌────────────┐
   │  F# Escrow│   │  F# Fraud  │
   │  Engine  │    │  Detection │
   └──────────┘    └────────────┘
```

### Infrastructure Diagram

```
┌──────────────┐    ┌──────────────┐    ┌──────────────┐    ┌──────────────┐
│  PostgreSQL   │    │    Redis      │    │   RabbitMQ    │    │    MinIO     │
│   (Ledger)    │    │  (Cache/Sess) │    │  (Event Bus)  │    │  (Documents) │
│   Port 5432   │    │   Port 6379   │    │   Port 5672   │    │   Port 9000  │
└──────────────┘    └──────────────┘    └──────┬───────┘    └──────────────┘
                                               │
┌──────────────────────────────────────────────┘
│
┌────────────────────────────────────────────────────────────────────────────────────┐
│                      PayGuard User API (Port 5001)                                    │
│  ┌────────┐ ┌────────┐ ┌────────┐ ┌────────┐ ┌────────┐ ┌────────┐ ┌───────────┐  │
│  └────────┘ └────────┘ └────────┘ └────────┘ └────────┘ └────────┘ └───────────┘  │
│  ┌────────┐ ┌────────────────┐ ┌──────────────────────┐ ┌──────────────────────┐  │
│  │ Admin  │ │ SignalR Hubs   │ │ F# Escrow + Fraud    │ │  React Native Mobile │  │
│  └────────┘ └────────────────┘ └──────────────────────┘ └──────────────────────┘  │
└────────────────────────────────────────────────────────────────────────────────────┘
```

### Admin SPA Features

The Admin Portal (`http://localhost:5002`) provides comprehensive platform management:

- **Dashboard** — Real-time metrics, SLA compliance, transaction trends (Chart.js), degraded dependencies view
- **User Management** — App Users, Teams (admin members), disable/enable/delete, KYC review, trust score, role management
- **Transactions & Escrow** — Full transaction lifecycle oversight, royalty split management, cancellation, refunds
- **KYC Reviews** — Document approval/rejection workflow with status tracking
- **Disputes** — Pending disputes, escalation, resolution, dismissal with severity tracking
- **Payments** — Payment list, details, virtual accounts, payment link analytics
- **KYB Threshold** — Sellers exceeding ₦20M monthly volume without KYB completion
- **Maker-Checker Approvals** — Two-person approval for sensitive/critical config changes; the queue shows the config key and proposed value, and approving **applies** the change and reports what was applied
- **Escrow Rules** — Override toggle for state transitions
- **System Configuration** — Tiered config (Standard/Sensitive/Critical) with versioning, history, rollback
- **Adapter Management** — Runtime-switchable payment/identity/IVR providers with health monitoring
- **Lockdown Mode** — Freeze specific platform aspects (registration, transactions, releases, disputes) or everything (`lockdown.global`) during incidents; enforced by `LockdownMiddleware` on writes and published to client apps via `GET /api/v1/system/lockdown`
- **Mock Mode** — E2E escrow flow simulation with configurable buyer/seller/amount/rider
- **Break-Glass Access** — Emergency override for lockdown bypass with time-limited sessions, drill mode, auto-expiry
- **Error Events** — Cross-system error monitoring with Chart.js trends, severity filtering, and acknowledgment workflow
- **Audit Logs** — Consolidated audit trail across admin + user actions with actor types
- **Teams** — Admin team member management with role badges, last login tracking

### Key Design Decisions

| Decision | Choice | Rationale |
|----------|--------|-----------|
| Architecture | Modular Monolith | Faster development, simpler deployment, eventual extractability |
| State Machine | F# (Discriminated Unions) | Type-safe state transitions; impossible to represent invalid states |
| Event Bus | RabbitMQ | Mature, widely adopted; dead-letter queues for failed message retries |
| Object Storage | MinIO (S3-compatible) | Prevents PostgreSQL bloat for KYC/dispute files; self-hosted or Supabase Storage |
| Payments | Paystack | Leading Nigerian payment gateway; supports cards, bank transfers, USSD, DVA |
| Auth | ASP.NET Core Identity + JWT | Built-in Identity integration; Redis-backed refresh tokens + blacklist |
| Frontend | React Native (PayGuard.Mobile) | Cross-platform (Android, iOS); shared TypeScript types via PayGuard.Shared DTOs |
| ORM | Entity Framework Core 10 | Mature, well-integrated with ASP.NET Core; migrations for 8 PostgreSQL schemas |

---

## Technology Stack

| Layer | Technology | Version |
|-------|-----------|---------|
| Runtime | .NET (ASP.NET Core) | 10.0 |
| Domain Logic (state machine) | F# | 10.0 |
| ORM | Entity Framework Core | 10.0.8 |
| Database | PostgreSQL (via Docker) | 16-alpine |
| Cache & Sessions | Redis (via Docker) | 7-alpine |
| Message Broker | RabbitMQ (via Docker) | 3-management-alpine |
| Object Storage | MinIO (via Docker) | latest |
| Auth | ASP.NET Core Identity + JWT Bearer | 10.0.8 |
| Real-time | SignalR | Built-in |
| Payments | Paystack | API v1 |
| Logging | Serilog | 10.0.0 |
| Monitoring | OpenTelemetry | 1.x |
| Validation | FluentValidation | 11.3.1 |
| Mobile App | React Native (TypeScript) | 0.86.x |
| API Docs | Swashbuckle (Swagger) | 10.2.0 |

---

## Project Structure

```
PayGuard/
├── src/
│   ├── PayGuard.Web/                   # ASP.NET Core host (entry point)
│   │   ├── Controllers/                # 13 API controllers
│   │   │   ├── AuthController.cs       # Register, login, refresh, profile, OTP, password reset
│   │   │   ├── TransactionsController.cs  # Escrow CRUD + lifecycle
│   │   │   ├── PaymentsController.cs   # Initialize, verify, receipt, virtual accounts
│   │   │   ├── PaymentLinksController.cs  # Payment links CRUD + landing page
│   │   │   ├── KYCController.cs        # Document submission, status, review
│   │   │   ├── DisputeController.cs    # Dispute lifecycle + messages + evidence
│   │   │   ├── NotificationsController.cs  # List, mark read, preferences, devices
│   │   │   ├── AdminController.cs      # Dashboard, users, transactions, KYC, disputes, config
│   │   │   ├── HealthController.cs     # Lightweight health check
│   │   │   └── PaystackWebhookController.cs  # HMAC-verified webhook handler
│   │   ├── Middleware/                 # Exception, audit, security, admin restriction, VPN detection
│   │   ├── Hubs/                       # SignalR TransactionHub
│   │   ├── Models/                     # View models for Razor pages
│   │   ├── Views/                      # Razor views (landing page, error, dashboard)
│   │   ├── Validators/                 # 20 FluentValidation validators
│   │   └── Infrastructure/             # Redis services, step-up auth
│   │
│   ├── PayGuard.Shared/               # Shared kernel (enums, value objects, Result<T>, DTOs)
│   ├── PayGuard.Identity/             # Authentication, user management, JWT, OTP
│   ├── PayGuard.Escrow/               # Escrow transaction orchestration
│   ├── PayGuard.Payments/             # Paystack payment integration, payment links
│   ├── PayGuard.KYC/                  # Identity verification document management
│   ├── PayGuard.Dispute/              # Dispute resolution management
│   ├── PayGuard.Notifications/        # Notification storage and delivery
│   ├── PayGuard.Admin/                # Admin dashboard, audit logs, system config│   ├── PayGuard.Mobile/               # React Native cross-platform mobile app
│   └── FSharp/
│       ├── PayGuard.EscrowEngine/     # F# escrow state machine (10 states, 8 transitions)
│       └── PayGuard.Fraud/            # F# fraud detection scoring engine
│
├── tests/
│   ├── PayGuard.Shared.Tests/         # 45 tests — value objects, enums
│   ├── PayGuard.EscrowEngine.Tests/   # 21 tests — F# state machine + property-based
│   ├── PayGuard.Escrow.Tests/         # 43 tests — escrow lifecycle, fraud, notifications
│   ├── PayGuard.Identity.Tests/       # 15 tests — auth, OTP, password reset
│   ├── PayGuard.Dispute.Tests/        # 47 tests — dispute lifecycle + auto-escalation
│   ├── PayGuard.Payments.Tests/       # 89 tests — payment links, virtual accounts, webhooks
│   └── PayGuard.Web.Tests/            # 248 tests — controller integration + unit tests
│
├── docs/                                  # All documentation — see docs/README.md for the index
│   ├── adr/                               # Architecture Decision Records
│   ├── api/                               # PAYGARD_COMPLETE_REFERENCE, SPECIFICATIONS, swagger, Postman
│   ├── operations/                        # SETUP_AND_OPS, master reference, health audit, error triage
│   ├── security/                          # Security audits, pen-test framework, incident/production ops
│   ├── escrow-hardening/                  # EscrowID hardening spec + living roadmap
│   ├── ui/                                # Web/mobile/admin UI audits & trackers
│   ├── architecture/                      # SYSTEM_AS_BUILT, project documentation
│   ├── history/                           # Session/chat logs, archived material (incl. archived MAUI)
│   ├── BRD/                               # Business Requirement Documents
│   └── sql/                               # Database migration scripts
│
├── scripts/
│   ├── seed-data.sql                  # Demo/seed data
│   ├── e2e-smoke-test.js              # K6 end-to-end smoke tests
│   ├── e2e-mobile-flow-test.js        # K6 mobile-flow smoke tests
│   ├── e2e-payment-link-flow-test.js    # Node E2E: verify → cancel → redeem → fund
│   ├── e2e-smoke-test.sh                # Live route-contract smoke runner (CI gate)
│   ├── check-api-path-contract.mjs      # Client paths vs controller routes (no host needed)
│   ├── generate-api-spec.mjs            # Rebuild docs/api/swagger-spec.json from BOTH apps
│   └── load-test.js                   # K6 load/performance tests
│
├── PayGuard.slnx                      # Monolithic solution (everything)
├── PayGuard.User.slnx                 # User API + shared modules + user tests
├── PayGuard.Admin.slnx                # Admin API + shared modules + admin tests
├── docker-compose.yml                 # Unified stack (dev + integration testing)
├── docker-compose.prod.yml            # Production infrastructure
├── Dockerfile                         # Multi-stage build for production (User API)
├── Dockerfile.admin                   # Multi-stage build for Admin API
├── .env.example                       # Environment variable template
├── PAYGUARD_REPORT.html               # Coverage report
└── README.md                          # This file
```

---

## Prerequisites

- [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (or later)
- [Docker Desktop](https://www.docker.com/products/docker-desktop/) (for PostgreSQL, Redis, RabbitMQ, MinIO)
- [Git](https://git-scm.com/)
- (Optional) [Paystack test keys](https://paystack.com/) for payment integration
- (Optional) [MinIO Client (mc)](https://min.io/docs/minio/linux/reference/minio-mc.html) for S3 operations

---

## Solution Files

The project provides **three solution files** for different development scenarios:

| Solution | Contents | Best For |
|----------|----------|----------|
| `PayGuard.slnx` | Everything (User API + Admin API + Mobile + F# + all tests) | Full-stack development, running both APIs locally |
| `PayGuard.User.slnx` | User API (`PayGuard.Web`) + all shared modules + user tests | User API development only; lighter, faster build |
| `PayGuard.Admin.slnx` | Admin API (`PayGuard.AdminApi` + `PayGuard.Admin`) + all shared modules + admin tests | Admin API development only; lighter, faster build |

> **Note:** The React Native mobile app (`src/PayGuard.Mobile/`) is not part of any .NET solution — it's a standalone TypeScript project. See [`src/PayGuard.Mobile/README.md`](src/PayGuard.Mobile/README.md) for setup instructions. To work on both the backend and mobile app, open the appropriate `.slnx` file in one IDE and the `src/PayGuard.Mobile/` folder in another.

**How to choose:**
- Working on user-facing features (escrows, payments)? → Open `PayGuard.User.slnx`
- Working on admin dashboard, audit, or user management? → Open `PayGuard.Admin.slnx`
- Working on everything (API + mobile + F#)? → Open `PayGuard.slnx`
- Working on the mobile app? → Open `src/PayGuard.Mobile/` separately

---

## Quick Start (Local Development)

> **🚀 For the full setup and operations guide, see [`docs/operations/PAYGARD_SETUP_AND_OPS.md`](docs/operations/PAYGARD_SETUP_AND_OPS.md)**

### 1. Clone & Setup Environment

```bash
git clone <repository-url>
cd PayGuard

# Copy environment template
# On Windows:
copy .env.example .env
# On Linux/Mac:
# cp .env.example .env
```

### 2. Start Infrastructure (Docker)

```bash
docker compose up -d
```

This starts the full project stack:
- **PostgreSQL 16** on port `5432` (`payguard` / `payguard_dev`)
- **Redis 7** on port `6379` (password: `payguard_dev`)
- **RabbitMQ** on port `5672` (AMQP) + `15672` (Management UI)
- **MinIO** on port `9000` (S3 API) + `9001` (Console)
- **immudb** on port `3322` (immutable audit store) + web console on `8082` (with `immuguard` sidecar monitoring)
- **Mailpit** on port `8025` (captured email UI) + `1025` (SMTP)
- **Asterisk** on port `5060` (SIP) — telephony lab for OTP calls / IVR
- **Adminer** on port `8888` (browser-based PostgreSQL admin)
- **payguard-web** (User API) on port `5001` (`5105` in-container, Dev Tunnel target)
- **payguard-admin-api** (Admin API) on port `5002`
- **payguard-audit-worker** — durable immutable-audit outbox poller (`FOR UPDATE SKIP LOCKED`, ≤50 rows/batch) that writes to immudb and maintains an `admin.immutable_audit_worker_heartbeat` row

Verify all services are healthy:

```bash
docker compose ps
```

All services should show `healthy` status (the audit worker and adminer report `Up`).

> **Build from source the first time:** `docker compose build` (or `docker compose up --build`) compiles the API images with SDK `mcr.microsoft.com/dotnet/sdk:10.0`. On Windows/WSL2, image pulls can fail with `no such host` for a DNS/IPv6 reason — see §8.2 of [`docs/operations/PAYGARD_SETUP_AND_OPS.md`](docs/operations/PAYGARD_SETUP_AND_OPS.md).

### 3. Apply Database Migrations

```bash
dotnet ef database update --project src/PayGuard.Web
```

This creates all 8 PostgreSQL schemas with EF Core migrations.

> **Startup migrations are off by default in production.** The APIs only migrate when `Database__ApplyMigrationsOnStartup=true` (set for the local Compose `payguard-audit-worker`, which owns the admin-schema migrations). Production runs a one-shot migration job instead — see `scripts/apply-migrations.sh` and §7 of [`docs/operations/PAYGARD_SETUP_AND_OPS.md`](docs/operations/PAYGARD_SETUP_AND_OPS.md).
>
> The `AdminDbContext` migration chain is: `InitialCreate` → `AddConfigGovernance` → `AddImmutableAuditOutbox` → `AddImmutableAuditWorkerHeartbeat` → `AddP2AdminSchema` (admin audit/hash-chaining/break-glass/error-events schema alignment).

### 4. Build & Run

```bash
# Restore dependencies (pick your solution)
dotnet restore PayGuard.User.slnx    # For user API only
dotnet restore PayGuard.Admin.slnx   # For admin API only
dotnet restore PayGuard.slnx         # For everything

# Build your chosen solution
dotnet build PayGuard.User.slnx

# Run the User API
dotnet run --project src/PayGuard.Web

# Run the Admin API (in a separate terminal)
dotnet run --project src/PayGuard.AdminApi
```

The User API starts on `http://localhost:5001`.
The Admin API starts on `http://localhost:5002`.

### 5. Verify

Open your browser and navigate to:

- **Swagger UI:** [http://localhost:5001/swagger](http://localhost:5001/swagger)
- **Health Check:** [http://localhost:5001/api/health](http://localhost:5001/api/health)
- **Admin Health:** [http://localhost:5002/api/health/ready](http://localhost:5002/api/health/ready)
- **Readiness:** [http://localhost:5001/api/health/ready](http://localhost:5001/api/health/ready)
- **RabbitMQ Dashboard:** [http://localhost:15672](http://localhost:15672) (credentials: `payguard` / `payguard_dev`)
- **MinIO Console:** [http://localhost:9001](http://localhost:9001) (credentials: `payguard` / `payguard_dev`)
- **Adminer:** [http://localhost:8888](http://localhost:8888) (PostgreSQL · server `postgres` · `payguard` / `payguard_dev`)
- **Mailpit:** [http://localhost:8025](http://localhost:8025) (captured OTP/email) — SMTP on `1025`
- **immudb console:** [http://localhost:8082](http://localhost:8082) (immutable audit store web UI)

### 6. Run Tests

```bash
# Run tests for a specific solution
dotnet test PayGuard.User.slnx       # User API + shared tests
dotnet test PayGuard.Admin.slnx      # Admin API + shared tests

# Run specific test project
dotnet test tests/PayGuard.Web.Tests
dotnet test tests/PayGuard.AdminApi.Tests
dotnet test tests/PayGuard.SignalR.Tests

# Run with code coverage
dotnet test --collect:"XPlat Code Coverage"
```

### 7. Seed Demo Data

```bash
psql -h localhost -U payguard -d payguard -f scripts/seed-data.sql
```

---

## Production Deployment

See [`docs/operations/PAYGARD_SETUP_AND_OPS.md`](docs/operations/PAYGARD_SETUP_AND_OPS.md) for production setup with high-availability multi-VPS infrastructure and complete operations runbook.

---

## Configuration

### Environment Variables

Copy `.env.example` to `.env` and fill in your values. Key configuration:

| Variable | Description | Default |
|----------|-------------|---------|
| `CONNECTIONSTRINGS__DEFAULT` | PostgreSQL connection string | `Host=localhost;Port=5432;Database=payguard;Username=payguard;Password=payguard_dev` |
| `CONNECTIONSTRINGS__REDIS` | Redis connection string | `localhost:6379,password=payguard_dev` |
| `JWT__SECRET` | JWT signing key (min 32 chars) | `your-super-secret-key-at-least-32-characters-long` |
| `PAYSTACK__SECRETKEY` | Paystack secret key (starts with `sk_`) | *Required for payments* |
| `PAYSTACK__PUBLICKEY` | Paystack public key (starts with `pk_`) | *Required for payments* |

### appsettings.json

The `appsettings.json` file in `src/PayGuard.Web/` contains all config sections:

- **ConnectionStrings** — PostgreSQL, Redis, RabbitMQ
- **Jwt** — Secret, issuer, audience, expiry times
- **Paystack** — API keys
- **Cors** — Allowed origins (production restriction)
- **RabbitMQ** — Broker connection details
- **MinIO** — Object storage credentials and bucket names
- **EmailProvider** — SendGrid/SES/Mailgun (for production OTP)
- **SmsProvider** — Termii/Twilio (for production SMS)
- **Firebase** — Push notification keys
- **AdminAccess** — Allowed networks for admin portal
- **Serilog** — Logging configuration

---

## API Documentation

Complete API documentation is available in [`docs/api/PAYGARD_COMPLETE_REFERENCE.md`](docs/api/PAYGARD_COMPLETE_REFERENCE.md).

### Endpoints Overview

| Module | Base Path | Endpoints | Auth |
|--------|-----------|-----------|------|
| Auth | `/api/v1/auth` | 20 (registration steps, login, refresh, revoke, verify-email, verify-phone, forgot-password, reset-password, send-voice-otp, step-up initiate/verify, logout-all, switch-role, sessions, change-password, profile) | None / JWT |
| Transactions | `/api/v1/escrow` | 10 (CRUD, fund, deliver, confirm, release, cancel, dispute, auto-release, events) | JWT |
| Payments | `/api/v1/payments` | 7 (initialize, verify, get, receipt, virtual-account assign/get/deactivate) | JWT |
| Payment Links | `/api/v1/payment-links` | 9 (create, get, redeem, list, analytics, fee-preview, cancel, extend, dashboard) | JWT / None |
| KYC | `/api/v1/kyc` | 7 (submit, list, status, resubmit, review, pending, documents) | JWT / Admin |
| Disputes | `/api/v1/dispute` | 12 (open, list, get, evidence, messages, resolve, dismiss, pending, by-transaction) | JWT / Admin |
| Notifications | `/api/v1/notifications` | 5 (list, unread-count, mark-read, preferences get/set, digest) | JWT |
| Admin | `/api/v1/admin` | 33+ (dashboard, users, transactions, KYC, disputes, payments, config, approvals, notifications, role catalogue at `meta/roles`) | Admin |
| System | `/api/v1/system` | 1 (lockdown status — authoritative state polled by clients) | None |
| Health | `/api/health` | 2 (basic, ready checks) | None |
| Webhook | `/api/v1/payments/webhook` | 1 (Paystack webhook) | HMAC-SHA256 |

### Hosted Pages

| Page | Path | Purpose |
|------|------|---------|
| Escrow Landing | `/pay/{token}` | Buyer-facing payment link view (TrustPay design) |
| Seller Dashboard | `/seller/payment-links` | Payment link management with analytics |
| Swagger UI | `/swagger` | Interactive API documentation (dev only) |

### SignalR Hubs

| Hub | Path | Purpose |
|-----|------|---------|
| Transaction | `/hubs/transaction` | Real-time transaction status updates |
| Notification | `/hubs/notification` | Real-time notification delivery |
| Admin | `/hubs/admin` | Real-time admin alerts |

### Rate Limiting

| Policy | Limit | Applied To |
|--------|-------|------------|
| Global | 200 requests/minute | All authenticated endpoints |
| Auth | 10 requests/minute | `/api/v1/auth/*` |
| AuthRegister | 3 requests/minute | `/api/v1/auth/register` |
| AuthLogin | 5 requests/minute | `/api/v1/auth/login` |
| AuthForgotPassword | 3 requests/minute | `/api/v1/auth/forgot-password` |
| AuthResetPassword | 3 requests/minute | `/api/v1/auth/reset-password` |
| Admin | 300 requests/minute | `/api/v1/admin/*` |
| PayLink | 20 requests/minute | Payment link creation + redemption |
| Webhook | 60 requests/minute | Paystack webhook handler |

---

## Database Schema

8 PostgreSQL schemas managed via EF Core migrations:

| Schema | Tables | Module |
|--------|--------|--------|
| `identity` | AspNetUsers, AspNetRoles, AspNetUserRoles, AspNetRoleClaims, AspNetUserClaims, AspNetUserLogins, AspNetUserTokens | PayGuard.Identity |
| `escrow` | transactions, transaction_events | PayGuard.Escrow |
| `payments` | payments, payment_links, virtual_accounts | PayGuard.Payments |
| `kyc` | kyc_documents | PayGuard.KYC |
| `dispute` | disputes, dispute_evidence, dispute_messages | PayGuard.Dispute |
| `notifications` | notifications, notification_preferences, device_tokens, notification_digest_items, notification_digest_groups | PayGuard.Notifications |
| `admin` | audit_logs, system_configurations, break_glass_access, error_events, system_configuration_history, approval_requests | PayGuard.Admin |

---

## Mobile App (React Native)

The PayGuard mobile app lives in [`src/PayGuard.Mobile/`](src/PayGuard.Mobile/) — a standalone React Native TypeScript project.

> **📱 Full Development Environment Setup:** See [`docs/operations/PAYGARD_SETUP_AND_OPS.md`](docs/operations/PAYGARD_SETUP_AND_OPS.md) for step-by-step instructions covering Java 17+ JDK, Android SDK, iOS setup, font assets, APK builds, and troubleshooting.

### Quick Start

```bash
# Navigate to the mobile app
cd src/PayGuard.Mobile

# Install dependencies
npm install

# Start Expo/Metro
npx expo start

# Run the Android development build
npm run android

# Open the Expo development server for iOS/Expo Go
npx expo start --ios
```

### Architecture

The mobile app is a **separate, standalone project** from the .NET backend solutions. It communicates with the User API (`PayGuard.Web` on port 5001) via REST and SignalR.

| Layer | Technology |
|-------|-----------|
| Framework | React Native 0.86.x |
| Language | TypeScript |
| Navigation | `@react-navigation/native` (bottom tabs + stack) |
| State Management | React Context (Auth, Theme, Toast, SignalR) |
| HTTP Client | Axios with JWT interceptor + auto-refresh |
| Real-time | `@microsoft/signalr` (Transaction + Notification hubs) |
| Storage | `@react-native-async-storage/async-storage` |
| Network Status | `@react-native-community/netinfo` |

### Directory Structure

```
src/PayGuard.Mobile/
├── App.tsx                          # Root component (providers + navigation)
├── src/
│   ├── api/                         # API clients (auth, escrow, kyc, etc.)
│   ├── components/                  # Shared components (StatusBadge, ConnectivityBanner, etc.)
│   ├── context/                     # React Contexts (Auth, Theme, Toast, SignalR)
│   ├── hooks/                       # Custom hooks (useConnectivity, useToast)
│   ├── navigation/                  # React Navigation setup (RootNavigator, AuthStack, MainTabs)
│   ├── screens/                     # Screen components (auth, home, transactions, etc.)
│   ├── services/                    # Service layer (SignalR, storage)
│   ├── theme/                       # Design tokens (colors, spacing, typography)
│   ├── types/                       # TypeScript types and interfaces
│   └── utils/                       # Utility functions (storage, formatting)
├── __tests__/                       # Jest unit tests
├── android/                         # Android native project files
├── ios/                             # iOS native project files
├── package.json
├── tsconfig.json
└── metro.config.js
```

### Key Features

- **16 screens** — Full feature parity with original MAUI app
- **Dark/light theme** toggle with persisted preference
- **SignalR real-time** — Live transaction status + notification updates
- **Auth guard** — Admin users blocked with redirect to admin portal
- **Offline banner** — Auto-monitoring connectivity state
- **Lockdown banner** — Raised by a lockdown 503, then confirmed against `GET /api/v1/system/lockdown` (on mount, every 60s, and on foreground) so it clears by itself once the lockdown is lifted
- **Self-healing API discovery** — The configured API URL is probed before use, with LAN re-discovery and a pinned server address under Settings → Connection. Release builds cannot be repointed freely: they offer a picker over the addresses baked in via `EXPO_PUBLIC_ALT_SERVERS` (validated again on every read), and a free-text address only in dev builds (`SERVER_OVERRIDE_ENABLED` = `__DEV__` or an explicit `EXPO_PUBLIC_ALLOW_SERVER_OVERRIDE=true`)
- **Toast notifications** — 4 types (success/error/warning/info) with auto-dismiss
- **TypeScript** — Strict mode, 0 compilation errors

### Running with Backend

1. Start infrastructure: `docker compose up -d`
2. Start User API: `dotnet run --project src/PayGuard.Web`
3. Start mobile app: `npx expo start` + `npm run android`

The mobile app uses `EXPO_PUBLIC_API_BASE_URL` when set. For local Android emulators the default is `http://10.0.2.2:5001`; use the current HTTPS Dev Tunnel or staging URL for physical devices and remote testing.

### Testing

```bash
cd src/PayGuard.Mobile
npm run typecheck
npm test -- --runInBand
npm run lint
```

Latest audit result: TypeScript passes; Jest has 100 passed and 2 skipped tests. See [`docs/operations/PROJECT_HEALTH_AUDIT.md`](docs/operations/PROJECT_HEALTH_AUDIT.md) for deployment-dependent checks.

The test suite covers: AuthContext (admin blocking, login/register flows, session restore), ToastContext (toast display/dismiss/timing), SignalRService (hub connections, events, reconnect), and App-level integration tests.

---

## Testing

### Test Suite Overview

| Test Project | Tests | What It Covers |
|-------------|-------|----------------|
| PayGuard.Shared.Tests | **77** | Value objects (Money, Email, PhoneNumber), enums, auth-request validation (password floor, deviceId bound) |
| PayGuard.EscrowEngine.Tests | **27** | F# state machine: standard tests + property-based (FsCheck) |
| PayGuard.Escrow.Tests | **212** | EscrowService lifecycle, fraud detection, event bus, reconciliation, notifications |
| PayGuard.Identity.Tests | **256** | AuthService: register, login, refresh, OTP, password reset, voice OTP, sessions, password-policy alignment |
| PayGuard.Dispute.Tests | **121** | Dispute lifecycle, evidence, messages, auto-escalation, resolution approvals |
| PayGuard.Payments.Tests | **164** | Payment links (CRUD, expiry, analytics, fee preview, contract fields), virtual accounts, webhooks, receipts |
| PayGuard.Web.Tests | **440** (+1 skipped) | Controller integration tests, repository tests, reconciliation signature gate, SignalR hubs, trust score, webhook, auth attributes |
| PayGuard.AdminApi.Tests | **285** (+10 skipped) | Admin endpoints, permission model, approval gate, config governance; the 10 skipped are the real-Postgres/Redis governance tests, run in their own CI step |
| PayGuard.SignalR.Tests | **11** | SignalR hub wiring |
| **Total** | **1,593 backend tests passed + 11 skipped** | Across all 9 backend test projects in the latest full run; mobile is tracked separately. The 11th skip is `EscrowRepositoryTests.Update_SavesChanges`, which needs a live Postgres transaction. |

### Running Tests

```bash
# Run all tests
dotnet test

# Run specific test project
dotnet test tests/PayGuard.Web.Tests

# Run tests with coverage
dotnet test --collect:"XPlat Code Coverage"
# Generate report
dotnet tool install -g dotnet-reportgenerator-globaltool
reportgenerator -reports:"**/coverage.cobertura.xml" -targetdir:coveragereport -reporttypes:Html
```

### Test Methodologies

- **Unit Tests** — Domain logic, service layer, value objects
- **Integration Tests** — Controller endpoints via `CustomWebApplicationFactory` (in-memory database)
- **Property-Based Tests** — F# state machine (FsCheck random sequences)
- **Load Tests** — k6 scripts (`scripts/load-test.js`) with configurable virtual users
- **E2E Smoke Tests** — Full happy path via k6 (`scripts/e2e-smoke-test.js`, `scripts/e2e-mobile-flow-test.js`)
- **E2E Payment-Link Flow Test** — Node script (`scripts/e2e-payment-link-flow-test.js`) covering the full payment-link journey: buyer verify → decline → seller sees Cancelled → buyer redeem → pay → Funded for both parties

---

## Contributing

### Development Workflow

1. Pick a story from [`docs/api/PAYGARD_COMPLETE_REFERENCE.md`](docs/api/PAYGARD_COMPLETE_REFERENCE.md)
2. Create a feature branch: `git checkout -b feat/story-number-description`
3. Make changes following existing conventions
4. Ensure `dotnet build` passes with 0 warnings
5. Ensure `dotnet test` passes
6. Submit a pull request

### Coding Standards

- Follow Clean Architecture per module: `Domain → Application → Infrastructure`
- Use `Result<T>` for domain operations (not exceptions)
- Use FluentValidation for request validation
- Add XML doc comments to all public APIs
- Write tests for new functionality
- Keep F# surface area small and test-covered
- Use `dotnet format` for consistent code style

### Commit Convention

```
feat: description     # New feature
fix: description      # Bug fix
test: description     # Test additions
docs: description     # Documentation
refactor: description # Refactoring
chore: description    # Maintenance
```

---

## License

**Proprietary** — All rights reserved.

---

## Support

For questions, issues, or contributions, contact the PayGuard team or open an issue in the repository.
