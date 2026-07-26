# PayGuard Architecture

> **Comprehensive architecture overview of the PayGuard escrow platform**

---

## Table of Contents

1. [Architecture Overview](#1-architecture-overview)
2. [Modular Monolith Pattern](#2-modular-monolith-pattern)
3. [Module Deep Dives](#3-module-deep-dives)
4. [F# Integration](#4-f-integration)
5. [Event-Driven Architecture](#5-event-driven-architecture)
6. [Security Architecture](#6-security-architecture)
7. [Data Flow Patterns](#7-data-flow-patterns)
8. [Infrastructure](#8-infrastructure)
9. [Cross-Cutting Concerns](#9-cross-cutting-concerns)
10. [Glossary](#10-glossary)

---

## 1. Architecture Overview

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
│  │ Auth   │ │ Escrow │ │ Wallet │ │Payment │ │  KYC   │ │Disp. │  │
│  │Module  │ │Module  │ │Module  │ │Module  │ │Module  │ │Module│  │
│  └────────┘ └────────┘ └────────┘ └────────┘ └────────┘ └──────┘  │
│  ┌────────┐ ┌────────┐ ┌────────────────┐ ┌──────────────────┐   │
│  │ Notif. │ │ Admin  │ │ SignalR Hubs   │ │ F# Integration   │   │
│  │Module  │ │Module  │ │ (Real-time)    │ │ (Escrow + Fraud)  │   │
│  └────────┘ └────────┘ └────────────────┘ └──────────────────┘   │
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

---

## 2. Modular Monolith Pattern

### Module Structure

Each C# module follows the same structure:

```
PayGuard.{ModuleName}/
├── Domain/          # Entities, value objects, enums, aggregates
├── Application/     # DTOs, commands, queries, interfaces
└── Infrastructure/  # Repositories, services, DbContext, EF config
```

### Dependency Injection Registration

Modules register themselves via static extension methods called from `Program.cs`:

```csharp
// Program.cs
builder.Services.AddIdentityModule(builder.Configuration);
builder.Services.AddEscrowModule(builder.Configuration);
builder.Services.AddWalletModule(builder.Configuration);
// ...
```

Each method uses the `Module` suffix convention:

```csharp
public static class DependencyInjection
{
    public static IServiceCollection AddEscrowModule(
        this IServiceCollection services, IConfiguration config)
    {
        services.AddDbContext<EscrowDbContext>(options => ...);
        services.AddScoped<IEscrowRepository, EscrowRepository>();
        services.AddScoped<EscrowService>();
        return services;
    }
}
```

### Module Boundaries

| Module | Schema | Owns | Depends On |
|--------|--------|------|------------|
| Identity | `identity` | Users, roles, JWT, OTP | None |
| Escrow | `escrow` | Transactions, events | Identity, F# EscrowEngine |
| Wallet | `wallet` | Balances, transfers | Identity |
| Payments | `payments` | Payments, payment links, virtual accounts | Escrow, Wallet |
| KYC | `kyc` | KYC documents | Identity, MinIO (file storage) |
| Dispute | `dispute` | Disputes, evidence, messages | Escrow, KYC, MinIO |
| Notifications | `notifications` | Notifications, preferences, devices | Identity |
| Admin | `admin` | Audit logs, system config | All modules |

### Communication Between Modules

1. **Direct method calls** — Synchronous intra-process calls for operations requiring immediate consistency
2. **RabbitMQ event bus** — Asynchronous event propagation for cross-module side effects
3. **SignalR** — Real-time push to connected clients

```
┌──────────┐     Direct Call     ┌──────────┐
│  Escrow  │ ──────────────────► │  Wallet  │
│  Service │                     │  Service │
└────┬─────┘                     └──────────┘
     │
     │ RabbitMQ Event
     ▼
┌──────────┐     ┌──────────────┐
│  Notif.  │     │  Transaction │
│  Service │     │  Event Cons. │
└──────────┘     └──────────────┘
```

---

## 3. Module Deep Dives

### 3.1 Identity Module

**Purpose:** User authentication, registration, session management, and security.

**Key Components:**
- `AuthService` — Register, login, refresh, OTP, password reset
- `ApplicationUser` — Extends `IdentityUser<Guid>` with KYC status, trust score, verification flags
- `RedisTokenBlacklistService` — JWT token revocation via Redis
- `RedisStepUpService` — Step-up authentication for high-risk operations

**Security Features:**
- Password hashing via ASP.NET Core Identity
- JWT with `jti`, `scope` claims
- Token blacklist checked on every authenticated request (`OnTokenValidated` event)
- Step-up authentication for financial mutations
- Account lockout after 5 failed attempts
- Email enumeration prevention (always returns success on forgot-password)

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
```
1. Buyer creates transaction (Created)
2. Buyer funds via Paystack (AwaitingFunding → Funded)
3. Seller ships goods (Funded → InProgress)
4. Buyer receives goods (InProgress → Delivered)
5. Buyer confirms satisfaction OR auto-release (Delivered → Released)
6. Seller receives funds (Released → Wallet credited)
```

### 3.3 Wallet Module

**Purpose:** User wallet management — balances, transfers, and transaction history.

**Key Components:**
- `WalletService` — Credit, debit, transfer, freeze, unfreeze, close, withdraw
- `WalletRepository` — Wallet and transaction persistence
- `RedisDistributedLockService` — Prevents concurrent debit/transfer operations

**Design Decisions:**
- Auto-creates wallet on user registration (NGN default)
- Currency validation on all operations
- Distributed locks prevent race conditions on financial operations
- Admin freeze/unfreeze for compliance

### 3.4 Payments Module

**Purpose:** Paystack payment integration, payment links, virtual accounts.

**Key Components:**
- `PaymentService` — Initialize, verify, webhook handling, virtual accounts
- `PaymentLinkService` — Payment link CRUD, analytics, fee calculation
- `PaystackClient` — HTTP client with Polly retry policy (3 retries, exponential backoff)
- `VirtualAccountService` — Paystack DVA (Dedicated Virtual Account) management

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

**Purpose:** Identity verification document management.

**Key Components:**
- `KYCService` — Document submission, review, resubmission, expiry
- `MinioObjectStorageService` — File upload/download via S3-compatible API
- `KycDocumentExpiryService` — Background service marking expired documents

**Document Types:**
- National ID (NIN slip)
- International Passport
- Driver's License
- Voter's Card
- Utility Bill
- Business Registration

**KYC Status State Machine:**
```
NotSubmitted → Pending (submitted) 
    ├── Verified (admin approved)  →  TrustScore +10
    └── Rejected (admin rejected)  →  TrustScore -10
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

**Dispute Evidence:**
- File upload via MinIO (10MB max, JPEG/PNG/WebP/PDF/TXT)
- Text-based evidence descriptions
- Threaded messages between buyer, seller, and admin

### 3.7 Notifications Module

**Purpose:** Notification storage, delivery, and user preferences.

**Key Components:**
- `NotificationService` — Send, list, mark-read, preferences
- `NotificationDigestService` — Daily/weekly digest of unread notifications
- `DeviceTokenRepository` — FCM push notification token registration
- FirebasePushService — Push notification delivery via Firebase Cloud Messaging

**Notification Channels:**
- In-app (SignalR real-time delivery)
- Email (via Mailgun or ILogger fallback)
- SMS (via Termii or ILogger fallback)
- Push (via Firebase Cloud Messaging)

### 3.8 Admin Module

**Purpose:** Admin dashboard, audit logging, and system configuration.

**Key Components:**
- `AdminService` — Audit log querying, system configuration management
- `DashboardService` — Metrics, trends, SLA tracking, sidebar counts
- `AuditLoggingMiddleware` — Automatic request auditing (POST/PUT/DELETE/PATCH)

**Admin Role Hierarchy:**
| Role | Permissions |
|------|------------|
| SuperAdmin | Full access, including admin management |
| Admin | Disputes, users, escrows, transactions |
| SupportAgent | View escrows, basic support |
| FraudAnalyst | View transactions, flag accounts |
| Viewer | Read-only dashboard |

---

## 4. F# Integration

### F# Escrow Engine (`PayGuard.EscrowEngine`)

A pure functional state machine implemented in F# using discriminated unions.

**State Representation:**
```fsharp
type EscrowState =
    | Created
    | AwaitingFunding
    | Funded
    | InProgress
    | Delivered
    | Released
    | Cancelled
    | Refunded
    | Disputed of DisputePayload
    | Resolved of DisputeResolution
```

**Transition Function:**
```fsharp
let applyTransition (state: EscrowState) (transition: Transition) : Result<EscrowState, TransitionError>
```

**Key Properties:**
- **Type-safe** — Invalid transitions are compile-time errors
- **Pure** — No side effects, no exceptions
- **Testable** — 21 unit + property-based tests via FsCheck
- **C# bridge** — `applyTransitionByCode` exposes status codes for C# consumption

### F# Fraud Detection (`PayGuard.Fraud`)

A scoring engine that analyzes transaction patterns for fraud indicators.

**Scoring Factors:**
- Transaction amount vs. historical average
- Transaction velocity (frequency per time window)
- IP geolocation mismatch
- Device fingerprint anomalies
- Known fraud patterns

**Integration Point:**
```csharp
// Called by EscrowService on create, fund, and release
var fraudResult = _fraudDetection.Analyze(transaction);
// Returns pipe-delimited result: Score|Level|Reasons
// Score ≥ 50 → blocks the operation
```

---

## 5. Event-Driven Architecture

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
- **Distributed Locks:** Redis lock on transaction/wallet operations prevents concurrent mutations
- **Payment Verification:** Redis cache prevents re-verification of already verified payments

---

## 6. Security Architecture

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
// Pipeline order in Program.cs:
app.UseSecurityHeaders();          // CSP, X-Frame-Options, etc.
app.UseExceptionHandling();        // Structured error responses
app.UseRequestLogging();           // Serilog request logging
app.UseVpnDetection();             // VPN/proxy detection
app.UseAuthentication();           // JWT authentication
app.UseAuthorization();            // Role/policy authorization
app.UseAdminRestriction();         // Admin endpoints → localhost/VPN only
app.UseAuditLogging();             // POST/PUT/DELETE/PATCH audit
```

### Security Features

| Feature | Implementation |
|---------|---------------|
| **CSP Headers** | `default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline' https://fonts.googleapis.com; font-src 'self' https://fonts.gstatic.com` |
| **Input Sanitization** | Strips XSS vectors from string inputs (script tags, event handlers, javascript: URIs) |
| **Request Size Limit** | 10MB on file upload endpoints; 30MB global Kestrel limit |
| **CORS** | Config-driven; dev mode allows all origins; production restricted to configured domains |
| **VPN Detection** | ipapi.co API with Redis caching; step-up trigger for flagged sessions |
| **HMAC Validation** | Paystack webhook signature verified via SHA-256 HMAC |
| **Email Enumeration Prevention** | Always returns success on forgot-password |

### Protected Operations

Operations requiring **step-up authentication** (OTP verification within last 5 minutes):
- `POST /api/transactions/{id}/release`
- `POST /api/transactions/{id}/cancel`
- `POST /api/transactions/{id}/dispute`
- `POST /api/transactions/{id}/auto-release`
- `POST /api/wallet/transfer`
- `POST /api/wallet/withdraw`
- `POST /api/payments/virtual-account/deactivate`

---

## 7. Data Flow Patterns

### Escrow Transaction Flow (Happy Path)

```
┌────────┐    ┌────────┐    ┌──────────┐    ┌────────┐    ┌────────┐    ┌────────┐
│Buyer   │    │ Escrow │    │Payments  │    │ Wallet │    │ Rabbit │    │ Notif. │
│Controller│  │ Service │    │ Service  │    │Service │    │  MQ    │    │Service │
└───┬────┘    └───┬────┘    └────┬─────┘    └───┬────┘    └───┬────┘    └───┬────┘
    │              │              │              │              │              │
    │  1. Create   │              │              │              │              │
    │─────────────►│              │              │              │              │
    │              │  2. Publish  │              │              │              │
    │              │──────────────│──────────────│─────────────►│              │
    │              │              │              │              │  3. Notify   │
    │              │              │              │              │─────────────►│
    │  4. OK       │              │              │              │              │
    │◄─────────────│              │              │              │              │
    │              │              │              │              │              │
    │  5. Initialize Payment      │              │              │              │
    │────────────────────────────►│              │              │              │
    │              │              │  6. Paystack │              │              │
    │              │              │   API Call   │              │              │
    │  7. Auth URL │              │              │              │              │
    │◄────────────────────────────│              │              │              │
    │              │              │              │              │              │
    │  8. User pays via Paystack popup/redirect                    │              │
    │                                                                │              │
    │  9. Paystack Webhook        │              │              │              │
    │              │◄─────────────│              │              │              │
    │              │              │              │              │              │
    │              │ 10. Fund     │              │              │              │
    │              │ Transaction  │              │              │              │
    │              ├───► F# State │              │              │              │
    │              │    Machine   │              │              │              │
    │              │◄─────────────│              │              │              │
    │              │              │              │              │              │
    │              │              │ 11. Credit   │              │              │
    │              │──────────────│──────────────►              │              │
    │              │              │              │              │              │
    │              │ 12. Publish  │              │              │              │
    │              │──────────────│──────────────│─────────────►│              │
    │              │              │              │              │ 13. Notify   │
    │              │              │              │              │─────────────►│
```

### Payment Link Creation & Redemption

```
Seller                          API                         Buyer
  │                              │                            │
  │──► POST /api/v1/payment-links│                            │
  │    (description, qty, price) │                            │
  │◄── { shareUrl: "/pay/{token}"}                            │
  │                              │                            │
  │  Shares URL via email/SMS   │                            │
  │                              ├─────────────────────────── │
  │                              │  Opens /pay/{token}        │
  │                              │◄── Landing Page ──────────►│
  │                              │  Shows item + price        │
  │                              │                            │
  │                              │  POST /{token}/redeem      │
  │                              │◄───────────────────────────│
  │                              │  Creates escrow txn        │
  │                              ├──── Redirect to payment ──►│
  │                              │                            │
  │                              │  Paystack popup/redirect   │
  │                              │◄───────────────────────────│
  │                              │  Webhook → Fund escrow     │
  │                              │                            │
```

---

## 8. Infrastructure

### Docker Services

| Service | Image | Ports | Health Check |
|---------|-------|-------|-------------|
| PostgreSQL | `postgres:16-alpine` | 5432 | `pg_isready` |
| Redis | `redis:7-alpine` | 6379 | `PING` |
| RabbitMQ | `rabbitmq:3-management-alpine` | 5672, 15672 | `rabbitmq-diagnostics check_port_connectivity` |
| MinIO | `minio/minio:latest` | 9000, 9001 | `curl /minio/health/live` |

### Production Infrastructure

| Service | Managed Provider | Config |
|---------|-----------------|--------|
| PostgreSQL | Supabase (IPv4 Session Pooler) | Pool size: 20, Command timeout: 30s, Retry: 3 |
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
| Alerts | Configurable thresholds | Error rate >10/5min, P95 latency >5s |

### CI/CD Pipeline

```yaml
# .github/workflows/ci.yml — GitHub Actions
steps:
  - setup-dotnet
  - restore dependencies
  - build (TreatWarningsAsErrors=true)
  - test (XPlat Code Coverage)
  - report coverage (ReportGenerator)
```

---

## 9. Cross-Cutting Concerns

### Error Handling

- **Domain Errors:** `Result<T>` pattern — never throw exceptions for expected failures
- **API Errors:** Structured `ErrorResponse` with message + status code
- **Unexpected Errors:** `ExceptionHandlingMiddleware` maps to proper HTTP status codes
- **Validation:** FluentValidation auto-validation returns 400 with field-level errors

### Logging

- **Structured:** Serilog with message templates, not string interpolation
- **Context:** Correlation IDs, user IDs, transaction references
- **Levels:** Warning for expected failures, Error for unexpected, Information for state changes

### Audit Trail

- **Automatic:** `AuditLoggingMiddleware` logs all POST/PUT/DELETE/PATCH operations
- **Manual:** `AdminService.LogAdminActionAsync()` for admin-initiated operations
- **Immutable:** Audit logs are append-only; no delete/update operations

---

## 10. Glossary

| Term | Definition |
|------|------------|
| **Escrow** | Financial arrangement where funds are held by a third party until conditions are met |
| **Modular Monolith** | Single deployment unit with clearly separated module boundaries |
| **Clean Architecture** | Architectural pattern with concentric layers: Domain → Application → Infrastructure |
| **Result\<T\>** | Discriminated union representing success (with value) or failure (with error message) |
| **SignalR** | ASP.NET Core library for real-time web functionality (WebSocket, Server-Sent Events) |
| **FluentValidation** | Library for building strongly-typed validation rules |
| **OpenTelemetry** | Observability framework for generating, capturing, and exporting telemetry data |
| **Paystack** | Nigerian payment gateway supporting cards, bank transfers, USSD, and virtual accounts |
| **DVA** | Dedicated Virtual Account — Paystack feature for assigning unique bank account numbers |
| **KYC** | Know Your Customer — identity verification process |
| **Trust Score** | 0-100 rating based on transaction history, KYC status, account age, and dispute history |
| **Step-Up Auth** | Secondary authentication (OTP) required for high-risk operations |
| **HMAC** | Hash-based Message Authentication Code — used for webhook signature verification |

---

---

## 11. UI/UX Design System

> **Source:** `design-UI.txt` — Premium enterprise-grade design philosophy

The following design system is inspired by Stripe Dashboard, Wise, Revolut, Linear, Apple Wallet, and Notion.

### 11.1 Core Design Philosophy

The application must communicate:

- **Absolute Trust** — Every screen answers: Where is my money? Who controls it? What happens next?
- **Financial Security** — Never prioritize aesthetics over clarity
- **Transparency** — Always explain where funds are, deadlines, and consequences of inaction
- **Premium Experience** — Minimal, clean, high whitespace, professional fintech

### 11.2 Color System

| Token | Hex | Usage |
|-------|-----|-------|
| Deep Trust Navy | `#0A2540` | Navigation, headers, brand, primary text |
| Accent Indigo | `#635BFF` | Primary CTA, active states, highlights, focus states |
| Success Green | `#00C853` | Funds secured, completed escrow, verification success |
| Warning Amber | `#F59E0B` | Awaiting response, deadline approaching |
| Danger Red | `#FF3B30` | Dispute, failed payment, errors |
| Escrow Purple | `#7C3AED` | Locked funds, funds in escrow |
| Background | `#FFFFFF` / `#F8FAFC` | Primary + secondary backgrounds |
| Border | `#E5E7EB` | Subtle borders |
| Text | `#0A2540` / `#64748B` | Primary + secondary text |

### 11.3 Typography

- **Primary Font:** Inter (alternative: SF Pro Display)
- **Weights:** 400 Regular, 500 Medium, 600 SemiBold, 700 Bold
- **Scale:** 48 (Display) → 12 (Small), line height 120% headings / 150% body

### 11.4 Spacing & Layout

- **8-point grid:** 4, 8, 12, 16, 20, 24, 32, 40, 48, 56, 64, 80, 96
- **Border Radius:** Inputs/Buttons 14px, Cards 20px, Modal 28px, Bottom Sheet 32px
- **Shadows:** Small `0 2px 8px rgba(0,0,0,.05)`, Medium `0 6px 24px rgba(0,0,0,.08)`, Large `0 12px 40px rgba(0,0,0,.12)`
- **Grid:** Mobile 4-col (16px margins), Tablet 8-col, Desktop 12-col

### 11.5 Navigation

- **Mobile Bottom Nav:** Dashboard, Transactions, Wallet, Messages, Profile + FAB (Start Escrow)
- **Desktop Sidebar:** Dashboard, Escrows, Wallet, Contracts, Payments, Disputes, Messages, Notifications, Settings

### 11.6 Escrow Timeline Requirements

Every escrow must show a complete visual timeline:
```
Created → Buyer Funded → Funds Held → Seller Accepted → Work Started
→ Delivered → Buyer Review → Funds Released → Completed
```
If disputed:
```
Delivered → Dispute Opened → Evidence Submitted → Mediator Review → Decision → Released
```
Each step must include timestamp, responsible party, notes, and attachments.

### 11.7 Transaction Card Requirements

Every escrow card must display: Buyer, Seller, Amount, Currency, Status, Progress, Deadline, Risk Indicator, Action Required, Open Button.

### 11.8 Microinteractions

- **Funding:** Money animates into lock icon
- **Release:** Lock opens, funds animate into wallet
- **Verification:** Shield animation
- **Dispute:** Card changes to warning color, timeline updates immediately
- **Duration:** 150-300ms spring easing only, no excessive bouncing

### 11.9 Accessibility

- WCAG AA minimum (contrast ratio 4.5:1)
- Touch targets 48x48 minimum
- Screen reader support, keyboard navigation, dynamic font scaling, reduced motion
- Color should never be the only indicator of status

### 11.10 Empty States

Every empty screen must include: illustration, explanation, primary CTA, secondary CTA. Never show blank pages.

### 11.11 Security UX

- Biometric login, PIN verification, device verification
- Multi-factor authentication, session timeout, fraud detection, audit log

---

## 12. Trust & Security Architecture

> **Source:** `trust.txt` — OTP security, trust score calculation, and fraud ring visualization

### 12.1 OTP Security Architecture

To defend against compromised/reverse-engineered apps intercepting OTPs:

#### 12.1.1 Cryptographic Device Binding
- When a user registers, generate a cryptographic key pair (Public/Private) using the phone's hardware security module (Android Keystore / iOS Keychain)
- When entering OTP, the MAUI app signs the OTP payload with the device's private key
- Backend rejects OTPs not signed by the registered hardware key

#### 12.1.2 Time-Based Network Fingerprinting
- Capture a cryptographic hash of the user's network state (IP range, ISP, location)
- Backend ties the generated Voice-OTP to that specific network fingerprint
- If OTP submission comes from a different IP range or known VPN, the transaction is locked

#### 12.1.3 Voice-to-UI Channel Binding
- When WiFicall.ng calls the user, the voice says: "Your code is 5082. Please verify that your app screen shows the word 'BLUEBERRY'. "
- Simultaneously, the MAUI screen displays that word
- Prevents vishing/social engineering attacks

#### 12.1.4 Push-to-Voice Step-Up (SIM-Swap Killer)
- Voice calls cannot be triggered via unauthenticated API requests
- Request must be signed by valid JWT matching a logged-in session
- Login from new device requires approval via silent push notification on registered device

### 12.2 Trust Score Formula

```
Final Score = (Base Score × Volume Modifier) - Dispute Penalty
```

**Base Score (Recent Performance):**
- Calculated from last 30 transactions (rolling 90-day window)
- Measures percentage of flawless, dispute-free transactions
- Range: 0-100

**Volume Modifier (Capital Guard):**
```
Volume Modifier = Average Transaction Value / Current Transaction Value
```
- Capped at 1.0 (never artificially inflates)
- Can shrink drastically if seller goes out of their depth
- Example: Seller avg ₦10,000, tries to sell ₦500,000 item → modifier = 0.02 → score plummets

**Dispute Penalty (Velocity Kill-Switch):**
- 1 active dispute = -20 points
- 2 active disputes = -50 points
- 3+ active disputes = -100 points (instant red)

### 12.3 Color Ring Visualization

| Score Range | Color | Message |
|-------------|-------|---------|
| 0-39 | 🔴 Red | CRITICAL: User's trading profile doesn't match transaction value |
| 40-74 | 🟡 Yellow | NOTICE: Reliable for small trades, limited history with large amounts |
| 75-100 | 🟢 Green | VERIFIED: Proven track record handling transactions of this size |

### 12.4 Audit Trail

Every time a trust score crosses a threshold, log to immudb:
`USER_XYZ_RING_TRIGGERED_RED_AT_TIMESTAMP`
Provides absolute audit trail for dispute resolution.

---

## 13. Feature Requirements

> **Source:** `feature.txt` — Payment link fee visibility and contract creator

### 13.1 Fee Visibility Before Generation

When a seller types in an amount (e.g., ₦500,000), the dashboard must instantly show:
```
Item Price:       ₦500,000
Platform Fee (1%): -₦5,000
Your Payout:       ₦495,000
```
Add an info bubble: "We charge 1% from your payout, and 1% from the buyer at checkout to secure this transaction."

### 13.2 Payment Link as Contract Creator

The generated link is not just a payment gate — it's a legally binding escrow agreement:

Required fields (enforced by backend):
- **Category** (e.g., Electronics, Fashion, Services)
- **Detailed Description** (e.g., "Used iPhone 14, 128GB, Battery Health 85%, No scratches")
- **Inspection Window** (hours/days the buyer has to check the item before auto-release)

---

> **Document Version:** 2.0  
> **Last Updated:** July 12, 2026  
> **See Also:** `API.md` | `operational-runbook.md` | `RUNBOOK.md` | `PRODUCTION_DEPLOYMENT.md`
