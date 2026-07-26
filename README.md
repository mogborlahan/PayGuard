# PayGuard

**Transaction Protection Platform for Nigerian Online Commerce**

PayGuard enables individuals and businesses to buy and sell online with confidence. Funds are held in escrow and only released when both parties confirm satisfaction — *"Pay First Without Risk."*

> **Current Status: 100% Complete** — 112/112 backend stories | 38/38 MAUI frontend stories | **578+ automated tests**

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
   │  Wallet  │    │    KYC     │    │   Dispute    │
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
│                         PayGuard API (Port 5000)                                     │
│  ┌────────┐ ┌────────┐ ┌────────┐ ┌────────┐ ┌────────┐ ┌────────┐ ┌───────────┐  │
│  │ Auth   │ │ Escrow │ │ Wallet │ │Payment │ │  KYC   │ │Dispute │ │ Notif.    │  │
│  └────────┘ └────────┘ └────────┘ └────────┘ └────────┘ └────────┘ └───────────┘  │
│  ┌────────┐ ┌────────────────┐ ┌──────────────────────┐ ┌──────────────────────┐  │
│  │ Admin  │ │ SignalR Hubs   │ │ F# Escrow + Fraud    │ │  MAUI Blazor Hybrid  │  │
│  └────────┘ └────────────────┘ └──────────────────────┘ └──────────────────────┘  │
└────────────────────────────────────────────────────────────────────────────────────┘
```

### Key Design Decisions

| Decision | Choice | Rationale |
|----------|--------|-----------|
| Architecture | Modular Monolith | Faster development, simpler deployment, eventual extractability |
| State Machine | F# (Discriminated Unions) | Type-safe state transitions; impossible to represent invalid states |
| Event Bus | RabbitMQ | Mature, widely adopted; dead-letter queues for failed message retries |
| Object Storage | MinIO (S3-compatible) | Prevents PostgreSQL bloat for KYC/dispute files; self-hosted or Supabase Storage |
| Payments | Paystack | Leading Nigerian payment gateway; supports cards, bank transfers, USSD, DVA |
| Auth | ASP.NET Core Identity + JWT | Built-in Identity integration; Redis-backed refresh tokens + blacklist |
| Frontend | MAUI Blazor Hybrid | Cross-platform (Windows, Android, iOS, macOS); code sharing with Blazor skills |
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
│   │   │   ├── WalletController.cs     # Balance, history, transfer, withdraw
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
│   ├── PayGuard.Wallet/               # Wallet balances, transfers
│   ├── PayGuard.Payments/             # Paystack payment integration, payment links
│   ├── PayGuard.KYC/                  # Identity verification document management
│   ├── PayGuard.Dispute/              # Dispute resolution management
│   ├── PayGuard.Notifications/        # Notification storage and delivery
│   ├── PayGuard.Admin/                # Admin dashboard, audit logs, system config
│   ├── PayGuard.Maui/                 # MAUI Blazor Hybrid cross-platform frontend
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
│   ├── PayGuard.Wallet.Tests/         # 33 tests — wallet credit/debit/transfer/freeze
│   ├── PayGuard.Payments.Tests/       # 89 tests — payment links, virtual accounts, webhooks
│   └── PayGuard.Web.Tests/            # 248 tests — controller integration + unit tests
│
├── docs/
│   ├── README.md                      # Root README (this file)
│   ├── RUNBOOK.md                     # 🚀 Quick-start guide (start here!)
│   ├── ARCHITECTURE.md                # System architecture + design system
│   ├── API.md                         # Complete API reference + Prembly KYC
│   ├── SPRINT_PLAN.md                 # Sprint breakdown & completion status
│   ├── PLAN.md                        # Original project vision
│   ├── PRODUCTION_DEPLOYMENT.md       # Production setup + HA infrastructure
│   ├── PROJECT_COMPLETION_REPORT.md   # Final completion report
│   ├── operational-runbook.md         # Operations, incident response, backup
│   ├── CONTRIBUTING.md                # Contributing guide + SSH setup
│   ├── adr/                           # Architecture Decision Records
│   ├── *.html                         # Self-contained HTML doc versions
│   └── *.json                         # Postman collection + Swagger spec
│
├── scripts/
│   ├── seed-data.sql                  # Demo/seed data
│   ├── e2e-smoke-test.js              # K6 end-to-end smoke tests
│   └── load-test.js                   # K6 load/performance tests
│
├── docker-compose.yml                 # Dev infrastructure
├── docker-compose.staging.yml         # Staging infrastructure
├── docker-compose.prod.yml            # Production infrastructure
├── Dockerfile                         # Multi-stage build for production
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

## Quick Start (Local Development)

> **🚀 For the full guide including running the Admin API, see [`docs/RUNBOOK.md`](docs/RUNBOOK.md)**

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

This starts:
- **PostgreSQL 16** on port `5432` (`payguard` / `payguard_dev`)
- **Redis 7** on port `6379` (password: `payguard_dev`)
- **RabbitMQ** on port `5672` (AMQP) + `15672` (Management UI)
- **MinIO** on port `9000` (S3 API) + `9001` (Console)

Verify all services are healthy:

```bash
docker compose ps
```

All services should show `healthy` status.

### 3. Apply Database Migrations

```bash
dotnet ef database update --project src/PayGuard.Web
```

This creates all 8 PostgreSQL schemas with EF Core migrations.

### 4. Build & Run

```bash
# Restore dependencies
dotnet restore

# Build the solution
dotnet build

# Run the User API
dotnet run --project src/PayGuard.Web

# Run the Admin API (in a separate terminal)
dotnet run --project src/PayGuard.AdminApi
```

The User API starts on `http://localhost:5000`.
The Admin API starts on `http://localhost:5002`.

### 5. Verify

Open your browser and navigate to:

- **Swagger UI:** [http://localhost:5000/swagger](http://localhost:5000/swagger)
- **Health Check:** [http://localhost:5000/api/health](http://localhost:5000/api/health)
- **Admin Health:** [http://localhost:5002/api/health/ready](http://localhost:5002/api/health/ready)
- **Readiness:** [http://localhost:5000/api/health/ready](http://localhost:5000/api/health/ready)
- **RabbitMQ Dashboard:** [http://localhost:15672](http://localhost:15672) (credentials: `payguard` / `payguard_dev`)
- **MinIO Console:** [http://localhost:9001](http://localhost:9001) (credentials: `payguard` / `payguard_dev`)

### 6. Run Tests

```bash
# Run all tests
dotnet test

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

See [`docs/PRODUCTION_DEPLOYMENT.md`](docs/PRODUCTION_DEPLOYMENT.md) for production setup with high-availability multi-VPS infrastructure.

See [`docs/operational-runbook.md`](docs/operational-runbook.md) for complete production deployment, scaling, and incident response procedures.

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

Complete API documentation is available in [`docs/API.md`](docs/API.md).

### Endpoints Overview

| Module | Base Path | Endpoints | Auth |
|--------|-----------|-----------|------|
| Auth | `/api/auth` | 15 (register, login, refresh, verify-email, verify-phone, forgot-password, reset-password, send-voice-otp, step-up initiate/verify, logout-all, profile) | None / JWT |
| Transactions | `/api/transactions` | 10 (CRUD, fund, deliver, confirm, release, cancel, dispute, auto-release, events) | JWT |
| Wallet | `/api/wallet` | 4 (balance, transactions, transfer, withdraw) | JWT |
| Payments | `/api/payments` | 7 (initialize, verify, get, receipt, virtual-account assign/get/deactivate) | JWT |
| Payment Links | `/api/v1/payment-links` | 9 (create, get, redeem, list, analytics, fee-preview, cancel, extend, dashboard) | JWT / None |
| KYC | `/api/kyc` | 7 (submit, list, status, resubmit, review, pending, documents) | JWT / Admin |
| Disputes | `/api/dispute` | 12 (open, list, get, evidence, messages, resolve, dismiss, pending, by-transaction) | JWT / Admin |
| Notifications | `/api/notifications` | 8 (list, unread-count, mark-read, preferences, digest, devices register/unregister) | JWT |
| Admin | `/api/admin` | 32+ (dashboard, users, transactions, KYC, disputes, payments, config, wallet, notifications) | Admin |
| Health | `/api/health` | 2 (basic, ready checks) | None |
| Webhook | `/api/payments/webhook` | 1 (Paystack webhook) | HMAC-SHA256 |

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
| Auth | 10 requests/minute | `/api/auth/*` |
| AuthRegister | 3 requests/minute | `/api/auth/register` |
| AuthLogin | 5 requests/minute | `/api/auth/login` |
| AuthForgotPassword | 3 requests/minute | `/api/auth/forgot-password` |
| AuthResetPassword | 3 requests/minute | `/api/auth/reset-password` |
| Admin | 300 requests/minute | `/api/admin/*` |
| PayLink | 20 requests/minute | Payment link creation + redemption |
| Webhook | 60 requests/minute | Paystack webhook handler |

---

## Database Schema

8 PostgreSQL schemas managed via EF Core migrations:

| Schema | Tables | Module |
|--------|--------|--------|
| `identity` | AspNetUsers, AspNetRoles, AspNetUserRoles, AspNetRoleClaims, AspNetUserClaims, AspNetUserLogins, AspNetUserTokens | PayGuard.Identity |
| `escrow` | transactions, transaction_events | PayGuard.Escrow |
| `wallet` | wallets, wallet_transactions | PayGuard.Wallet |
| `payments` | payments, payment_links, virtual_accounts | PayGuard.Payments |
| `kyc` | kyc_documents | PayGuard.KYC |
| `dispute` | disputes, dispute_evidence, dispute_messages | PayGuard.Dispute |
| `notifications` | notifications, notification_preferences, device_tokens, notification_digest_items, notification_digest_groups | PayGuard.Notifications |
| `admin` | audit_logs, system_configurations | PayGuard.Admin |

---

## Testing

### Test Suite Overview

| Test Project | Tests | What It Covers |
|-------------|-------|----------------|
| PayGuard.Shared.Tests | **45** | Value objects (Money, Email, PhoneNumber), enums, all code paths |
| PayGuard.EscrowEngine.Tests | **21** | F# state machine: standard tests + property-based (FsCheck) |
| PayGuard.Escrow.Tests | **43** | EscrowService lifecycle, fraud detection, event bus, notifications |
| PayGuard.Identity.Tests | **15** | AuthService: register, login, refresh, OTP, password reset, voice OTP |
| PayGuard.Dispute.Tests | **47** | Dispute lifecycle + auto-escalation (6) |
| PayGuard.Wallet.Tests | **33** | Wallet credit/debit/transfer/freeze/unfreeze/withdraw |
| PayGuard.Payments.Tests | **89** | Payment links (CRUD, expiry, analytics, fee preview, contract fields), virtual accounts, webhooks, receipts |
| PayGuard.Web.Tests | **248** | Controller integration tests (40), repository tests (42), SignalR hubs, trust score, webhook, auth attributes |
| **Total** | **539+** | Across 8 test projects |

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
- **E2E Smoke Tests** — Full happy path via k6 (`scripts/e2e-smoke-test.js`)

---

## Contributing

### Development Workflow

1. Pick a story from `docs/SPRINT_PLAN.md`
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
