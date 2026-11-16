# PayGuard — Project Documentation and Completion Discovery

> **Status refresh (2026-09-18):** the snapshot below reflects the early-Sprint-1 era (generated 2026-08-28). Since then the project has landed error-event triage closure (1,377 → 0 unresolved), audit-chain hardening with a FixedAt trackability feature, unified Docker stack, delegation hardening (E2E-verified audit rows), a full documentation reorganization into topic folders (see `docs/README.md`), and an NUL-byte EF command interceptor. Current per-session history: `docs/history/SESSION_LOG.md`. Current gap tracking: `docs/operations/PROJECT_REMEDIATION_PLAN.md`.
>
> **Latest backend (2026-11-11):** the November error-event cleanup reduced the backlog to **31 reviewed historical `other` rows** (6,420 fixed, 6,451 total) and fixed the break-glass expiry worker, P12 triage classification, and immudb count fallback. Current group state: `docs/operations/ERROR_EVENTS_TRIAGE.md`; per-session detail: `docs/history/SESSION_LOG.md`.
>
> **Latest mobile (2026-11-11):** mobile commits `ebde6fd` and `3cbac2b` added animated six-digit OTP verification, a dashboard 7-day activity chart built from the full transaction list, and a flatter button treatment with shadows removed. Mobile typecheck passes and the changed Jest suites pass 12/12; the full suite still has one pre-existing stale `SettingsServerUrl.test.tsx` suite that expects the old embedded Settings connection editor.

Generated: 2026-08-28  
Repository: `/c/source/repos/PayGuard`  
Primary plan file: `SPRINT_PLAN.md` *(removed during the 2026-09-18 docs reorganization; current work tracking lives in `docs/history/SESSION_LOG.md` and the escrow-hardening roadmap)*

## Executive Summary

PayGuard is a modular-monolith transaction protection platform for Nigerian online commerce. The codebase implements authentication, escrow transactions (with an F# state machine), Paystack payment initialization/verification, KYC review, dispute management, notification storage, and admin reporting.

The project is actively implemented across the core backend and mobile flows; remaining production-readiness items are tracked in `docs/operations/PROJECT_REMEDIATION_PLAN.md`. Sprint 1 (Foundation & Core Infrastructure) is at **9 of 14 stories complete** — the following hardening work has been done:

> **Test matrix note (2026-09-18):** the repo now has 10 test projects (Shared, Escrow, EscrowEngine, Identity, Payments, Dispute, SignalR, Web, AdminApi + tests/web) at ~1,500 .NET tests green plus the mobile Jest suite — the "no service/controller/integration tests" historical gap below is long closed.

- ✅ **Central Package Management (CPM)** — `Directory.Packages.props` with 18 centralized package versions
- ✅ **Config-driven CORS** — Production-safe origin restrictions with dev fallback
- ✅ **Shared BaseController** — `GetUserId()` extracted from 7 controllers
- ✅ **FluentValidation** — 20 validators for all request DTOs
- ✅ **Health check timeout** — PostgreSQL health check with 5s `CancellationToken`
- ✅ **Real .http examples** — 40+ API calls replacing stale `/weatherforecast/`
- ✅ **Redis distributed locks** — Prevent double-release race conditions
- ✅ **Admin host restriction middleware** — Blocks external access to admin routes
- ✅ **Docker Compose** — PostgreSQL 16 + Redis 7 + RabbitMQ + MinIO
- ✅ **Data architecture ADR** — Documents event broker selection and MinIO strategy

The largest remaining gaps are: OTP delivery (email/SMS/voice), Paystack webhook, virtual account funding, real notification delivery, fraud integration, and comprehensive test coverage.

## Project Structure

```text
PayGuard.slnx (14 projects)
├── database/migrations/001_initial_schema.sql
├── docker-compose.yml       # PostgreSQL + Redis + RabbitMQ + MinIO
├── Directory.Build.props    # Shared: net10.0, Nullable, ImplicitUsings
├── Directory.Packages.props # CPM: 18 NuGet package versions
├── .env.example
├── docs/                      # Topic-grouped docs — see docs/README.md for the index
│   ├── adr/                   # Architecture Decision Records
│   ├── api/                   # API reference, swagger, Postman collection
│   ├── operations/            # Setup/ops, health audit, error-events triage
│   ├── security/              # Security audits, pen-test framework, incident/production ops
│   ├── escrow-hardening/      # EscrowID hardening spec + living roadmap
│   ├── ui/                    # Web/mobile/admin UI audits & trackers
│   ├── architecture/          # SYSTEM_AS_BUILT, project documentation (this file)
│   ├── history/               # Session/chat logs, archived material
│   └── sql/                   # Database migration scripts
├── src/
│   ├── PayGuard.Web/                 # ASP.NET Core API host
│   ├── PayGuard.Shared/              # Shared primitives, enums, value objects
│   ├── PayGuard.Identity/            # Auth and user management
│   ├── PayGuard.Escrow/              # C# escrow orchestration
│   ├── PayGuard.KYC/                 # KYC document review module
│   ├── PayGuard.Payments/            # Paystack integration
│   ├── PayGuard.Notifications/       # Notification storage/log-only delivery
│   ├── PayGuard.Dispute/             # Dispute management
│   ├── PayGuard.Admin/               # Admin API module
│   └── FSharp/
│       ├── PayGuard.EscrowEngine/    # F# escrow state machine
│       └── PayGuard.Fraud/           # F# fraud scoring (not yet integrated)
└── tests/
    ├── PayGuard.Shared.Tests/        # Value object + enum tests
    └── PayGuard.EscrowEngine.Tests/  # Escrow state machine tests
```

## Architecture

PayGuard follows a **modular monolith** approach. Each C# module follows:

```text
Domain → Application (interfaces) → Infrastructure (implementations) → DependencyInjection
```

The Web host wires all modules in `Program.cs`:

- Built-in `[ApiController]` model validation with DataAnnotations attributes on all request DTOs
- `IValidatableObject` for complex validation rules (file upload size/content-type, conditional rejection reason)
- JWT bearer authentication (issuer, audience, lifetime, signing key validation)
- Authorization (role-based policies: Buyer, Seller, Admin)
- Redis singleton (`ConnectionMultiplexer`)
- Redis distributed lock service
- SignalR (TransactionHub at `/hubs/transaction`)
- Config-driven CORS (dev: `AllowAnyOrigin`, prod: `WithOrigins` + `AllowCredentials`)
- Rate limiting: Global (200/min), Auth (10/min), Admin (300/min)
- Health checks: PostgreSQL (SELECT 1 with 5s timeout), Redis (Ping)
- Module DI registration (8 modules via static `AddXxxModule()` extension methods)
- Swagger in development
- Middleware stack: ExceptionHandling → RequestLogging → AdminHostRestriction

### Controllers

All 8 controllers (Auth, Transactions, Payments, KYC, Disputes, Notifications, Admin, Health) use:
- `[ApiController]` for automatic model validation
- `[Route("api/[controller]")]` for consistent routing
- `[EnableRateLimiting("Global")]` or `[EnableRateLimiting("Auth")]` / `[EnableRateLimiting("Admin")]`
- 7 controllers inherit from `BaseController` for shared `GetUserId()` helper

### Middleware

| Middleware | Purpose |
|-----------|---------|
| `ExceptionHandlingMiddleware` | Maps exceptions to HTTP status codes: ArgumentException → 400, KeyNotFoundException → 404, UnauthorizedAccessException → 401, InvalidOperationException → 409, else → 500 |
| `RequestLoggingMiddleware` | Logs `{Method} {Path} responded {StatusCode} in {ElapsedMs}ms` |
| `AdminHostRestrictionMiddleware` | Network admission control for the **entire Admin API host** (not path-based): default deny, allowing only loopback and RFC1918 networks; only `/api/health` (and `/swagger` outside Production) are exempt. `X-Forwarded-For` is honoured only when the immediate peer is in `AdminAccess:TrustedProxies`. Returns 403 JSON. |

## Technology Stack

| Layer | Technology | Version |
|-------|-----------|---------|
| Runtime | .NET (ASP.NET Core) | 10.0 |
| Domain Logic (state machine) | F# | 10.0 |
| ORM | Entity Framework Core | 10.0.8 |
| PostgreSQL Provider | Npgsql EF Core | 10.0.2 |
| Auth | ASP.NET Core Identity + JWT Bearer | 10.0.8 |
| Real-time | SignalR | Built-in |
| Logging | Serilog | 10.0.0 |
| API Docs | Swashbuckle (Swagger) | 10.2.0 |
| Validation | System.ComponentModel.DataAnnotations (.NET 10 built-in) | Built-in |
| Redis Client | StackExchange.Redis | 2.13.17 |
| JWT Tokens | System.IdentityModel.Tokens.Jwt | 8.18.0 |
| Package Mgmt | Central Package Management (CPM) | Via `Directory.Packages.props` |

### Infrastructure (Docker Compose — services)

| Service | Image | Port(s) | Auth |
|---------|-------|---------|------|
| PostgreSQL | postgres:16-alpine | 5432 | payguard / payguard_dev |
| Redis | redis:7-alpine | 6379 | password: payguard_dev |
| RabbitMQ | rabbitmq:3-management-alpine | 5672 (AMQP), 15672 (MGMT) | payguard / payguard_dev |
| MinIO | minio/minio:latest | 9000 (API), 9001 (Console) | payguard / payguard_dev |
| immudb | codenotary/immudb:latest | 3322 (API), 8082 (console) | immudb / immudb_dev |
| immuguard | codenotary/immuguard:latest | shares immudb netns | — |
| Mailpit | axllent/mailpit:latest | 1025 (SMTP), 8025 (UI) | — |
| Asterisk | andrius/asterisk (derived) | 5060 (SIP) + RTP | — |
| Adminer | adminer:latest | 8888 (IPv4 bind override) | payguard / payguard_dev |
| payguard-web | Dockerfile | 5001 (host) / 5105 (in-container) | — |
| payguard-admin-api | Dockerfile.admin-api | 5002 | — |
| payguard-audit-worker | Dockerfile.audit-worker | — | immutable-audit outbox poller → immudb; heartbeat row |

### Test Framework

| Package | Version | Purpose |
|---------|---------|---------|
| xUnit | 2.9.3 | Unit testing framework |
| xUnit Runner (Visual Studio) | 3.1.4 | Test runner |
| Microsoft.NET.Test.Sdk | 17.14.1 | Test SDK |
| coverlet.collector | 6.0.4 | Code coverage |

### Central Package Management

All 18 NuGet package versions are centralized in `Directory.Packages.props`:

| Package | Version | Used By |
|---------|---------|---------|
| `Microsoft.AspNetCore.Authentication.JwtBearer` | 10.0.8 | Web |
| `Microsoft.AspNetCore.Identity.EntityFrameworkCore` | 10.0.8 | Identity |
| `Microsoft.EntityFrameworkCore` | 10.0.8 | All class libraries |
| `Microsoft.EntityFrameworkCore.Design` | 10.0.8 | Identity (design-time only) |
| `Microsoft.Extensions.Configuration.Abstractions` | 10.0.8 | All class libraries |
| `Microsoft.Extensions.DependencyInjection.Abstractions` | 10.0.8 | All class libraries |
| `Microsoft.Extensions.Http` | 10.0.8 | Payments |
| `Npgsql.EntityFrameworkCore.PostgreSQL` | 10.0.2 | All DB projects |
| `StackExchange.Redis` | 2.13.17 | Identity, Web |
| `System.IdentityModel.Tokens.Jwt` | 8.18.0 | Identity |
| `FluentValidation.AspNetCore` | 11.3.1 | Web |
| `Swashbuckle.AspNetCore` | 10.2.0 | Web |
| `Serilog.AspNetCore` | 10.0.0 | Web |
| `FSharp.Core` | 10.1.201 | Escrow, EscrowEngine.Tests |
| `coverlet.collector` | 6.0.4 | Test projects |
| `Microsoft.NET.Test.Sdk` | 17.14.1 | Test projects |
| `xunit` | 2.9.3 | Test projects |
| `xunit.runner.visualstudio` | 3.1.4 | Test projects |

## Shared Kernel (PayGuard.Shared)

### Abstractions
| Class / Interface | Purpose |
|------------------|---------|
| `BaseEntity` | Id (Guid), CreatedAt, UpdatedAt |
| `IAggregateRoot` | Marker interface |
| `IAuditableEntity` | CreatedAt/UpdatedAt contract |
| `ValueObject` | Structural equality via `GetEqualityComponents()` |
| `Result` / `Result<T>` | Success/failure monad |
| `IDistributedLockService` / `ILockHandle` | Distributed locking contract |
| `IEmailService` / `ISmsService` | External delivery contracts (stubs awaiting real providers) |

### Value Objects
| Class | Validation |
|-------|-----------|
| `Money` | Amount >= 0, currency required; Add/Subtract with currency match |
| `Email` | Regex validation, auto-lowered |
| `PhoneNumber` | 7-15 digits with optional +, spaces, dashes, parentheses |

### Enums
| Enum | Values |
|------|--------|
| `TransactionStatus` | Created, AwaitingFunding, Funded, InProgress, Delivered, Disputed, UnderReview, Released, Refunded, Cancelled |
| `UserRole` | Buyer, Seller, Admin |
| `KYCStatus` | NotSubmitted, Pending, Verified, Rejected |
| `DisputeStatus` | Open, UnderReview, Resolved, Dismissed |
| `NotificationType` | Email, SMS, Push, InApp |

## Module Status

| Module | Status | Key Features | Gaps |
|--------|--------|-------------|------|
| **Identity** | 90% Complete | Register, login, JWT refresh, OTP generation/storage, role seeding | ❌ OTP not delivered (email/SMS/voice), ❌ password reset not implemented |
| **Escrow** | 85% Complete | 14 operations, F# state machine, event audit trail, distributed locks | ❌ BypassActorCheck flags remain, ❌ no auto-cancel/auto-release scheduler |
| **Payments** | 60% Complete | Paystack initialize/verify, auto-fund escrow on success | ❌ No webhook handler, ❌ no virtual accounts |
| **KYC** | 55% Complete | Document submission, admin review, status aggregation | ❌ No file upload endpoint, ❌ trust score not automated |
| **Dispute** | 80% Complete | Full lifecycle: open, evidence, escalate, resolve, dismiss | ❌ No escrow integration, ❌ no notification triggers |
| **Notifications** | 50% Complete | Storage, read tracking, pagination | ❌ SendToChannel() only logs, ❌ no real delivery |
| **Admin** | 75% Complete | Dashboard, audit logs, config, user/transaction management, host restriction middleware, immutable-audit outbox + dedicated worker (heartbeat) | ❌ No auto-audit middleware |
| **Fraud (F#)** | 0% Integrated | Scoring engine exists (0-100 scale, 4 levels) | ❌ Not referenced by any project |
| **EscrowEngine (F#)** | 90% Complete | Full state machine, 8 transitions, 9 passing tests | ❌ Library.fs placeholder not removed |

## API Endpoint Reference

### Auth (`/api/v1/auth`) — current route family
| Method | Route | Auth | Status |
|--------|-------|------|--------|
| POST | `/register` | None | ✅ |
| POST | `/login` | None | ✅ |
| POST | `/refresh` | None | ✅ |
| POST | `/verify-email` | None | ✅ |
| POST | `/verify-phone` | None | ✅ |

### Transactions (`/api/v1/escrow`) — current route family
| Method | Route | Auth | Status |
|--------|-------|------|--------|
| POST | `/` | JWT | ✅ |
| GET | `/` | JWT | ✅ |
| GET | `/{id}` | JWT | ✅ |
| POST | `/{id}/fund` | JWT | ✅ |
| POST | `/{id}/start-delivery` | JWT | ✅ |
| POST | `/{id}/confirm-delivery` | JWT | ✅ |
| POST | `/{id}/release` | JWT | ⚠️ BypassActorCheck |
| POST | `/{id}/cancel` | JWT | ⚠️ BypassActorCheck |
| POST | `/{id}/dispute` | JWT | ⚠️ BypassActorCheck |
| GET | `/{id}/events` | JWT | ✅ |

### Payments (`/api/v1/payments`) — 3 endpoints
| Method | Route | Auth | Status |
|--------|-------|------|--------|
| POST | `/initialize` | JWT | ✅ |
| POST | `/verify` | JWT | ✅ |
| GET | `/{transactionId}` | JWT | ✅ |

### KYC (`/api/v1/kyc`) — current route family
| Method | Route | Auth | Status |
|--------|-------|------|--------|
| POST | `/documents` | JWT | ✅ |
| GET | `/documents` | JWT | ✅ |
| GET | `/status` | JWT | ✅ |
| POST | `/review/{documentId}` | Admin | ✅ |
| GET | `/pending` | Admin | ✅ |

### Disputes (`/api/v1/dispute`) — 8 endpoints
| Method | Route | Auth | Status |
|--------|-------|------|--------|
| POST | `/{transactionId}` | JWT | ✅ |
| GET | `/` | JWT | ✅ |
| GET | `/{id}` | JWT | ✅ |
| POST | `/{id}/evidence` | JWT | ✅ |
| GET | `/transaction/{transactionId}` | JWT | ✅ |
| POST | `/{id}/resolve` | Admin | ✅ |
| POST | `/{id}/dismiss` | Admin | ✅ |
| GET | `/pending` | Admin | ✅ |

### Notifications (`/api/v1/notifications`) — current route family
| Method | Route | Auth | Status |
|--------|-------|------|--------|
| GET | `/` | JWT | ✅ |
| GET | `/unread-count` | JWT | ✅ |
| POST | `/{id}/read` | JWT | ✅ |

### Admin (`/api/v1/admin`) — 28 endpoints
Full CRUD for users, transactions, KYC, disputes, payments, config, audit logs. All Admin-role protected.

### Health — 2 endpoints
| Route | Status |
|-------|--------|
| `/api/health` | ✅ |
| `/api/health/ready` | ✅ (PostgreSQL + Redis checks) |

## F# Escrow State Machine

The core state machine uses **discriminated unions** for compile-time safety.

### States (10)
Created → AwaitingFunding → Funded → InProgress → Delivered → Disputed → UnderReview → Released / Refunded / Cancelled

### Transitions (8)
Fund, StartDelivery, ConfirmDelivery, ReleaseFunds, Cancel, Refund, OpenDispute, ResolveDispute

### C#-Friendly API
```fsharp
applyTransitionByCode(int statusCode, string transitionName, decimal amount, Guid disputeId, string settlementRef)
// Returns Result<int, string> — new status code or error message
```

## Database Schema (7 schemas via EF Core)

| Module | Schema | Tables |
|--------|--------|--------|
| Identity | `identity` | AspNetUsers, AspNetRoles, AspNetUserRoles, + 4 more Identity tables |
| Escrow | `escrow` | transactions, transaction_events |
| Payments | `payments` | payments |
| KYC | `kyc` | kyc_documents |
| Dispute | `dispute` | disputes, dispute_evidence |
| Notifications | `notifications` | notifications |
| Admin | `admin` | audit_logs, system_configurations, system_configuration_history, approval_requests, break_glass_access, error_events, immutable_audit_outbox, immutable_audit_worker_heartbeat |

Note: SQL migration at `database/migrations/001_initial_schema.sql` is scaffold-only. Full schema is managed through EF Core `OnModelCreating()` + versioned migrations. The admin-schema migration chain is `InitialCreate` → `AddConfigGovernance` → `AddImmutableAuditOutbox` → `AddImmutableAuditWorkerHeartbeat` → `AddP2AdminSchema` (idempotent).

## Historical Test Coverage (initial scaffold)

### PayGuard.Shared.Tests (6 tests)
- Money: Add (currency match/mismatch), Subtract, constructor rejects negative
- Email: Valid (2 cases), Invalid (3 cases)
- PhoneNumber: Valid (3 cases), Invalid (3 cases)
- Enum values: TransactionStatus, UserRole

### PayGuard.EscrowEngine.Tests (8 tests)
- Created → Funded, AwaitingFunding → Funded
- Full happy path (Created → Funded → InProgress → Delivered → Released)
- Cancel before/after funding
- Refund from all active states (5 theory cases)
- Dispute resolution (seller/buyer)
- Rejects invalid transitions (terminal state, release from Created)

## F# Fraud Detection Module (Not Integrated)

The F# fraud scoring engine at `src/FSharp/PayGuard.Fraud/` has:
- Amount thresholds (NGN 5M, USD 10K, EUR 8K, GBP 7K)
- New user detection (< 7 days)
- Transaction velocity (>10 or >20 in 24h)
- Amount deviation (>5x or >10x user's average)
- Scoring: 0-100 scale (Low/Medium/High/Critical)
- Actions: Allow, RequireAdditionalVerification, ManualReview, Block
- C# wrapper returning pipe-delimited string

**Critical:** `PayGuard.Fraud.fsproj` is not referenced by any project.

## Historical Sprint Completion Status

### Sprint 1: Foundation & Core Infrastructure (9/14 complete)
| # | Story | Status |
|---|-------|--------|
| 1.1 | Audit .csproj files + CPM | ✅ Complete |
| 1.2 | Validate solution build | 🔄 To Do |
| 1.3 | Architecture Decision Record (ADR) | 🔄 To Do |
| 1.4 | XML documentation headers | 🔄 To Do |
| 1.5 | Production CORS config | ✅ Complete |
| 1.6 | Shared BaseController | ✅ Complete |
| 1.7 | FluentValidation for DTOs | ✅ Complete |
| 1.8 | Health check timeout | ✅ Complete |
| 1.9 | Real .http file examples | ✅ Complete |
| 1.10 | EF Core initial migration | 🔄 To Do |
| 1.11 | README.md | 🔄 To Do |
| 1.12 | RabbitMQ Docker setup | ✅ Complete |
| 1.13 | MinIO Docker setup | ✅ Complete |
| 1.14 | Data architecture ADR | ✅ Complete |

### Remaining Sprints (Stories: 2-12)
| Sprint | Focus | Stories | Status |
|--------|-------|---------|--------|
| 2 | Identity & Auth | 7 | 🔴 0/7 |
| 3 | Escrow Engine | 8 | 🟡 1/8 |
| 4 | Payments | 12 | 🔴 0/12 |
| 5 | KYC, Trust & Fraud | 10 | 🔴 0/10 |
| 6 | Disputes & Notifications | 13 | 🔴 0/13 |
| 7 | Admin Portal | 7 | 🟡 1/7 |
| 8 | Testing, Security & Polish | 14 | 🔴 0/14 |
| 9 | Production Readiness | 12 | 🔴 0/12 |
| 10-12 | Mobile Frontend (3 phases, originally MAUI) | 38 | ✅ **100%** (migrated to React Native) |

### Overall: ~65% complete (87 backend + 38 frontend stories, 376 story points)

## Historical Gaps (superseded)

For current gaps, use `docs/operations/PROJECT_REMEDIATION_PLAN.md`.



1. **OTP delivery** — Email, SMS, voice OTPs not actually sent *(status per docs/operations/PROJECT_REMEDIATION_PLAN.md; email is adapter-driven with Mailpit inspectable in local/staging stacks since the unified-stack merge)*
2. **Paystack webhook** — No async payment confirmation *(webhook controller + tests now exist — see docs/api/PAYGARD_COMPLETE_REFERENCE.md; verify remaining production wiring against the remediation plan)*
3. **Virtual accounts** — Plan MVP item #14, no implementation *(Paystack DVA assign/deactivate now implemented — see payments module; production wiring tracked in the remediation plan)*
4. **Real notification delivery** — SendToChannel() only logs
5. **Fraud integration** — F# engine exists, never called
6. **Authorization hardening** — BypassActorCheck flags remain
7. **Auto-audit middleware** — Audit logging is manual-only *(hash-chained admin audit + UserAuditLoggingMiddleware transport rows now exist; see docs/escrow-hardening roadmap items 20/26)*
8. **Comprehensive tests** — No service/controller/integration tests *(closed — 10 test projects, ~1,500 .NET tests + mobile Jest suite; see the 2026-09-18 status refresh at the top of this file)*
9. **EF Core migration** — No version-controlled database schema *(closed — per-module EF migrations with a startup reconciler; see docs/escrow-hardening roadmap item 33)*
10. **README.md** — No developer onboarding documentation *(closed — comprehensive README + docs/README.md docs index)*

## Discovery Method

- Read `CONTRIBUTING.md`, `PRODUCT.md` (now `docs/product/PRODUCT.md`), and `docs/architecture/PROJECT_DOCUMENTATION.md` for documentation context (the former `SPRINT_PLAN.md`/`PLAN.md`/`PAYGUARD_REPORT.html` have been removed/reorganized)
- Inspected all 14 project files, `Directory.Build.props`, `Directory.Packages.props`
- Read `Program.cs`, controllers, middleware, Docker Compose, and configuration files
- Analyzed build output (0 errors, 0 warnings across all projects)

## Conclusion

PayGuard is a well-structured modular monolith with meaningful implementations across auth, escrow, payments, KYC, disputes, notifications, and admin. Sprint 1 hardening (CPM, FluentValidation, CORS, BaseController, health check timeout, .http file, Docker additions, admin middleware, distributed locks) has significantly improved code quality and production readiness.

The path to production requires completing Sprint 2 (OTP delivery), Sprint 4 (Paystack webhook), Sprint 5 (fraud integration), and Sprint 6 (real notification delivery) as the critical path. Comprehensive testing (Sprint 8) should run in parallel.
