# PayGuard — Complete Technical Reference

> **Consolidated documentation** containing the system architecture, API reference, features inventory, sprint plan, project completion report, and system as-built documentation.
>
> **Generated:** July 20, 2026
> **Validation update:** August 7, 2026 — backend build/tests pass locally; mobile and live infrastructure have open findings. See [`PROJECT_HEALTH_AUDIT.md`](../operations/PROJECT_HEALTH_AUDIT.md).
>
> **Source documents merged:** `ARCHITECTURE.md`, `API.md`, `features.txt`, `SPRINT_PLAN.md`, `PROJECT_COMPLETION_REPORT.md`, `SYSTEM_AS_BUILT.md`
>
> | Old File | Content Now In |
> |----------|---------------|
> | `ARCHITECTURE.md` | Sections 2, 3, 8, 9, 10, 11, 12, 13 |
> | `API.md` | Section 4 |
> | `features.txt` | Section 5 |
> | `SPRINT_PLAN.md` | Sections 6, 7 |
> | `PROJECT_COMPLETION_REPORT.md` | Section 7 |
> | `SYSTEM_AS_BUILT.md` | Sections 1, 6, 7

---

## Table of Contents

1. [Project Overview](#1-project-overview)
2. [System Architecture](#2-system-architecture)
3. [Module Deep Dives](#3-module-deep-dives)
4. [API Reference](#4-api-reference)
5. [Features Inventory](#5-features-inventory)
6. [Sprint Plan & Completion Status](#6-sprint-plan--completion-status)
7. [Project Completion Report](#7-project-completion-report)
8. [Event-Driven Architecture](#8-event-driven-architecture)
9. [Security Architecture](#9-security-architecture)
10. [Infrastructure](#10-infrastructure)
11. [UI/UX Design System](#11-uiux-design-system)
12. [Trust & Security Architecture](#12-trust--security-architecture)
13. [Feature Requirements](#13-feature-requirements)
14. [Mock Test Mode](#14-mock-test-mode)

---

## 1. Project Overview

### Vision

To become Nigeria's most trusted transaction protection platform, enabling individuals and businesses to buy and sell online with confidence, transparency, and security.

### Mission

To provide affordable, accessible, and transparent transaction protection services that empower Nigerians to engage in e-commerce without fear of fraud or financial loss.

**Value Proposition:** *"Pay First Without Risk"*

### Key Metrics

| Metric | Value |
|--------|-------|
| Backend Stories | **114/114 (100%)** |
| Mobile Frontend Stories | **38/38 (100%)** |
| Test Projects | **9 backend projects** |
| Total Tests | **1,663 passed, 11 skipped, 0 failed** (Sept 22, 2026) |
| Mobile Tests | **209 passed, 2 skipped, 0 failed** |
| E2E Tests | **Live stack verified: smoke 32/32, payment-link 23/23, sessions 11/11, role-switch 14/14, registration→KYC→delegation all pass** |
| Code Warnings | **0 in full Release build; mobile typecheck clean, ESLint 0 errors** |
| Vulnerable Packages | **0** |

### Project Structure

```
PayGuard/
├── src/
│   ├── PayGuard.Shared/         # Shared kernel (DTOs, enums, value objects, Result<T>)
│   ├── PayGuard.Identity/       # Auth module (register, login, JWT, OTP, password reset)
│   ├── PayGuard.Escrow/         # Escrow engine (transaction lifecycle)
│   ├── PayGuard.EscrowEngine/   # F# state machine (pure transition logic)
│   ├── PayGuard.Payments/       # Payments module (Paystack, virtual accounts, webhooks)
│   ├── PayGuard.KYC/            # KYC module (document submission, review, expiry)
│   ├── PayGuard.Dispute/        # Dispute module (resolution, evidence, messages)
│   ├── PayGuard.Notifications/  # Notifications module (in-app, email, SMS, push)
│   ├── PayGuard.Admin/          # Admin module (audit, config, dashboard)
│   ├── PayGuard.Fraud/          # F# fraud detection module
│   ├── PayGuard.Web/            # User API host (port 5001)
│   ├── PayGuard.AdminApi/       # Admin API host (port 5002)
│   └── PayGuard.Mobile/         # React Native mobile app
├── tests/
│   ├── PayGuard.Shared.Tests/       # 45 tests
│   ├── PayGuard.EscrowEngine.Tests/ # 21 tests (F# property-based)
│   ├── PayGuard.Escrow.Tests/       # 43 tests
│   ├── PayGuard.Identity.Tests/     # 15 tests
│   ├── PayGuard.Dispute.Tests/      # 55 tests
│   ├── PayGuard.Payments.Tests/     # 89 tests
│   ├── PayGuard.Web.Tests/          # 248 tests
│   ├── PayGuard.AdminApi.Tests/     # 28 tests
│   └── PayGuard.SignalR.Tests/      # SignalR hub tests
└── docs/
    ├── PAYGARD_COMPLETE_REFERENCE.md       # ← This document
    ├── PAYGARD_SETUP_AND_OPS.md            # Setup and operations guide
    ├── PAYGARD_SPECIFICATIONS.md           # Hardening and security specs
    ├── PAYGARD_ARCHIVED_MAUI.md            # Archived MAUI migration reference
    ├── adr/                                # Architecture Decision Records
    ├── BRD/                                # Business Requirement Documents
    └── sql/                                # Database migration scripts
```

---

## 2. System Architecture

> *Source: ARCHITECTURE.md*

### High-Level Architecture

PayGuard follows a **modular monolith** architecture — a single .NET 10 ASP.NET Core application with clearly bounded modules, each organized by Clean Architecture principles. This approach provides the development speed of a monolith with the organizational discipline of microservices.

```
┌─────────────────────────────────────────────────────────────────────┐
│                        PayGuard API Host                            │
│  ┌───────────────────────────────────────────────────────────────┐  │
│  │                   ASP.NET Core Pipeline                       │  │
│  │  Middleware → Routing → Auth → Controllers → Response         │  │
│  └───────────────────────────────────────────────────────────────┘  │
│                                                                     │
│  ┌────────┐ ┌────────┐ ┌────────┐ ┌────────┐ ┌────────┐ ┌──────┐  │
│  │Module  │ │Module  │ │Module  │ │Module  │ │Module  │ │Module│  │
│  └────────┘ └────────┘ └────────┘ └────────┘ └────────┘ └──────┘  │
│  ┌────────┐ ┌────────────────┐ ┌──────────────────┐               │
│  │ Notif. │ │ SignalR Hubs   │ │ F# Integration   │               │
│  │Module  │ │ (Real-time)    │ │ (Escrow + Fraud)  │               │
│  └────────┘ └────────────────┘ └──────────────────┘               │
│                                                                     │
│  ┌──────────────────────────────────────────────────────────────┐  │
│  │  Admin Module — hosted in separate PayGuard.AdminApi (5002)  │  │
│  │  Shared database, Redis, RabbitMQ with User API              │  │
│  └──────────────────────────────────────────────────────────────┘  │
│                                                                     │
│  ┌───────────────────────────────────────────────────────────────┐  │
│  │                    Shared Kernel (PayGuard.Shared)             │  │
│  │  Value Objects │ Enums │ Result<T> │ DTOs │ BaseEntity       │  │
│  └───────────────────────────────────────────────────────────────┘  │
└─────────────────────────────────────────────────────────────────────┘
```

### Key Principles

| Principle | Application |
|-----------|------------|
| **Separation of Concerns** | Each module has distinct Domain, Application, and Infrastructure layers |
| **Dependency Inversion** | Modules depend on abstractions, not concrete implementations |
| **Bounded Contexts** | Each module owns its data via separate PostgreSQL schemas |
| **Eventual Consistency** | Cross-module operations use RabbitMQ event bus for async propagation |
| **Fail Fast** | Input validation at API boundary via FluentValidation |
| **Idempotency** | Webhook processing, distributed locks prevent duplicate operations |

### Modular Monolith Pattern

#### Module Structure

Each C# module follows the same structure:

```
PayGuard.{ModuleName}/
├── Domain/          # Entities, value objects, enums, aggregates
├── Application/     # DTOs, commands, queries, interfaces
└── Infrastructure/  # Repositories, services, DbContext, EF config
```

#### Dependency Injection Registration

Modules register themselves via static extension methods:

```csharp
// Program.cs
builder.Services.AddIdentityModule(builder.Configuration);
builder.Services.AddEscrowModule(builder.Configuration);
// ...
```

#### Module Boundaries

| Module | Schema | Owns | Depends On |
|--------|--------|------|------------|
| Identity | `identity` | Users, roles, JWT, OTP | None |
| Escrow | `escrow` | Transactions, events | Identity, F# EscrowEngine |
| KYC | `kyc` | KYC documents | Identity, MinIO |
| Dispute | `dispute` | Disputes, evidence, messages | Escrow, KYC, MinIO |
| Notifications | `notifications` | Notifications, preferences, devices | Identity |
| Admin | `admin` | Audit logs, system config | All modules |

#### Communication Between Modules

1. **Direct method calls** — Synchronous intra-process calls
2. **RabbitMQ event bus** — Asynchronous event propagation
3. **SignalR** — Real-time push to connected clients

### Solution Split (User vs Admin)

The project is split into **three solution files**:

| Solution | Contents | Build Command |
|----------|----------|--------------|
| `PayGuard.slnx` | Everything (monolithic) | `dotnet build PayGuard.slnx` |
| `PayGuard.User.slnx` | User API + shared modules + user tests | `dotnet build PayGuard.User.slnx` |
| `PayGuard.Admin.slnx` | Admin API + shared modules + admin tests | `dotnet build PayGuard.Admin.slnx` |

Both APIs share the same infrastructure at runtime: PostgreSQL (same DB), Redis (same keyspace), RabbitMQ (same event bus), and JWT (same issuer/audience/key).

### CI/CD Pipeline

```yaml
# .github/workflows/ci.yml
jobs:
  api-path-contract:            # client paths vs controller routes — no host, no npm install
    - node scripts/check-api-path-contract.mjs

  mobile-client:                # clones the private mobile submodule with MOBILE_SUBMODULE_TOKEN
    - npm ci
    - npm run typecheck
    - npm run lint
    - npm test -- --ci

  admin-web-build:              # the React admin SPA (admin-build-test only builds C#)
    - npm ci
    - npm run build             # tsc (both tsconfigs) + vite build

  user-build-test:
    - dotnet restore PayGuard.User.slnx
    - build PayGuard.Web + all shared modules
    - test all user-facing test projects

  admin-build-test:
    - dotnet restore PayGuard.Admin.slnx
    - build PayGuard.AdminApi + all shared modules
    - test all admin-facing test projects
    - RealStackGovernanceTests against the job's real Postgres/Redis

  payment-link-e2e:             # needs user-build-test; boots a real PayGuard.Web
    - build, start (Database__ApplyMigrationsOnStartup=true, Otp__AllowMockValidation=true)
    - seed mock-mode configuration, run scripts/e2e-payment-link-flow-test.js

  endpoint-smoke-e2e:           # needs user-build-test; boots a real PayGuard.Web
    - build, start, seed
    - bash scripts/e2e-smoke-test.sh
    - node scripts/generate-api-spec.mjs --check-coverage
```

**Required repository secret:** `MOBILE_SUBMODULE_TOKEN` — a fine-grained PAT with read access to
`PayGuard-NG/PayGuard-Mobile`. `src/PayGuard.Mobile` is a submodule in a *separate private*
repository, and a workflow's own `GITHUB_TOKEN` can only read its own repository, so
`actions/checkout` with `submodules: recursive` fails with
`fatal: repository 'https://github.com/PayGuard-NG/PayGuard-Mobile.git/' not found`. The two client
jobs therefore check the secret first (a missing secret fails with an explicit message) and clone
the submodule explicitly with it, at the commit the parent pins. The remaining jobs need no secret
beyond the `production` environment secrets listed in `deploy-production`.

---

## 3. Module Deep Dives

> *Source: ARCHITECTURE.md*

### 3.1 Identity Module

**Purpose:** User authentication, registration, session management, and security.

**Key Components:**
- `AuthService` — Register (NIN-only), login (username or email), refresh, OTP, password reset, set-email, setup-credentials
- `RegisterRequest` DTO — Accepts only NIN (required, 11 digits) + optional DeviceId. No email, password, or personal info collected during initial registration. Registration is a 4-step flow:
  1. `POST /api/v1/auth/register { nin }` → creates pending user, returns `registrationToken`
  2. `POST /api/v1/auth/set-email { registrationToken, email }` → sets email, sends OTP
  3. `POST /api/v1/auth/verify-email { email, otp }` → verifies email
  4. `POST /api/v1/auth/setup-credentials { registrationToken, username, password }` → finalizes, returns JWT
- `LoginRequest` DTO — Accepts `login` (username OR email) + password. Users can sign in with either their email or chosen username.
- `ApplicationUser` — Extends `IdentityUser<Guid>` with KYC status, trust score, verification flags
- `RedisTokenBlacklistService` — JWT token revocation via Redis
- `RedisStepUpService` — Step-up authentication for high-risk operations

**Security Features:**
- Password hashing via ASP.NET Core Identity
- JWT with `jti`, `scope` claims
- Token blacklist checked on every authenticated request
- Step-up authentication for financial mutations
- Account lockout after 5 failed attempts
- Email enumeration prevention

**OTP Delivery Chain:**
```
User Request → AuthService → OtpService (Redis storage)
    ├── Email → MailgunEmailService (or ILogger fallback)
    ├── SMS → TermiiSmsService (or ILogger fallback)
    └── Voice → WiFicallNgService (or ILogger fallback)
```

### 3.2 Escrow Module

**Purpose:** Core escrow transaction orchestration with F# state machine enforcement.

**Key Components:**
- `EscrowService` — Transaction lifecycle: create, fund, deliver, confirm, release, cancel, dispute
- `EscrowRepository` — Transaction and event persistence
- `TransactionAutoCancelService` — Background service for expired `AwaitingFunding` transactions
- `TransactionAutoReleaseService` — Background service for delivered transactions after 14 days

**Transaction States (10):**
```
Created → AwaitingFunding → Funded → InProgress → Delivered → Released
                                                ↕           ↕
                                          Disputed     Cancelled/Refunded
```

**Lifecycle Flow:**
1. Buyer creates transaction (Created)
2. Buyer funds via Paystack (AwaitingFunding → Funded)
3. Seller dispatches goods (Funded → InProgress)
4. Buyer receives goods (InProgress → Delivered)
5. Buyer confirms satisfaction OR auto-release (Delivered → Released)
6. Seller receives funds (Released → Payout via Paystack Transfer)



**Key Components:**
- `RedisDistributedLockService` — Prevents concurrent debit/transfer operations

**Design Decisions:**
- Currency validation on all operations
- Distributed locks prevent race conditions on financial operations
- Admin freeze/unfreeze for compliance

### 3.4 Payments Module

**Purpose:** Paystack payment integration, payment links, virtual accounts.

**Key Components:**
- `PaymentService` — Initialize, verify, webhook handling, virtual accounts
- `PaymentLinkService` — Payment link CRUD, analytics, fee calculation
- `PaystackClient` — HTTP client with Polly retry policy (3 retries, exponential backoff)
- `ProviderRegistry` — Multi-BaaS provider routing (Paystack reference implementation)
- `TransferService` — Paystack Transfer API for escrow payouts

**Payment Link Fee Model:**
```
TotalPrice = (UnitPrice × Quantity) × 1.01   (1% buyer fee)
SellerPayout = EscrowAmount × 0.99            (1% seller fee)
PlatformRevenue = TotalFee = BuyerFee + SellerFee
```

**Webhook Processing:**
```
Paystack POST → HMAC-SHA256 Validation → Redis Idempotency Check
    → Process Event (charge.success)
        ├── Virtual Account → Credit Wallet
        └── Standard Payment → Fund Escrow Transaction
```

### 3.5 KYC Module

**Purpose:** Identity verification document management, identity verification via Prembly (NIN, BVN, face match), component-based trust scoring, and payout bank account setup.

**Key Components:**
- `KYCService` — Document submission, review, resubmission, expiry
- `PremblyIdentityAdapter` — Implements `IIdentityVendorAdapter` for Prembly API
- `IdentityVerificationService` — Orchestrates identity verification workflows
- `KycScoreCalculator` — Static helper computing trust score from component verifications
- `IVerificationQueue` (`RedisVerificationQueue`) — Rate-limited verification queue

**KYC Scoring Formula:**
```
TrustScore = NIN(20) + Phone(10) + FaceMatch(20) + BVN(50) = 100 max
```

**Document Types:** National ID (NIN slip), International Passport, Driver's License, Voter's Card, Utility Bill, Business Registration

**KYC Status State Machine:**
```
NotSubmitted → Pending (submitted)
    ├── Verified (admin approved) → TrustScore recalculated via KycScoreCalculator
    └── Rejected (admin rejected) → TrustScore recalculated (component reset)
         └── Pending (resubmitted)
```

### 3.6 Dispute Module

**Purpose:** Dispute resolution with threaded communication and evidence management.

**Key Components:**
- `DisputeService` — Open, escalate, resolve, dismiss, messages, evidence
- `DisputeAutoEscalationService` — Background service escalating open disputes after 7 days
- DisputeMessages — Threaded communication between parties

**Dispute States:**
```
Open → UnderReview → Resolved (Released/Refunded)
                   → Dismissed
```

### 3.7 Notifications Module

**Purpose:** Notification storage, delivery, and user preferences.

**Key Components:**
- `NotificationService` — Send, list, mark-read, preferences
- `NotificationDigestService` — Daily/weekly digest of unread notifications
- `DeviceTokenRepository` — FCM push notification token registration
- FirebasePushService — Push notification delivery via Firebase Cloud Messaging

**Notification Channels:** In-app (SignalR), Email (Mailgun), SMS (Termii), Push (Firebase)

### 3.8 Admin Module

**Purpose:** Admin dashboard, audit logging, and system configuration.

**Key Components:**
- `AdminService` — Audit log querying, system configuration management
- `DashboardService` — Metrics, trends, SLA tracking, sidebar counts
- `AuditLoggingMiddleware` — Automatic request auditing

**Admin Dashboard Features:**
- Summary stat cards (Users, Transactions, Escrow Volume, Revenue, Pending KYC, Active Disputes)
- Transaction Trends chart (daily/weekly/monthly with Chart.js)
- Active Transactions table (6 columns: Reference, Buyer, Seller, Item, Status, Amount)
- SLA compliance cards (KYC 24h, Dispute 48h)
- Sidebar count badges
- Configuration management with real-time search and category grouping

**Admin Role Hierarchy:**
| Role | Permissions |
|------|------------|
| SuperAdmin | Full access, including admin management |
| Admin | Disputes, users, escrows, transactions |
| SupportAgent | View escrows, basic support, ping still-waiting (`Transactions.Ping`) |
| FraudAnalyst | View transactions, flag accounts |
| Viewer | Read-only dashboard |
| Auditor | Read-only audit logs, reports, dashboard |
| ConfigApprover | Partial approver: `Dashboard.View`, `SystemConfig.View`, `MakerChecker.View`, `SystemConfig.Tier2.Approve` — and nothing else |

The grantable roles are served by `GET /api/v1/admin/meta/roles`, so the Admin Portal reads them from the
permission model instead of keeping its own copy.

### 3.9 F# Integration

#### F# Escrow Engine (`PayGuard.EscrowEngine`)

A pure functional state machine implemented in F# using discriminated unions.

```fsharp
type EscrowState =
    | Created | AwaitingFunding | Funded | InProgress | Delivered
    | Released | Cancelled | Refunded | Disputed of DisputePayload
    | Resolved of DisputeResolution

let applyTransition (state: EscrowState) (transition: Transition)
    : Result<EscrowState, TransitionError>
```

**Key Properties:** Type-safe (invalid transitions are compile-time errors), pure (no side effects), testable (21 unit + property-based tests via FsCheck), C# bridge via `applyTransitionByCode`.

#### F# Fraud Detection (`PayGuard.Fraud`)

A scoring engine that analyzes transaction patterns for fraud indicators.

**Scoring Factors:** Transaction amount vs. historical average, transaction velocity, IP geolocation mismatch, device fingerprint anomalies, known fraud patterns.

---

## 4. API Reference

> *Source: API.md — Complete API endpoint documentation with request/response examples.*

### 4.1 Base URL

| Environment | URL |
|-------------|-----|
| Local Development (User API) | `http://localhost:5001` |
| Local Development (Admin API) | `http://localhost:5002` |
| Production (User API) | `https://payguard-api.example.com` |
| Production (Admin API) | `https://payguard-admin.example.com` |

### 4.2 Authentication

Most endpoints require a **Bearer JWT token** in the Authorization header:

```http
Authorization: Bearer eyJhbGciOiJIUzI1NiIs...
```

### 4.3 Endpoint Overview

| Area | Controller | Endpoints | Auth Required |
|------|-----------|-----------|---------------|
| Auth | AuthController | Register (NIN-only), Set-Email, Verify-Email, Setup-Credentials, Login (username/email), Refresh, Verify-Phone, Forgot/Reset Password, Profile, Logout | Varies |
| Escrow | TransactionsController | Create, List, Get, Fund, Deliver, Confirm, Release, Cancel, Dispute | Yes |
| Payments | PaymentsController | Initialize, Verify, Get, Webhook | Yes (except webhook) |
| Payment Links | PaymentLinkController | Create, List, Get, Redeem, Delete, Analytics, Fee Preview | Varies |
| KYC | KYCController | Submit Document, List Documents, Status, Verify-NIN, Verify-BVN, Verify-Face, Bank Account, Verification Status | Yes |
| Disputes | DisputeController | Open, List, Get, Add Evidence, Messages, Escalate, Resolve | Yes |
| Notifications | NotificationsController | List, Unread Count, Mark Read, Preferences, Register Device | Yes |
| Admin | AdminController | Dashboard, Users, Transactions, KYC, Disputes, Config, Config Approvals (review), Audit Logs, Wallet, Virtual Accounts | Admin |
| System | SystemController | Lockdown Status (`GET /api/v1/system/lockdown`) | No |
| Health | HealthController | Health Check, Readiness | No |

**Lockdown Status (public — polled by clients):**
```http
GET /api/v1/system/lockdown
```
```json
{
  "global": false,
  "aspects": ["registration"],
  "active": true,
  "checkedAt": "2026-09-19T16:27:33.1599193Z"
}
```
Reports the lockdown state held in configuration. `aspects` lists only the areas the
lockdown middleware can actually enforce (`registration`, `transactions`, `releases`,
`disputes`); `global` mirrors `lockdown.global`. Enforcement itself only gates
POST/PUT/DELETE, so this endpoint always answers 200 — including while a lockdown is in
force — which is what lets a client clear its lockdown banner once the lockdown is lifted.

**Unknown API paths answer a JSON 404, never the SPA shell.** A request for a route that
does not exist (or a server that predates an endpoint) returns `404` with
`{"error":"Not Found","code":"API_ENDPOINT_NOT_FOUND"}`. The SPA fallback used to answer
any unknown path with a cacheable `200` HTML page, which API clients cannot tell apart from
a real response — the mobile lockdown banner read that page as "no lockdown active". The
shell is still served for non-API client-side routes.

### 4.4 Standard Error Response Format

```json
{
  "error": "Human-readable error message",
  "statusCode": 400
}
```

For validation errors (400 Bad Request with FluentValidation):

```json
{
  "type": "https://tools.ietf.org/html/rfc7231#section-6.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": {
    "Email": ["Email is required."],
    "Password": ["Password must be at least 8 characters."]
  }
}
```

### 4.5 Key Endpoint Examples

**Register (Step 1 — NIN only):**
```http
POST /api/v1/auth/register
Content-Type: application/json

{
  "nin": "91234567891"
}
```
**Response:** `{ "registrationToken": "abc123..." }`

**Set Email (Step 2):**
```http
POST /api/v1/auth/set-email
Content-Type: application/json

{
  "registrationToken": "abc123...",
  "email": "alice@test.com"
}
```

**Verify Email (Step 3 — existing endpoint):**
```http
POST /api/v1/auth/verify-email
Content-Type: application/json

{
  "email": "alice@test.com",
  "otp": "482915"
}
```

**Setup Credentials (Step 4 — final):**
```http
POST /api/v1/auth/setup-credentials
Content-Type: application/json

{
  "registrationToken": "abc123...",
  "username": "alicej",
  "password": "SecurePass123!"
}
```
**Response:** `AuthResponse` with `accessToken`, `refreshToken`, etc.

**Login (username OR email):**
```http
POST /api/v1/auth/login
Content-Type: application/json

{
  "login": "alice@test.com",
  "password": "SecurePass123!"
}
```

Users can also log in with their chosen username:
```http
{
  "login": "alicej",
  "password": "SecurePass123!"
}
```

**Create Transaction (Escrow):**
```http
POST /api/v1/escrow
Content-Type: application/json
Authorization: Bearer <token>

{
  "sellerId": "guid",
  "amount": 50000.00,
  "currency": "NGN",
  "description": "iPhone 13 Pro Max",
  "timelineDays": 7
}
```

**Create Payment Link:**
```http
POST /api/v1/payment-links
Content-Type: application/json
Authorization: Bearer <token>

{
  "description": "iPhone 13 Pro Max",
  "detailedDescription": "Brand new, sealed box",
  "category": "Electronics",
  "quantity": 1,
  "unitPrice": 500000.00,
  "currency": "NGN",
  "expiresAt": "2026-08-01T00:00:00Z",
  "inspectionWindowHours": 48,
  "buyerPublicId": "PG-ABCD123"
}
```

See `API.md` for the complete reference of all endpoints, request/response schemas, and examples.

---

## 5. Features Inventory

> *Source: features.txt*

1. **Under transaction, new escrow routes to escrow section**
2. **Profile appears as a full page, not a modal**
3. **Single device login enforcement** — users cannot login to more than one device
4. **Generated payment link appears as a modal** with copy and close buttons
5. **Payment link includes buyer details** including thumbnail of profile picture
6. **Product images must be added by seller** before payment link generation
7. **Buyer payment link verification** — paste seller's link/HMAC for verification, accept/reject transaction
8. **Transaction status shows proper labels** (not "Awaiting Funding" combined with "Type" column)
9. **Description category split** — category displayed as gray smaller text above item name
10. **TableView for multi-column layouts** — ensures proper alignment
11. **Active transactions on dashboard** — table format with Item, Seller, Date, Status, Amount
12. **Transaction detail modal** — clickable timeline with green/yellow/gray dots, stage summaries
13. **Dispute button role-aware** — buyers dispute after delivery, sellers dispute after dispatch
14. **Seller "dispatch" button** — renamed from "start delivery", appears after funding
15. **Pending Payment Reminder background service** — sends reminders for unpaid transactions after 24h
16. **Short item name extraction** — only item name shown in list views (no condition notes)
17. **Completed date column** — shows release date for completed transactions
18. **View button** — solid primary color for visibility in transactions table
19. **Paystack test credentials** — usable for testing payments end-to-end
20. **Admin configurations with search and categories** — real-time search, prefix-based grouping
21. **KYC reset from admin** — admin can expire KYC documents and reset user KYC status
22. **Admin user management** — View button visible, Disable text in red
23. **Payment links card alignment** — evenly spaced, large values shortened (e.g. 20.00M)
24. **Configurations restricted to SuperAdmin** — app configuration toggle section
25. **EscrowID auto-generation after KYC** — users get escrowID once KYC is verified
26. **Buyer verification by seller** — seller verifies buyer via escrowID before creating payment link
27. **HMAC-based payment link security** — buyer/seller details in HMAC, verifies intended buyer
28. **NIN-only registration** — Registration requires only NIN. Multi-step flow: NIN → email+OTP verification → username+password setup. FirstName defaults to "User" and LastName to empty string. Registration progress saved to sessionStorage for page refresh resilience.
29. **Password complexity UI** — Real-time validation indicators on the credential setup step (step 4 of 4), showing checkmarks as each criterion is met.
30. **Seller must be KYC-verified to generate payment links** — unverified accounts blocked
31. **NIN verification during registration** — Optional NIN field, +20 KYC points
32. **BVN verification inside user app** — Third verification step, +50 KYC points
33. **Face match / liveness check** — +20 KYC points
34. **Payout bank account setup** — post-BVN verification
35. **Component-based KYC scoring** — NIN=20, Phone=10, FaceMatch=20, BVN=50
36. **Mock test mode** — 5 auto-verify test profiles, mock payment approval
37. **Mock test data** — Memorizable NINs (91234567891-5), BVNs (22123456781-5), phones (09012345671-5)
38. **Inline field-level validation errors** — Errors appear beneath each form input
39. **Clear device binding from admin** — Admin can reset a user's device binding
40. **Seller/Buyer contact info in transaction detail** — Circular thumbnails, trust scores
41. **Password reveal toggle** — Eye icon in password fields toggles visibility
42. **Login with username OR email** — The login `login` field accepts either an email address or a username
43. **Registration progress persistence** — Multi-step registration state saved to `sessionStorage`, auto-resumed on page refresh with stale-token auto-clear
44. **Dev startup script** — Use `bash scripts/start-dev.sh` to auto-kill stale dotnet processes, rebuild, and start both User API (port 5001) and Admin API (port 5002). Prevents "address already in use" and "old code serving stale endpoints" issues.
45. **Stale server process troubleshooting** — If registration returns "email is invalid" or other validation errors for fields that no longer exist (e.g. Email, FirstName), the old server process is still running. Use `bash scripts/start-dev.sh` which auto-kills stale processes, or manually kill via `taskkill /f /im dotnet.exe`. The new `RegisterRequest` DTO only accepts `nin` and `deviceId` — no email/password fields.

---

## 6. Sprint Plan & Completion Status

> *Source: SPRINT_PLAN.md*

### Sprint Summary

| Sprint | Focus | Stories | Complete |
|--------|-------|---------|----------|
| 1 | Foundation & Core Infrastructure | 14 | **100%** |
| 2 | Identity & Auth | 10 | **100%** |
| 3 | Escrow Engine & Transactions | 9 | **100%** |
| 4b | Payment Links & Fee Model | 10 | **100%** |
| 5 | KYC, Trust & Fraud | 20 | **100%** |
| 6 | Disputes, Notifications & Real-time | 14 | **100%** |
| 7 | Admin Portal & Audit | 10 | **100%** |
| 8 | Testing, Security & Polish | 15 | **100%** |
| 9 | Production Readiness | 12 | **100%** |
| 10 | Mobile Phase 1: Scaffold & Auth | 12 | **100%** |
| 11 | Mobile Phase 2: Core Screens | 15 | **100%** |
| 12 | Mobile Phase 3: Admin, Real-time & Polish | 11 | **100%** |

**Overall: 114/114 backend stories (100%) | 38/38 mobile stories (100%)**

### Recent UX Improvements (July 17-20, 2026)

| # | Change | Details |
|---|--------|---------|
| 1 | **Timeline Redesigned** | Chained-dot timeline: green dots for completed, pulsing gold for active, gray for future. Each dot clickable with stage details. |
| 2 | **Dispute Button Role-Aware** | Buyers can only dispute after delivery; sellers can only dispute after dispatch. |
| 3 | **Start Delivery → Dispatch** | Renamed for clarity. |
| 4 | **Fixed Confirm/Release Buttons** | Frontend conditions were swapped vs backend. |
| 5 | **User Dashboard Active Transactions Table** | Converted from flexbox to proper `<table>` with aligned columns. |
| 6 | **Admin Dashboard Active Transactions Table** | 6-column table with clickable rows. |
| 7 | **Short Item Name Extraction** | `parseDescription()` utility extracts clean item name. |
| 8 | **Completed Date Column** | Added to user transactions list. |
| 9 | **Admin KYC Reset** | Admin can expire user's KYC documents. |
| 10 | **Admin Configuration Search & Categories** | Real-time search with prefix-based grouping. |
| 11 | **NIN-Only Registration** | NIN-only initial step, then email+OTP verification, then username+password setup. Login accepts username OR email. |
| 12 | **KYC Component Scoring** | NIN=20, Phone=10, FaceMatch=20, BVN=50. |

---

## 7. Project Completion Report

> *Source: PROJECT_COMPLETION_REPORT.md*

### Infrastructure Fixes (July 14, 2026)

| # | Issue | Resolution |
|---|-------|-----------|
| 1 | `Directory.Build.props` missing `<TargetFramework>` | Added `<TargetFramework>net10.0</TargetFramework>` |
| 2 | `PayGuard.User.slnx` missing `PayGuard.AdminApi` | Added reference to User solution |
| 3 | NuGet file lock on test DLL | Resolved by `dotnet build-server shutdown` |
| 4 | No mobile dev setup guide | Created `DEV_SETUP.md` |
| 5 | No QA test plan | Created `QA_TEST_PLAN.md` |

### Bug Fixes

| # | Bug | Root Cause | Fix |
|---|-----|-----------|-----|
| 1 | Login always fails | `RequireConfirmedEmail = true` causes `CanSignInAsync` to return `NotAllowed` | Set `RequireConfirmed*` to `false` |
| 2 | All `[Authorize]` endpoints return 401 | `AddIdentity()` registers the `Identity.Application` cookie scheme and overrides the JWT Bearer default | Re-register JWT Bearer (`DefaultScheme`/`Authenticate`/`Challenge`) after `AddIdentityModule` on **both** `PayGuard.Web` and `PayGuard.AdminApi` **(fixed 2026-09-01)** |
| 3 | Password regex rejects valid passwords | Zero-length lookahead matches | Added `.*$` to force consuming match |
| 4 | Device registration 500 | Stale migration record | `CREATE TABLE IF NOT EXISTS` on startup |

---

## 8. Event-Driven Architecture

> *Source: ARCHITECTURE.md*

### RabbitMQ Event Bus

Events are published to a `payguard.events` topic exchange with the routing key pattern `{source}.{eventType}`.

**Exchange Configuration:**
- Name: `payguard.events`
- Type: `topic`
- Delivery: Persistent messages
- Dead-letter: Failed messages routed to retry queue

**Published Events:**

| Event | Routing Key | Payload | Publisher |
|-------|------------|---------|-----------|
| Transaction Created | `transaction.created` | TransactionEventMessage | EscrowService |
| Transaction Funded | `transaction.funded` | TransactionEventMessage | EscrowService |
| Transaction Released | `transaction.released` | TransactionEventMessage | EscrowService |
| Payment Link Created | `payment-link.created` | PaymentLinkEventMessage | PaymentLinkService |
| Payment Link Paid | `payment-link.paid` | PaymentLinkEventMessage | PaymentLinkService |
| Payment Link Expired | `payment-link.expired` | PaymentLinkEventMessage | Expiry Service |

**Consumers:**

| Consumer | Subscribes To | Action |
|----------|--------------|--------|
| `TransactionEventConsumer` | `transaction.#` | Sends in-app notifications on state changes |
| `PaymentLinkEventConsumer` | `payment-link.#` | Sends in-app notifications for payment link events |

### Idempotency

- **Webhooks:** Redis key `webhook:{eventId}` with 24h TTL prevents duplicate processing
- **Payment Verification:** Redis cache prevents re-verification of already verified payments

---

## 9. Security Architecture

> *Source: ARCHITECTURE.md*

### Authentication & Authorization

```
Request → Rate Limiting → JWT Validation → Authorization Policy → Controller
```

| Layer | Technology | Details |
|-------|-----------|---------|
| Authentication | JWT Bearer Token | Configurable expiry, `jti` + `scope` claims |
| Authorization | Role + Policy-based | 5 admin roles, 10 authorization policies |
| Rate Limiting | Built-in .NET 10 | 6 policies (Global, Auth, Admin, PayLink, Webhook, Auth-specific) |
| Token Blacklist | Redis `OnTokenValidated` | Milliseconds-level revocation |
| Step-up Auth | Redis OTP + Short-lived token | Required for financial mutations |

### Security Middleware Stack

```csharp
app.UseSecurityHeaders();          // CSP, X-Frame-Options, etc.
app.UseExceptionHandling();        // Structured error responses
app.UseRequestLogging();           // Serilog request logging
app.UseVpnDetection();             // VPN/proxy detection
app.UseAuthentication();           // JWT authentication
app.UseAuthorization();            // Role/policy authorization
app.UseAdminRestriction();         // Admin endpoints → localhost/VPN only
app.UseAuditLogging();             // POST/PUT/DELETE/PATCH audit
```

### Protected Operations

Operations requiring **step-up authentication** (OTP verification within last 5 minutes):
- `POST /api/v1/escrow/{id}/release`
- `POST /api/v1/escrow/{id}/dispute`
- `POST /api/v1/escrow/{id}/auto-release`
- `POST /api/v1/dispute/{transactionId}` (open a dispute)
- `POST /api/v1/payments/virtual-account/deactivate`
- `POST /api/v1/auth/change-password`

> `POST /api/v1/escrow/{id}/cancel` does **not** require step-up (cancelling returns funds
to the buyer); the earlier list here was wrong on that point. The `POST /api/wallet/*`
endpoints were removed and no longer exist.

---

## 10. Infrastructure

> *Source: ARCHITECTURE.md*

### Docker Services

| Service | Image | Ports | Health Check |
|---------|-------|-------|-------------|
| PostgreSQL | `postgres:16-alpine` | 5432 | `pg_isready` |
| Redis | `redis:7-alpine` | 6379 | `PING` |
| RabbitMQ | `rabbitmq:3-management-alpine` | 5672, 15672 | `rabbitmq-diagnostics` |
| MinIO | `minio/minio:latest` | 9000, 9001 | `curl /minio/health/live` |

### Production Infrastructure

| Service | Managed Provider | Config |
|---------|-----------------|--------|
| PostgreSQL | Supabase (IPv4 Session Pooler) | Pool size: 20, Command timeout: 30s |
| Redis | Upstash | TLS enabled, Connect timeout: 5s |
| RabbitMQ | CloudAMQP | Heartbeat: 60s, Auto-recovery: 10s |
| Object Storage | Supabase Storage (S3-compatible) | TLS enabled, Auto-create buckets |

### Monitoring Stack

| Component | Tool | Purpose |
|-----------|------|---------|
| Application Metrics | OpenTelemetry | ASP.NET Core, HttpClient, Runtime, Kestrel, EF Core |
| Tracing | OpenTelemetry (OTLP) | Distributed tracing, sample rate 0.1 |
| Structured Logging | Serilog + Seq | Centralized log aggregation |
| Health Checks | ASP.NET Core Health Checks | PostgreSQL, Redis, RabbitMQ, MinIO |

---

## 11. UI/UX Design System

> *Source: ARCHITECTURE.md, design-UI.txt*

### Core Design Philosophy

- **Absolute Trust** — Every screen answers: Where is my money? Who controls it? What happens next?
- **Financial Security** — Never prioritize aesthetics over clarity
- **Transparency** — Always explain where funds are, deadlines, and consequences of inaction
- **Premium Experience** — Minimal, clean, high whitespace, professional fintech

### Color System

| Token | Hex | Usage |
|-------|-----|-------|
| Deep Trust Navy | `#0A2540` | Navigation, headers, brand, primary text |
| Accent Indigo | `#635BFF` | Primary CTA, active states, highlights |
| Success Green | `#00C853` | Funds secured, completed escrow, verification success |
| Warning Amber | `#F59E0B` | Awaiting response, deadline approaching |
| Danger Red | `#FF3B30` | Dispute, failed payment, errors |
| Escrow Purple | `#7C3AED` | Locked funds, funds in escrow |

### Typography

- **Primary Font:** Inter (alternative: SF Pro Display)
- **Weights:** 400 Regular, 500 Medium, 600 SemiBold, 700 Bold
- **Scale:** 48 (Display) → 12 (Small)

---

## 12. Trust & Security Architecture

> *Source: ARCHITECTURE.md, trust.txt*

### OTP Security Architecture

- **Cryptographic Device Binding** — Key pair generated on registration, OTP payloads signed by device's private key
- **Time-Based Network Fingerprinting** — Cryptographic hash of network state tied to voice OTP
- **Voice-to-UI Channel Binding** — Voice says code + app shows matching word (prevents vishing)
- **Push-to-Voice Step-Up** — Voice calls require valid JWT + push notification approval on registered device

### Trust Score Formula

```
Final Score = (Base Score × Volume Modifier) - Dispute Penalty
```

**Color Ring Visualization:**
| Score Range | Color | Message |
|-------------|-------|---------|
| 0-39 | Red | CRITICAL: Trading profile doesn't match transaction value |
| 40-74 | Yellow | NOTICE: Reliable for small trades |
| 75-100 | Green | VERIFIED: Proven track record |

---

## 13. Feature Requirements

> *Source: ARCHITECTURE.md, feature.txt*

### 13.1 Fee Visibility Before Generation

When a seller types in an amount, the dashboard must instantly show:
```
Item Price:       ₦500,000
Platform Fee (1%): -₦5,000
Your Payout:       ₦495,000
```

### 13.2 Payment Link as Contract Creator

Required fields (enforced by backend):
- **Category** (e.g., Electronics, Fashion, Services)
- **Detailed Description** (e.g., "Used iPhone 14, 128GB, Battery Health 85%")
- **Inspection Window** (hours/days the buyer has to check the item before auto-release)

### 13.3 Transaction List Views

All transaction list views use a shared `parseDescription()` utility:

```javascript
function parseDescription(desc) {
    // Returns { category, text, shortText }
    // Example: "[Electronics] iPhone 13 Pro Max — Excellent condition"
    //   → shortText: "iPhone 13 Pro Max"
    //   → text: "iPhone 13 Pro Max — Excellent condition"
    //   → category: "Electronics"
}
```

---

## 14. Mock Test Mode

> *Source: API.md, features.txt*

### 14.1 Activation

The app runs in mock mode when Paystack:SecretKey and/or Prembly:SecretKey are empty, null, or contain the substring "mock" or "test" (case-insensitive).

| Condition | Mock Mode Activated |
|-----------|-------------------|
| Secret key is empty/null | Yes |
| Secret key contains "mock" (case-insensitive) | Yes |
| Secret key contains "test" (case-insensitive) | Yes |

### 14.2 What Mock Mode Affects

| Component | Behavior |
|-----------|----------|
| `PremblyIdentityAdapter` | Returns mock success for known test profiles; face match auto-passes |
| `PaystackClient` | Returns mock success for all payment operations |

### 14.3 Test Profiles

These are the profiles in `src/PayGuard.Shared/MockData/MockProfiles.cs`. The mock providers select
one by the **last digit** of the identifier presented: last digit 0 or 5 → profile 1, 1 or 6 →
profile 2, and so on. So a NIN ending in 1 resolves to Chiamaka Eze.

| # | Name | NIN | BVN | Phone | Email | Password |
|---|------|-----|-----|-------|-------|----------|
| 1 | Adebayo Okafor | 12345678910 | 22345678910 | 08011111111 | adebayo.okafor@test.com | PayGuard2024! |
| 2 | Chiamaka Eze | 12345678921 | 22345678921 | 08022222222 | chiamaka.eze@test.com | PayGuard2024! |
| 3 | Emeka Okonkwo | 12345678932 | 22345678932 | 08033333333 | emeka.okonkwo@test.com | PayGuard2024! |
| 4 | Funmilayo Balogun | 12345678943 | 22345678943 | 08044444444 | funmilayo.balogun@test.com | PayGuard2024! |
| 5 | Ibrahim Musa | 12345678954 | 22345678954 | 08055555555 | ibrahim.musa@test.com | PayGuard2024! |

The password is `PayGuard2024!` because the Identity policy requires at least 12 characters
(`IdentityOptions.Password.RequiredLength = 12`) — the older `Test@123` in this table could never
be set, so these accounts could not be created with it. Accounts are also device-bound: log in with
the deviceId that registered them.

### 14.4 Test Bank Accounts

| # | Account Number | Bank Code | Resolved Name |
|---|---------------|-----------|---------------|
| 1 | 0123456789 | 011 | MOCK ACCOUNT HOLDER |
| 2 | 0234567890 | 058 | MOCK ACCOUNT HOLDER |
| 3 | 0345678901 | 033 | MOCK ACCOUNT HOLDER |
| 4 | 0456789012 | 044 | MOCK ACCOUNT HOLDER |
| 5 | 0567890123 | 011 | MOCK ACCOUNT HOLDER |

### 14.5 Unit Test Coverage

- **37 tests** — PremblyIdentityAdapter mock mode (constructor, BVN, NIN, face match, health, edge cases)
- **25 tests** — PaystackClient mock mode (initialize, verify, resolve account, transfer, verify transfer)
- **10 tests** — `RealStackGovernanceTests`: config-governance, token-blacklist and migration-schema behaviour against **real Postgres and Redis**. Opt-in (`PAYGUARD_TEST_REAL_STACK=true`), run by the `admin-build-test` CI job, and skipped in the default hermetic run. Together with `EscrowRepositoryTests.Update_SavesChanges` (needs a live Postgres transaction) these are the 11 skips in the default matrix.

---

> **Document Version:** 1.1
> **Last Updated:** September 21, 2026 — see `PAYGUARD_MASTER_REFERENCE.md` and `PROJECT_HEALTH_AUDIT.md` for verification results.
> **See Also:** `PAYGARD_SETUP_AND_OPS.md` | `PAYGARD_SPECIFICATIONS.md` | `PAYGARD_ARCHIVED_MAUI.md`
