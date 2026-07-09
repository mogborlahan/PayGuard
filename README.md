# PayGuard

**Transaction Protection Platform for Nigerian Online Commerce**

PayGuard enables individuals and businesses to buy and sell online with confidence. Funds are held in escrow and only released when both parties confirm satisfaction — *"Pay First Without Risk."*

---

## Table of Contents

1. [Architecture](#architecture)
2. [Technology Stack](#technology-stack)
3. [Prerequisites](#prerequisites)
4. [Quick Start (Local Development)](#quick-start-local-development)
5. [Configuration](#configuration)
6. [Project Structure](#project-structure)
7. [API Documentation](#api-documentation)
8. [Database Schema](#database-schema)
9. [Testing](#testing)
10. [Contributing](#contributing)
11. [License](#license)

---

## Architecture

PayGuard is a **modular monolith** — a single .NET application with clearly separated modules, each following Clean Architecture:

```
Domain → Application (Interfaces) → Infrastructure (Implementations)
```

### Module Overview

| Module | Purpose | Schema |
|--------|---------|--------|
| **PayGuard.Web** | ASP.NET Core host (controllers, middleware, SignalR hubs) | — |
| **PayGuard.Shared** | Shared primitives: enums, value objects, `Result<T>` | — |
| **PayGuard.Identity** | Authentication, user management, JWT, OTP | `identity` |
| **PayGuard.Escrow** | Escrow transaction orchestration | `escrow` |
| **PayGuard.Wallet** | Wallet balances, transfers | `wallet` |
| **PayGuard.Payments** | Paystack payment integration | `payments` |
| **PayGuard.KYC** | Identity verification document management | `kyc` |
| **PayGuard.Dispute** | Dispute resolution management | `dispute` |
| **PayGuard.Notifications** | Notification storage and delivery | `notifications` |
| **PayGuard.Admin** | Admin dashboard, audit logs, system config | `admin` |
| **PayGuard.EscrowEngine** (F#) | Escrow state machine (10 states, 8 transitions) | — |
| **PayGuard.Fraud** (F#) | Fraud detection scoring engine | — |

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
┌──────────────────────────────────────────────────────────────────────┐
│                     PayGuard API (Port 5000)                          │
│  ┌────────┐ ┌────────┐ ┌────────┐ ┌────────┐ ┌────────┐ ┌────────┐ │
│  │ Auth   │ │ Escrow │ │ Wallet │ │Payment │ │  KYC   │ │Dispute │ │
│  └────────┘ └────────┘ └────────┘ └────────┘ └────────┘ └────────┘ │
│  ┌────────┐ ┌────────┐ ┌────────────────┐ ┌──────────────────────┐ │
│  │ Notif. │ │ Admin  │ │ SignalR Hubs   │ │ F# Escrow + Fraud    │ │
│  └────────┘ └────────┘ └────────────────┘ └──────────────────────┘ │
└──────────────────────────────────────────────────────────────────────┘
```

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
| Validation | FluentValidation | 11.3.1 |
| Payments | Paystack | API v1 |
| Logging | Serilog | 10.0.0 |
| API Docs | Swashbuckle (Swagger) | 10.2.0 |

---

## Prerequisites

- [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (or later)
- [Docker Desktop](https://www.docker.com/products/docker-desktop/) (for PostgreSQL, Redis, RabbitMQ, MinIO)
- [Git](https://git-scm.com/)
- (Optional) [Paystack test keys](https://paystack.com/) for payment integration

---

## Quick Start (Local Development)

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
- **RabbitMQ** on port `5672` (AMQP) + `15672` (Management UI) (`payguard` / `payguard_dev`)
- **MinIO** on port `9000` (S3 API) + `9001` (Console) (`payguard` / `payguard_dev`)

Verify all services are healthy:

```bash
docker compose ps
```

All services should show `healthy` status.

### 3. Build & Run

```bash
# Restore dependencies
dotnet restore

# Build the solution
dotnet build

# Run the API
dotnet run --project src/PayGuard.Web
```

The API starts on `http://localhost:5000`.

### 4. Verify

Open your browser and navigate to:

- **Swagger UI:** [http://localhost:5000/swagger](http://localhost:5000/swagger)
- **Health Check:** [http://localhost:5000/api/health/ready](http://localhost:5000/api/health/ready)
- **RabbitMQ Dashboard:** [http://localhost:15672](http://localhost:15672) (credentials: `payguard` / `payguard_dev`)
- **MinIO Console:** [http://localhost:9001](http://localhost:9001) (credentials: `payguard` / `payguard_dev`)

### 5. Run Tests

```bash
dotnet test
```

All 30+ tests should pass.

### 6. Try the API

The `PayGuard.Web.http` file contains 40+ example API calls. Open it in Visual Studio Code with the REST Client extension and start testing.

**Quick test — Register a user:**

```http
POST http://localhost:5000/api/auth/register
Content-Type: application/json

{
  "email": "buyer@example.com",
  "phone": "+2348012345678",
  "password": "SecurePass123!",
  "firstName": "John",
  "lastName": "Doe"
}
```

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
- **WiFicallNg** — Voice OTP for phone verification
- **Firebase** — Push notification keys
- **AdminAccess** — Allowed networks for admin portal
- **Serilog** — Logging configuration

---

## Project Structure

```
PayGuard/
├── src/
│   ├── PayGuard.Web/                # ASP.NET Core host
│   │   ├── Controllers/             # 9 API controllers
│   │   ├── Middleware/              # Exception handling, logging, admin restriction
│   │   ├── Hubs/                    # SignalR TransactionHub
│   │   ├── Infrastructure/         # Redis distributed lock service
│   │   ├── Validators/             # 20 FluentValidation validators
│   │   └── HealthChecks/           # Redis health check
│   ├── PayGuard.Shared/            # Shared kernel (enums, value objects, Result)
│   ├── PayGuard.Identity/          # Auth module
│   ├── PayGuard.Escrow/            # Escrow orchestration module
│   ├── PayGuard.Wallet/            # Wallet module
│   ├── PayGuard.Payments/          # Paystack payment module
│   ├── PayGuard.KYC/               # KYC verification module
│   ├── PayGuard.Dispute/           # Dispute resolution module
│   ├── PayGuard.Notifications/     # Notification module
│   ├── PayGuard.Admin/             # Admin module
│   └── FSharp/
│       ├── PayGuard.EscrowEngine/  # F# escrow state machine
│       └── PayGuard.Fraud/         # F# fraud detection
├── tests/
│   ├── PayGuard.Shared.Tests/      # Value object and enum tests
│   └── PayGuard.EscrowEngine.Tests/ # State machine tests
├── database/
│   └── migrations/                 # SQL migration scripts
├── docs/
│   └── adr/                        # Architecture Decision Records
├── docker-compose.yml              # Infrastructure services
├── Directory.Build.props           # Shared build properties
├── Directory.Packages.props        # Central package management
├── .env.example                    # Environment variable template
└── README.md                       # This file
```

---

## API Documentation

### Endpoints Overview

| Module | Base Path | Endpoints | Auth |
|--------|-----------|-----------|------|
| Auth | `/api/auth` | 5 (register, login, refresh, verify-email, verify-phone) | None / JWT |
| Transactions | `/api/transactions` | 10 (CRUD, fund, deliver, release, cancel, dispute) | JWT |
| Wallet | `/api/wallet` | 3 (balance, transactions, transfer) | JWT |
| Payments | `/api/payments` | 3 (initialize, verify, get) | JWT |
| Payment Links | `/api/v1/payment-links` | 7 (create, get, redeem, list, analytics, cancel, extend) | JWT |
| KYC | `/api/kyc` | 5 (submit, list, status, review, pending) | JWT / Admin |
| Disputes | `/api/dispute` | 8 (open, list, detail, evidence, resolve, dismiss) | JWT / Admin |
| Notifications | `/api/notifications` | 3 (list, unread-count, mark-read) | JWT |
| Admin | `/api/admin` | 28 (dashboard, users, transactions, KYC, disputes, config) | Admin |
| Health | `/api/health` | 2 (basic, ready checks) | None |

### SignalR Hubs

| Hub | Path | Purpose |
|-----|------|---------|
| Transaction | `/hubs/transaction` | Real-time transaction status updates |

### Rate Limiting

| Policy | Limit | Applied To |
|--------|-------|------------|
| Global | 200 requests/minute | All endpoints |
| Auth | 10 requests/minute | `/api/auth/*` |
| Admin | 300 requests/minute | `/api/admin/*` |

For full API details, see [Swagger UI](http://localhost:5000/swagger) when running.

---

## Database Schema

8 PostgreSQL schemas managed via EF Core:

| Schema | Tables |
|--------|--------|
| `identity` | AspNetUsers, AspNetRoles, AspNetUserRoles, AspNetRoleClaims, AspNetUserClaims, AspNetUserLogins, AspNetUserTokens |
| `escrow` | transactions, transaction_events |
| `wallet` | wallets, wallet_transactions |
| `payments` | payments, payment_links, virtual_accounts |
| `kyc` | kyc_documents |
| `dispute` | disputes, dispute_evidence |
| `notifications` | notifications |
| `admin` | audit_logs, system_configurations |

---

## Testing

```bash
# Run all tests
dotnet test

# Run specific test project
dotnet test tests/PayGuard.Shared.Tests

# Run tests with verbose output
dotnet test --verbosity detailed
```

### Test Projects

| Project | Tests | What It Covers |
|---------|-------|----------------|
| PayGuard.Shared.Tests | 18 | Value objects (Money, Email, PhoneNumber), enums |
| PayGuard.EscrowEngine.Tests | 14 | F# state machine transitions, happy path, error cases |
| PayGuard.Payments.Tests | 66 | Payment links (CRUD, expiry, analytics), virtual accounts, Paystack webhooks |
| PayGuard.Web.Tests | 238 | Controller unit tests, integration tests, SignalR hubs, auth attributes |

---

## Contributing

### Development Workflow

1. Pick a story from `SPRINT_PLAN.md`
2. Create a feature branch: `git checkout -b feat/story-number-description`
3. Make changes following existing conventions
4. Ensure `dotnet build` passes with 0 warnings
5. Ensure `dotnet test` passes
6. Submit a pull request

### Coding Standards

- Follow Clean Architecture per module
- Use `Result<T>` for domain operations (not exceptions)
- Use FluentValidation for request validation (not Data Annotations)
- Add XML doc comments to all public APIs
- Write tests for new functionality
- Keep F# surface area small and test-covered

### Architecture Decisions

See `docs/adr/` for all Architecture Decision Records (ADRs):

| ADR | Topic |
|-----|-------|
| ADR-000 | Architecture Decision Records Index & Overview |
| ADR-001 | Event Broker & Object Storage Architecture |

---

## License

**Proprietary** — All rights reserved.

---

## Support

For questions, issues, or contributions, contact the PayGuard team or open an issue in the repository.
