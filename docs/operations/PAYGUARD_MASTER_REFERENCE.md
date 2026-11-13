# PayGuard — Master Reference Document

> **Consolidated, authoritative system reference** combining all project documentation into a single source of truth.
>
> **Last Updated:** November 12, 2026
> **Status:** Backend build/tests verified locally; mobile and live infrastructure have open validation findings. See [`PROJECT_HEALTH_AUDIT.md`](PROJECT_HEALTH_AUDIT.md).
>
> **Sources merged:** `PAYGARD_SPECIFICATIONS.md`, `PAYGARD_COMPLETE_REFERENCE.md`, `SYSTEM_AS_BUILT.md`, `PAYGARD_SETUP_AND_OPS.md`,
> `PAYGARD_ARCHIVED_MAUI.md`, `MOBILE_UI_IMPLEMENTATION.md`, `ADMIN_UI_IMPLEMENTATION.md`, `ADMIN_SETTINGS_GUIDE.md`,
> `docs/ADR/*`, `docs/System_Specs/Implemented/*`, `docs/System_Specs/Not_Implemented/*`,
> `docs/BRD/*`, `features.txt`, `missing.md`, `config-guide.txt`, `audit-outstanding-items.md`

---

## Table of Contents

1. [Project Overview](#1-project-overview)
2. [System Architecture](#2-system-architecture)
3. [Business Requirements](#3-business-requirements)
4. [Module Deep Dives](#4-module-deep-dives)
5. [Data Model](#5-data-model)
6. [Transaction & Dispute State Machines](#6-transaction--dispute-state-machines)
7. [Money Flow & Fee Logic](#7-money-flow--fee-logic)
8. [API Reference](#8-api-reference)
9. [Security Architecture](#9-security-architecture)
10. [Session Management Architecture](#10-session-management-architecture)
11. [Adapter Provider Architecture](#11-adapter-provider-architecture)
12. [Trust Score System](#12-trust-score-system)
13. [Dispatch & Delivery Architecture (IVR)](#13-dispatch--delivery-architecture-ivr)
14. [KYC & Identity Verification](#14-kyc--identity-verification)
15. [Infrastructure](#15-infrastructure)
16. [UI/UX Design System](#16-uiux-design-system)
17. [Admin Portal](#17-admin-portal)
18. [Mobile App (React Native)](#18-mobile-app-react-native)
19. [Hardening Specifications & Compliance](#19-hardening-specifications--compliance)
20. [Ledger & Audit Trail](#20-ledger--audit-trail)
21. [Environment Separation](#21-environment-separation)
22. [Regulatory Landscape](#22-regulatory-landscape)
23. [Background Jobs](#23-background-jobs)
24. [Testing & Mock Mode](#24-testing--mock-mode)
25. [Implementation Deviations & Known Gaps](#25-implementation-deviations--known-gaps)
26. [Outstanding Audit Findings](#26-outstanding-audit-findings)
27. [Project Completion Status](#27-project-completion-status)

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
| Total Tests | **1,572 passed, 10 skipped, 0 failed** (Sept 21, 2026) |
| Mobile Tests | **205 passed, 2 skipped, 0 failed** |
| E2E Smoke Tests | **Local Compose stack verified directly; scripted tunnel smoke still to run** |
| Code Warnings | **0 in full Release build with warnings-as-errors; mobile typecheck clean, ESLint 0 errors** |
| Vulnerable Packages | **0** |

### Project Structure

```
PayGuard/
├── src/
│   ├── PayGuard.Shared/         # Shared kernel (DTOs, enums, value objects, Result<T>)
│   ├── PayGuard.Identity/       # Auth module (register, login, JWT, OTP, password reset)
│   ├── PayGuard.Escrow/         # Escrow engine (transaction lifecycle, IVR delivery)
│   ├── FSharp/PayGuard.EscrowEngine/  # F# state machine (pure transition logic)
│   ├── FSharp/PayGuard.Fraud/   # F# risk evaluation engine
│   ├── PayGuard.Payments/       # Payments module (Paystack, virtual accounts, webhooks, payment links)
│   ├── PayGuard.KYC/            # KYC module (Prembly identity verification, document submission)
│   ├── PayGuard.Dispute/        # Dispute module (resolution, evidence, messages)
│   ├── PayGuard.Notifications/  # Notifications module (in-app, email, SMS, push)
│   ├── PayGuard.Admin/          # Admin module (audit, config, dashboard)
│   ├── PayGuard.Web/            # User API host (port 5001)
│   ├── PayGuard.AdminApi/       # Admin API host + React admin console (port 5002)
│   └── PayGuard.Mobile/         # React Native mobile app (59 files, ~3,542 lines)
├── tests/                       # 9 backend test projects, 1,572 passing + 10 skipped in latest full run
├── docs/                        # Complete documentation
└── scripts/                     # DevOps, seed, deployment scripts
```

### Solution Files

| Solution | Contents | Build Command |
|----------|----------|--------------|
| `PayGuard.slnx` | Everything (monolithic) | `dotnet build PayGuard.slnx` |
| `PayGuard.User.slnx` | User API + shared modules + user tests | `dotnet build PayGuard.User.slnx` |
| `PayGuard.Admin.slnx` | Admin API + shared modules + admin tests | `dotnet build PayGuard.Admin.slnx` |

---

## 2. System Architecture

### Architectural Pattern: Modular Monolith

PayGuard follows a **modular monolith** architecture — a single .NET 10 ASP.NET Core application with clearly bounded modules, each organized by Clean Architecture principles. This provides the development speed of a monolith with the organizational discipline of microservices.

**Key Architectural Decisions (from ADRs):**

| # | Decision | Status | Rationale |
|---|----------|--------|-----------|
| 1 | Modular Monolith over Microservices | ✅ | Team size, ACID consistency, dev velocity |
| 2 | F# for Escrow State Machine | ✅ | Compile-time safety, exhaustive pattern matching |
| 3 | Paystack as Primary Payment Gateway | ✅ | Nigerian market, virtual accounts, Transfer API |
| 4 | ASP.NET Core Identity + JWT Bearer | ✅ | Zero external dependency, full data control |
| 5 | Clean Architecture per Module | ✅ | Testability, separation of concerns |
| 6 | Central Package Management | ✅ | Version consistency across 14 projects |
| 7 | FluentValidation over Data Annotations | ✅ | Composability, separation of concerns |
| 8 | SignalR for Real-time Communication | ✅ | Instant updates, group-based routing |
| 9 | Result Monad over Exceptions | ✅ | Explicit error handling, clean domain code |
| 10 | EF Core + PostgreSQL | ✅ | 8 schemas, ACID transactions, full ORM |
| 11 | RabbitMQ for Event Broker | ✅ | Mature .NET support, DLX for retry |
| 12 | MinIO → Managed S3 for Object Storage | ✅ | S3 API compatibility, compliance path |

### High-Level Architecture

```
┌────────────────────────────────────────────────────────────────────────┐
│                        PayGuard API Host                                │
│  ┌──────────────────────────────────────────────────────────────────┐  │
│  │                    ASP.NET Core Pipeline                          │  │
│  │  Middleware → Routing → Auth → Controllers → Response            │  │
│  └──────────────────────────────────────────────────────────────────┘  │
│                                                                        │
│  ┌─────────┐ ┌─────────┐ ┌─────────┐ ┌─────────┐ ┌─────────┐ ┌─────┐ │
│  │Identity │ │ Escrow  │ │Payments │ │  KYC    │ │ Dispute │ │Notif│ │
│  └─────────┘ └─────────┘ └─────────┘ └─────────┘ └─────────┘ └─────┘ │
│  ┌─────────┐ ┌─────────────────┐ ┌────────────────────┐              │
│  │ Admin   │ │  SignalR Hubs   │ │ F# EscrowEngine    │              │
│  │ Module  │ │  (Real-time)    │ │ + FraudEngine      │              │
│  └─────────┘ └─────────────────┘ └────────────────────┘              │
│                                                                        │
│  ┌───────────────────────────────────────────────────────────────┐   │
│  │              Shared Kernel (PayGuard.Shared)                   │   │
│  │  Value Objects │ Enums │ Result<T> │ DTOs │ BaseEntity        │   │
│  └───────────────────────────────────────────────────────────────┘   │
└────────────────────────────────────────────────────────────────────────┘
                                    │
     ┌──────────────────────────────┼──────────────────────────────┐
     ▼                              ▼                              ▼
┌──────────┐              ┌──────────────┐              ┌──────────────┐
│PostgreSQL│              │     Redis    │              │   RabbitMQ   │
│(8 schemas│              │(Cache/Session│              │  (Event Bus)  │
│ + 50+    │              │ /Step-up/    │              │  payguard.    │
│  tables) │              │ Rate-limit)  │              │  events)      │
└──────────┘              └──────────────┘              └──────────────┘

┌──────────┐              ┌──────────────────┐
│  MinIO   │              │ External APIs:   │
│  (Object │              │ Paystack,        │
│ Storage) │              │ Prembly,         │
└──────────┘              │ Africa's Talking,│
                          │ Twilio, SendGrid │
                          └──────────────────┘
```

### Module Boundaries

| Module | Schema | Key Tables | Depends On |
|--------|--------|------------|------------|
| Identity | `identity` | AspNetUsers, user_sessions, session_event_logs | None |
| Escrow | `escrow` | transactions, transaction_events, delivery_records, ivr_call_logs, return_records, rider_reputation | Identity, F# EscrowEngine |
| KYC | `kyc` | kyc_documents | Identity, MinIO |
| Dispute | `dispute` | disputes, dispute_evidence, dispute_messages, dispute_fault_links | Escrow, KYC, MinIO |
| Notifications | `notifications` | notifications, device_tokens, notification_preferences | Identity |
| Payments | `payments` | payment_links, split_instructions | Identity, Paystack |
| Admin | `admin` | audit_logs, system_configurations, escalation_history, escalation_audit | All modules |
| Scoring | `scoring` | trust_score_snapshots, trust_score_event_ledger, scoring_config_versions, score_appeals | Identity |

### Key Design Principles

| Principle | Application |
|-----------|------------|
| **Separation of Concerns** | Each module has distinct Domain, Application, Infrastructure layers |
| **Dependency Inversion** | Modules depend on abstractions, not concrete implementations |
| **Bounded Contexts** | Each module owns its data via separate PostgreSQL schemas |
| **Eventual Consistency** | Cross-module operations use RabbitMQ event bus |
| **Fail Fast** | Input validation at API boundary via FluentValidation |
| **Idempotency** | Webhook processing, distributed locks prevent duplicates |
| **Append-only Ledgers** | Ledger tables are append-only (no UPDATE/DELETE paths) |
| **UTC Timestamps** | All timestamps are server-generated, UTC |
| **Dual State Machine Guard** | F# compile-time + C# runtime enforcement |

---

## 3. Business Requirements

### 3.1 Core Actors

| Actor | Description |
|-------|-------------|
| **Buyer** | Funds escrow, confirms delivery, raises disputes |
| **Seller** | Creates payment links, dispatches items, receives funds |
| **Admin** | Manages disputes, users, configs, system oversight (6 roles: SuperAdmin, Admin, SupportAgent, FraudAnalyst, Viewer, Auditor, plus the partial approver **ConfigApprover**) |
| **Bank** | Holds escrow funds (licensed partner bank via Anchor BaaS) |
| **Payment Gateways** | Process payments (Paystack primary, Flutterwave/Mono/VFD backup) |

### 3.2 Identity & Access Control

**Registration Flow (4-step, NIN-only):**

```
Step 1: POST /api/v1/auth/register { nin } → registrationToken
Step 2: POST /api/v1/auth/set-email { registrationToken, email } → sends OTP
Step 3: POST /api/v1/auth/verify-email { email, otp } → email verified
Step 4: POST /api/v1/auth/setup-credentials { registrationToken, username, password } → JWT
```

**Login:** Accepts username OR email — `POST /api/v1/auth/login { login, password }`

**Key Features:**
- Single device login enforcement (1 active session per user)
- JWT with `jti`, `scope` claims
- Token blacklist via Redis (milliseconds-level revocation)
- Step-up authentication for financial mutations (OTP + short-lived token)
- Account lockout after 5 failed attempts
- Password complexity with real-time validation UI
- Password reveal toggle
- Registration progress saved to sessionStorage (page refresh resilient)

### 3.3 Core Business Flow

```
1. Seller creates payment link with item details
2. System generates HMAC-signed URL → Buyer accesses /pay/{guid}?token=...
3. Buyer logs in/registers → Buyer enters escrowID for verification
4. Buyer selects payment method → Payment processed → Escrow funded
5. Seller dispatches → PIN-based IVR delivery confirmation
6. Buyer confirms satisfaction → Funds released to seller
7. OR: Buyer raises dispute → Admin resolves → Funds/refund released
```

### 3.4 Fee Model

```
TotalPrice = (UnitPrice × Quantity) × 1.01   (1% buyer fee)
SellerPayout = EscrowAmount × 0.99            (1% seller fee)
PlatformRevenue = TotalFee = BuyerFee + SellerFee = 2% total
```

### 3.5 Features Inventory

**45 core features** including:
- NIN-only registration with 4-step flow
- Payment links with HMAC security
- EscrowID auto-generation after KYC verification
- PIN-based IVR delivery confirmation (replaces app-typed PIN)
- Component-based KYC scoring: NIN=20, Phone=10, FaceMatch=20, BVN=50
- Multi-party release (royalty splits)
- Configurable rules engine (admin toggles F# transitions)
- Mock test mode with 5 auto-verify profiles
- Real-time transaction updates via SignalR
- Admin configurations with search & categories
- Single device login enforcement
- Seller/Buyer trust score display
- Return flow (mirrors delivery)
- Still-waiting grace mechanism

---

## 4. Module Deep Dives

### 4.1 Identity Module (`PayGuard.Identity`)

**Purpose:** User authentication, registration, session management, and security.

**Key Components:**
- `AuthService` — Register (NIN-only), login (username OR email), refresh, OTP, password reset, set-email, setup-credentials
- `ApplicationUser` — Extends `IdentityUser<Guid>` with KYC status, trust score, verification flags, single EscrowIdentityId, CredentialVersion, DeviceId, bank details
- `RedisTokenBlacklistService` — JWT token revocation via Redis
- `RedisStepUpService` — Step-up authentication for high-risk operations

**OTP Delivery Chain:**
```
User Request → AuthService → OtpService (Redis storage)
    ├── Email → MailgunEmailService (or ILogger fallback)
    ├── SMS → TermiiSmsService (or ILogger fallback)
    └── Voice → WiFicallNgService (or ILogger fallback)
```

**Security Features:**
- Password hashing via ASP.NET Core Identity
- JWT with configurable expiry (10-15 min access, 8-12h absolute session)
- Token blacklist checked on every authenticated request
- Step-up authentication for financial mutations
- Account lockout after 5 failed attempts
- Email enumeration prevention
- Device binding (DeviceId enforced on mobile login)

### 4.2 Escrow Module (`PayGuard.Escrow`)

**Purpose:** Core escrow transaction orchestration with F# state machine enforcement, IVR-based delivery, and PIN-based confirmation.

**Key Components:**
- `EscrowService` — Transaction lifecycle: create, fund, deliver, confirm, release, cancel, dispute
- `EscrowRuleOverrideService` — Admin override of any F# transition
- `DeliveryService` — PIN generation, IVR call triggers, dispatch/delivery confirmation
- `PinSplitService` — Generates 12-digit code, splits into seller (first 6) / buyer (last 6) halves
- `TransactionAutoCancelService` — Background service for expired AwaitingFunding transactions
- `TransactionAutoReleaseService` — Background service for delivered transactions after 14 days
- `DeliveryOverdueCheckService` — Background service for overdue deliveries
- `ReturnDeadlineCheckService` — Background service for return deadlines

**Transaction States (10):**
```
Created → AwaitingFunding → Funded → InProgress → Delivered → Released
                                                ↕           ↕
                                          Disputed     Cancelled/Refunded

Delivery States (8+):
AWAITING_DISPATCH → DISPATCH_PIN_ISSUED → DISPATCH_CALL_IN_PROGRESS
    → DISPATCH_CONFIRMED → IN_TRANSIT → DELIVERY_CALL_IN_PROGRESS
    → DELIVERY_CONFIRMED → inspection window → Released
    → DISPATCH_LOCKED / DELIVERY_LOCKED (on 3 failed PIN attempts)
```

### 4.3 Payments Module (`PayGuard.Payments`)

**Purpose:** Paystack payment integration, payment links, virtual accounts, multi-BaaS provider architecture.

**Key Components:**
- `PaymentService` — Initialize, verify, webhook handling, virtual accounts
- `PaymentLinkService` — Payment link CRUD, analytics, fee calculation
- `PaystackAdapter` — Primary payment provider (implements `IPaymentProviderAdapter`)
- `FlutterwaveAdapter`, `MonoAdapter`, `AnchorBankAdapter`, `SunTrustAdapter`, `ProvidusAdapter`, `VFDAdapter` — Backup adapters
- `ProviderRegistry` — Multi-BaaS provider routing with failover
- `TransferService` — Paystack Transfer API for escrow payouts
- `PaymentLinkExpiryService` — Background service for expired payment links

**Webhook Processing:**
```
Paystack POST → HMAC-SHA256 Validation → Redis Idempotency Check
    → Process Event (charge.success)
        ├── Virtual Account → Credit Wallet
        └── Standard Payment → Fund Escrow Transaction
```

### 4.4 KYC Module (`PayGuard.KYC`)

**Purpose:** Identity verification via Prembly (NIN, BVN, face match), component-based trust scoring, document management, payout bank account setup.

**Key Components:**
- `KYCService` — Document submission, review, resubmission, expiry
- `PremblyIdentityAdapter` — Primary identity verification (implements `IIdentityVendorAdapter`)
- `MockIdentityAdapter` — Dev/test auto-approval
- `IdentityVerificationService` — Orchestrates identity verification workflows
- `KycScoreCalculator` — Static helper computing trust score from component verifications
- `RedisVerificationQueue` — Rate-limited verification queue

**Document Types:** National ID (NIN slip), International Passport, Driver's License, Voter's Card, Utility Bill, Business Registration

**KYC Status State Machine:**
```
NotSubmitted → Pending (submitted)
    ├── Verified (admin approved) → TrustScore recalculated
    └── Rejected (admin rejected) → TrustScore recalculated (component reset)
         └── Pending (resubmitted)
```

### 4.5 Dispute Module (`PayGuard.Dispute`)

**Purpose:** Dispute resolution with threaded communication, evidence management, auto-escalation.

**Key Components:**
- `DisputeService` — Open, escalate, resolve, dismiss, messages, evidence
- `DisputeAutoEscalationService` — Background service escalating open disputes after 7 days

**Dispute States:**
```
Open → UnderReview → Resolved (Released/Refunded)
                   → Dismissed
```

### 4.6 Notifications Module (`PayGuard.Notifications`)

**Purpose:** Multi-channel notification delivery (in-app/SignalR, email/Mailgun, SMS/Termii, push/Firebase).

**Key Components:**
- `NotificationService` — Send, list, mark-read, preferences
- `NotificationDigestService` — Daily/weekly digest
- `DeviceTokenRepository` — FCM push notification token registration

### 4.7 Admin Module (`PayGuard.Admin`)

**Keys Components:**
- `AdminService` — Audit log querying, system configuration management
- `DashboardService` — Metrics, trends, SLA tracking, sidebar counts
- `AuditLoggingMiddleware` — Automatic request auditing
- `ConfigChangeNotifier`/`ConfigChangeListener` — Redis pub/sub for live config propagation

### 4.8 F# Integration

**F# Escrow Engine (`PayGuard.EscrowEngine`)**

A pure functional state machine using discriminated unions:

```fsharp
type EscrowState =
    | Created | AwaitingFunding | Funded | InProgress | Delivered
    | Released | Cancelled | Refunded | Disputed of DisputePayload
    | Resolved of DisputeResolution

let applyTransition (state: EscrowState) (transition: Transition)
    : Result<EscrowState, TransitionError>
```

Key properties: Type-safe (compile-time), pure (no side effects), 21 property-based tests via FsCheck.

**F# Fraud Detection (`PayGuard.Fraud`)**

A scoring engine analyzing transaction patterns: amount vs. historical, velocity, IP geolocation, device fingerprint, known fraud patterns.

---

## 5. Data Model

### 5.1 Identity Schema (`identity.*`)

| Table | Description | Key Columns |
|-------|-------------|-------------|
| `AspNetUsers` | User accounts | `Id`, `Email`, `FirstName`, `LastName`, `KYCStatus`, `TrustScore`, `DeviceId`, `EscrowIdentityId`, `CredentialVersion`, `NinVerified`, `BvnVerified`, `FaceMatched`, `NinHash` (HMAC-SHA256, unique), `BankName`, `BankAccountNumber` (encrypted), `UserType` |
| `AspNetRoles` | Role definitions | `Id`, `Name` (SuperAdmin, Admin, SupportAgent, FraudAnalyst, Viewer, Auditor, ConfigApprover, Buyer, Seller) |
| `user_sessions` | Active sessions | `Id`, `UserId`, `Status`, `DeviceFingerprintHash`, `IdleExpiresAt`, `AbsoluteExpiresAt`, `RefreshTokenFamilyId`, `RefreshTokenVersion`, `CurrentJti` |
| `session_event_logs` | Append-only session events | `Id`, `SessionId`, `UserId`, `EventType`, `Metadata` (JSON), `CreatedAt` |
| `refresh_token_usage_log` | Append-only refresh token usage | `Id`, `SessionId`, `TokenFamilyId`, `Jti`, `Result` (VALID/REUSE_DETECTED) |

**Key Indexes:**
- `UNIQUE(user_id) WHERE status = 'ACTIVE'` — Enforces 1 active session per user at DB level
- `IX_user_sessions_user_id_active` — Partial unique index for concurrency

### 5.2 Escrow Schema (`escrow.*`)

| Table | Description | Key Columns |
|-------|-------------|-------------|
| `transactions` | Escrow transactions | `Id`, `BuyerId`, `SellerId`, `Amount`, `Currency`, `Status` (F# state), `Description`, `EscrowFee`, `TimelineDays`, `InspectionWindowHours` |
| `transaction_events` | Transaction event log | `Id`, `TransactionId`, `EventType`, `ActorId`, `Metadata` (JSON) |
| `delivery_records` | Dispatch/delivery records | `Id`, `TransactionId`, `Status` (14 states), `RiderOrBusName`, `RiderOrBusPhone`, `FullCodeHash` (persisted only — **never returned by any client-facing API**; `DeliveryRecordDetailResult` omits it), `SellerPin`, `BuyerPin`, `HandoffPhotoUrl`, `StillWaitingPings` (JSON) |
| `ivr_call_logs` | Append-only IVR call logs | `Id`, `DeliveryRecordId`, `Leg`, `Direction`, `DtmfEnteredHash`, `Result`, `CallDurationMs` |
| `ivr_rate_limit_counters` | System-wide rate limiting | `WindowStart`, `WindowType`, `CallCount`, `MismatchCount` |
| `return_records` | Return flow records | `Id`, `TransactionId`, `DisputeId`, `Status`, `FaultParty`, `CostResponsibility`, `ReturnDeadline`, `ReturnPin` |
| `rider_reputation` | Rider reputation tracking | `PhoneNumber` (unique), `TotalDeliveriesCount`, `DisputedDeliveriesCount` |
| `rule_definitions` | Configurable F# transition overrides | `Id`, `ActionCode`, `DisplayName`, `IsEnabled` |

### 5.3 Payments Schema (`payments.*`)

| Table | Description | Key Columns |
|-------|-------------|-------------|
| `payment_links` | Escrow/payment links | `Id`, `SellerUserId`, `Description`, `Quantity`, `UnitPrice`, `TotalPrice`, `Status`, `ExpiresAt`, `LinkType` (Directed/Open), `LockedBuyerId`, `TokenHash`, `AuthorizationVersion`, `BuyerUserId`, `TransactionId` |
| `split_instructions` | Multi-party payout splits | `Id`, `TransactionId`, `BeneficiaryId`, `Percentage`, `Amount`, `Status` |

### 5.4 KYC Schema (`kyc.*`)

| Table | Description | Key Columns |
|-------|-------------|-------------|
| `kyc_documents` | KYC document records | `Id`, `UserId`, `DocumentType`, `Status`, `FileUrl`, `ExpiresAt` |

### 5.5 Dispute Schema (`dispute.*`)

| Table | Description | Key Columns |
|-------|-------------|-------------|
| `disputes` | Dispute records | `Id`, `TransactionId`, `RaisedBy`, `Reason`, `Status`, `Severity` |
| `dispute_evidence` | Dispute evidence files | `Id`, `DisputeId`, `FileUrl`, `Description` |
| `dispute_messages` | Dispute threaded messages | `Id`, `DisputeId`, `SenderId`, `Message` |

### 5.6 Scoring Schema (`scoring.*`)

| Table | Description | Key Columns |
|-------|-------------|-------------|
| `trust_score_snapshots` | Materialized trust state | `UserId` (PK), `StandingScore`, `StandingTier`, `DisplayedStandingTier`, `ExperienceLevel`, `Trend` |
| `trust_score_event_ledger` | Append-only score changes | `Id`, `UserId`, `EventType`, `RawScoreDelta`, `AppliedScoreDelta`, `DisputeSeverity`, `ScoringConfigVersion` |
| `scoring_config_versions` | Versioned scoring parameters | All formula params, tier thresholds, hysteresis bands, `EffectiveFrom`, `EffectiveTo` |
| `score_appeals` | Score appeal requests | `Id`, `UserId`, `Status`, `UserStatement`, `AdminNotes` |
| `dispute_fault_links` | Bridges disputes to scoring | `DisputeId`, `UserId`, `FaultParty`, `Severity`, `AppliedToScore` |

### 5.7 Admin Schema (`admin.*`)

| Table | Description | Key Columns |
|-------|-------------|-------------|
| `audit_logs` | Append-only audit records | `Id`, `ActorType`, `ActorId`, `Action`, `EntityType`, `EntityId`, `Details`, `CorrelationId`, `RecordHash`, `PreviousHash` |
| `system_configurations` | Runtime configuration | `Key`, `Value`, `Category`, `Tier`, `UpdatedBy`, `UpdatedAt`, `ChangeReason` |
| `system_configuration_history` | Config change audit trail | `Id`, `ConfigKey`, `OldValue`, `NewValue`, `ChangedBy`, `ChangeReason` |
| `error_events` | Operational error records | `Id`, `CorrelationId`, `Category`, `Subsystem`, `SanitizedDetail` |

### 5.8 Notifications Schema (`notifications.*`)

| Table | Description |
|-------|-------------|
| `notifications` | Notification records |
| `device_tokens` | FCM push notification tokens |
| `notification_preferences` | Per-user notification channel preferences |

### 5.9 Money Column Audit

| Column | Type | Integer? | Notes |
|--------|------|----------|-------|
| Transaction.Amount | decimal(18,2) | ❌ | Uses decimal — not integer kobo |
| Transaction.EscrowFee | decimal(18,2) | ❌ | Uses decimal |
| PaymentLink.UnitPrice | decimal(18,2) | ❌ | Uses decimal |
| PaymentLink.TotalPrice | decimal(18,2) | ❌ | Uses decimal |
| SplitInstruction.Amount | decimal(18,2) | ❌ | Uses decimal |

**Status:** Money columns use `decimal(18,2)`. Spec calls for migration to integer kobo — business decision pending.

---

## 6. Transaction & Dispute State Machines

### 6.1 Transaction States (Implemented)

```
Created:         Initial state after buyer creates transaction
AwaitingFunding: Buyer needs to fund via Paystack
Funded:          Payment confirmed, funds secured in escrow
InProgress:      Seller dispatched goods
Delivered:       Buyer confirmed delivery
Released:        Funds released to seller
Cancelled:       Transaction cancelled before funding
Refunded:        Funds returned to buyer
Disputed:        Active dispute raised
Resolved:        Dispute resolved (funds released or refunded)
```

**State Transitions (enforced by F# state machine + EscrowService runtime guards):**

| From | To | Trigger | File |
|------|----|---------|------|
| Created | AwaitingFunding | Payment initialized | `EscrowService.cs` |
| AwaitingFunding | Funded | Webhook confirms payment | `PaystackWebhookController.cs` |
| Funded | InProgress | Seller confirms dispatch | `DeliveryService.cs` |
| InProgress | Delivered | Buyer confirms delivery with PIN | `DeliveryService.cs` |
| Delivered | Released | Buyer confirms OR auto-release (14 days) | `EscrowService.cs` |
| Any | Disputed | Raise dispute | `DisputeService.cs` |
| Disputed | Resolved | Admin resolves dispute | `DisputeService.cs` |
| Created | Cancelled | Buyer cancels (15-min window) | `EscrowService.cs` |
| AwaitingFunding | Cancelled | Auto-cancel (24h timeout) | `TransactionAutoCancelService.cs` |
| Funded | Refunded | Admin-initiated refund | `EscrowService.cs` |

### 6.2 Dispute States (Implemented)

```
Open:           Dispute raised
UnderReview:    Admin is reviewing
Resolved:       Admin resolved
Dismissed:      Admin dismissed
```

### 6.3 Delivery States (Implemented)

```
AWAITING_DISPATCH        → Seller needs to submit dispatch info
DISPATCH_SUBMITTED       → Seller submitted rider details + photo
DISPATCH_PIN_ISSUED      → 12-digit code generated, split into seller/buyer 6-digit halves
DISPATCH_CALL_IN_PROGRESS → IVR call placed to rider
DISPATCH_CONFIRMED       → Rider entered correct PIN via IVR call
DISPATCH_LOCKED          → 3 failed attempts → manual reissue required
IN_TRANSIT               → Package is en route
DELIVERY_CALL_IN_PROGRESS → Rider calls in with buyer's PIN
DELIVERY_CONFIRMED       → Buyer's PIN verified → inspection window starts
DELIVERY_LOCKED          → 3 failed attempts → manual reissue required
DELIVERY_OVERDUE         → Past grace window with no confirmation/ping
DELIVERY_DISPUTED        → Delivery disputed
```

### 6.4 Return States (Implemented)

```
RETURN_REQUIRED              → Dispute resolution requires return
RETURN_DISPATCH_SUBMITTED    → Buyer dispatched return
RETURN_RECEIPT_CONFIRMED     → Seller confirmed receipt
RETURN_OVERDUE               → Past deadline
RETURN_ESCALATED             → Escalated to admin
```

---

## 7. Money Flow & Fee Logic

### 7.1 Payment Link Flow

```
Seller creates payment link:
  TotalPrice = (UnitPrice × Quantity) × 1.01

Buyer pays:
  Paystack processes payment → Webhook received → Transaction status → Funded

Seller payout:
  SellerPayout = EscrowAmount × 0.99
  Platform Revenue = TotalFee = BuyerFee + SellerFee

On Release:
  TransferService.InitiatePayoutAsync(sellerId, sellerPayout)
    → Paystack Transfer API → Settlement to seller's bank account
```

**Fee Calculation Location:** `PayGuard.Payments/PaymentLinkService.cs` — `CalculateFee()` helper.

### 7.2 Escrow Settlement Flow

```
1. Buyer confirms delivery (or auto-release after 14 days)
2. EscrowService.ReleaseFundsAsync():
   a. Check step-up authentication
   b. Process split instructions (if any)
   c. Calculate seller payout (amount × 0.99)
   d. Call TransferService.InitiatePayoutAsync()
   e. Update transaction status → Released
3. TransferService.InitiatePayoutAsync():
   a. Get seller's bank details from ApplicationUser
   b. Call Paystack Transfer API
   c. Store transfer reference on Transaction entity
```

**Double-charge Risk Analysis:** No — the release path is single-threaded through `EscrowService`, and `TransferService.InitiatePayoutAsync` is guarded by distributor lock and idempotency key.

### 7.3 Multi-party Release (Royalty Splits)

`EscrowService.ReleaseFundsAsync()` processes `SplitInstruction` entities before primary payout:
```
TotalAmount = EscrowAmount
For each split (ordered by priority):
    SplitAmount = TotalAmount × split.Percentage
    Create individual TransferService payout
Remaining = TotalAmount - sum(SplitAmounts)
Seller receives remaining amount
```

---

## 8. API Reference

### 8.1 Base URLs

| Environment | User API | Admin API |
|-------------|----------|-----------|
| Local Dev | `http://localhost:5001` | `http://localhost:5002` |
| Production | `https://payguard-api.example.com` | `https://payguard-admin.example.com` |

### 8.2 Authentication

Bearer JWT token in `Authorization` header:
```http
Authorization: Bearer eyJhbGciOiJIUzI1NiIs...
```

### 8.3 Endpoint Overview

| Area | Controller | Key Endpoints | Auth |
|------|-----------|---------------|------|
| Auth | AuthController | Register, Set-Email, Verify-Email, Setup-Credentials, Login, Refresh, Profile, Logout | Varies |
| Escrow | TransactionsController | Create, List, Get, Fund, Deliver, Confirm, Release, Cancel, Dispute | Yes |
| Payments | PaymentsController | Initialize, Verify, Get, Webhook | Yes (except webhook) |
| Payment Links | PaymentLinkController | Create, List, Get, Redeem, Delete, Analytics, Fee Preview | Varies |
| KYC | KYCController | Submit Document, List Documents, Status, Verify-NIN, Verify-BVN, Verify-Face, Bank Account | Yes |
| Disputes | DisputeController | Open, List, Get, Add Evidence, Messages, Escalate, Resolve | Yes |
| Notifications | NotificationsController | List, Unread Count, Mark Read, Preferences, Register Device | Yes |
| Admin | AdminController | Dashboard, Users, Transactions, KYC, Disputes, Config, Audit Logs | Admin |
| Health | HealthController | Health Check, Readiness | No |

### 8.4 Standard Error Response

```json
{
  "error": "Human-readable error message",
  "statusCode": 400,
  "errorCode": "ERROR_CODE",
  "retryable": false,
  "correlationId": "a1b2c3d4-...",
  "nextAction": "NONE | RETRY | CONTACT_SUPPORT | REVIEW_INPUT"
}
```

---

## 9. Security Architecture

### Authentication & Authorization Stack

```
Request → Rate Limiting → JWT Validation → Authorization Policy → Controller
```

| Layer | Technology | Details |
|-------|-----------|---------|
| Authentication | JWT Bearer Token | Configurable expiry (10-15 min), `jti` + `scope` claims |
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
app.UseAdminRestriction();         // Admin API host → localhost/VPN only (network-level)
app.UseAuditLogging();             // POST/PUT/DELETE/PATCH audit
```

The admin restriction is **host-wide**, not path-based: it runs before static files and
routing on the Admin API and denies by default, exempting only `/api/health*` (and Swagger
outside Production). Restricting only `/admin*` and `/api[/vN]/admin*` left the privileged
controllers whose routes do not carry the `admin` segment (`/api/v1/Adapter`,
`/api/v1/credential-admin`, `/api/v1/delegation-admin`, `/api/v1/RulesAdmin`,
`/api/v1/ScoreAppealAdmin`, `/api/v1/ScoringConfigAdmin`, `/api/v1/SplitAdmin`) reachable from
any network. It is enforced in
Production **and Staging** (skipped only in Development/Test), honours `X-Forwarded-For`
**only** when the immediate peer is named in `AdminAccess:TrustedProxies`, and normalises
IPv4-mapped peers. `AdminAccess:AllowedNetworks` extends the RFC1918 defaults;
`AdminAccess:EnforceNetworkRestriction=false` disables it (logged as a warning).
`docker-compose.prod.yml` binds the Admin API to loopback by default (`ADMIN_API_BIND`).

### Protected Operations (Require Step-up Auth)

- `POST /api/v1/escrow/{id}/release`
- `POST /api/v1/escrow/{id}/dispute`
- `POST /api/v1/escrow/{id}/auto-release`
- `POST /api/v1/dispute/{transactionId}` (open a dispute)
- `POST /api/v1/payments/virtual-account/deactivate`
- `POST /api/v1/auth/change-password`

`POST /api/v1/escrow/{id}/cancel` is **not** step-up protected, and the `POST /api/wallet/*`
endpoints in the previous revision of this list no longer exist.

### Identity Data Protection

- **NIN is never stored.** `AspNetUsers.NinHash` is a deterministic HMAC-SHA256 of the normalized 11-digit NIN, keyed by `NIN_HMAC_SECRET` (≥ 32 chars, stable). A unique filtered index enforces one account per NIN.
- **BVN is not stored.** Only the verification result/reference is retained. `BankAccountNumber` is field-level encrypted with `PiiEncryptionService`; `BankAccountNumberHash` supports lookup.
- **Rotation:** `NIN_HMAC_SECRET` is intentionally excluded from routine credential rotation. Changing it invalidates every stored NIN hash. The `HmacNinHashing` migration drops the legacy `NinNumber` column and clears legacy plain-SHA-256 `NinHash` values before creating the unique index.
- **Logging:** raw NIN/BVN/bank values must never be logged; use masked values or the NIN hash.

---

## 10. Session Management Architecture

### Design Principle

**The session record is the single source of truth** — the JWT is a short-lived carrier of `user_id` + `session_id`. Every request re-validates against the live session record.

### Session Store Architecture

- **PostgreSQL** = source of truth, durable, audit evidence
- **Redis** = read-through cache, keyed by `session_id`, TTL matched to remaining session time
- **No local caching** — always hit shared Redis, DB fallback on cache miss

### Login Flow (Concurrency Limit = 1)

```
1. Credentials verified
2. BEGIN TRANSACTION
3. SELECT existing session FOR UPDATE → revoke old session
4. Force-disconnect any WebSocket tied to old session
5. INSERT new session (status = ACTIVE)
6. COMMIT → Redis write-through
7. Return access_token + refresh_token
```

### Refresh Token Rotation + Theft Detection

- Each refresh issues new tokens, marks old as used
- Reuse detection → immediate revocation + account flags

### Session Timeline Defaults

| Parameter | Default |
|-----------|---------|
| Idle timeout | 15 minutes |
| Absolute session lifetime | 8-12 hours |
| Access token lifetime | 10-15 minutes |
| Step-up token lifetime | 5 minutes, single-use |

### Revocation Triggers

| Trigger | Source | Scope |
|---------|--------|-------|
| User logout | User | Current session |
| Logout all devices | User | All sessions |
| Admin action | Admin | Specified sessions |
| Password change | System | All except current |
| Fraud score spike | System | Flagged sessions |
| Token reuse detected | System | All sessions |

---

## 11. Adapter Provider Architecture

### Core Interface: `IAdapterSelector<T>`

A generic, config-driven adapter selector providing runtime-switchable provider selection with 4 routing modes.

### Routing Modes

| Mode | Behavior | Use Case |
|------|----------|----------|
| `SingleActive` | One provider processes all traffic | Simplicity |
| `ManualFailover` | Admin flips active provider | Controlled migration |
| `AutomaticFailover` | Health checks trigger route-around | Production HA |
| `UserChoice` | User selects provider at checkout | Multi-tenant SaaS |

### Provider Implementations

**Payment:** Paystack (primary), Flutterwave, Mono, Anchor Bank, SunTrust, Providus, VFD, Mock
**Identity:** Prembly (primary), Mock
**IVR:** Africa's Talking (primary), Twilio, Mock
**SMS:** Africa's Talking SMS, Twilio SMS, Mock
**Email:** SendGrid (primary), Mock

### DI Registration

| API | Adapter Type | Access |
|-----|-------------|--------|
| Admin API | All | Read-write (with write delegate) |
| Web API (User) | All | Read-only |

### Admin UI

Adapter management at `/admin#adapters` — toggle providers, set active provider, routing mode, priority, view health status.

---

## 12. Trust Score System

### Two-Axis Design

| Axis | Description | Properties |
|------|-------------|------------|
| **Experience Level** | How much history exists | NEW (<5), DEVELOPING (5-49), EXPERIENCED (50-499), VETERAN (500+) — monotonic, never decreases |
| **Standing Score** | How well behaved | POOR (0-29), FAIR (30-54), GOOD (55-74), STRONG (75-89), EXCELLENT (90-100) |

### Standing Score Calculation Pipeline

```
1. BASE SCORE: Last 30 transactions within 90-day rolling window
2. VOLUME MODIFIER: Log-scaled ratio of avg vs. current value
3. DISPUTE ADJUSTMENT: Fault-aware, severity-aware, experience-dampened
4. KYC BOOST: +10 flat additive
5. CLAMP: 0-100 range
```

### Severity Multipliers

| Severity | Multiplier |
|----------|-----------|
| Minor Quality Complaint | 0.5× |
| Item Not As Described | 1.0× |
| Non-Delivery Confirmed | 1.75× |
| Confirmed Fraud | 3.0× |

### Key Safeguards

- **Hysteresis band** (2 points) — prevents tier flicker at boundaries
- **Tier-drop cap** (max 1 tier per event, severity can override)
- **Experience dampening** — never zeroes out penalty; fraud override bypasses
- **Config governance** — two-person approval for scoring config changes
- **Anti-gaming** — raw weights never exposed, rate-limited recomputes (20 events/hour/user)
- **Appeal path** — compensating ledger entry, never deletes history

---

## 13. Dispatch & Delivery Architecture (IVR)

### PIN Split Service

Generates a 12-digit code → splits into `seller_pin` (first 6) and `buyer_pin` (last 6) → stores SHA-256 hash of the full 12-digit code.

### Dispatch Leg (Outbound Call to Rider)

```
1. Seller submits rider details + mandatory handoff photo
2. PIN Split Service generates + splits the 12-digit code (6+6)
3. Seller taps "Initiate Handoff Call" → outbound call to rider announces the FIRST 6 digits
4. Seller enters the 6-digit dispatch code in the app
5. Match → DISPATCH_CONFIRMED → IN_TRANSIT
6. 3 mismatches → DISPATCH_LOCKED → reissue required
```

### Delivery Leg (Inbound Call from Rider)

```
1. Rider arrives at buyer's location
2. Buyer taps "Rider Arrived" → outbound call to rider announces the LAST 6 digits
3. Buyer enters the 6-digit delivery code in the app
4. Match → DELIVERY_CONFIRMED → inspection window starts
5. 3 mismatches → DELIVERY_LOCKED → reissue required
```

### Security Controls

- **3-strike lockout** on PIN attempts (per transaction)
- **System-wide rate limiting** (per-minute/hour counters)
- **ANI binding** — inbound call caller ID checked against declared rider number
- **Anti-phishing warnings** in both seller/buyer PIN screens
- **Fraud engine hooks** — time between dispatch/delivery, lockout events, ANI mismatches
- **Mandatory handoff photo** with transaction reference visible

### Reissue Flow

- Creates new `delivery_record` with `reissued_from_id` pointer
- Max 2 reissues per transaction → 3rd lockout auto-escalates to admin

---

## 14. KYC & Identity Verification

### Component-based KYC Scoring

```
TrustScore = NIN(20) + Phone(10) + FaceMatch(20) + BVN(50) = 100 max
```

### Verification Flow

| Step | Component | Points | Provider |
|------|-----------|--------|----------|
| Registration | NIN input | - | Prembly |
| Step 1 | NIN verification | +20 | Prembly |
| Step 2 | BVN verification | +50 | Prembly |
| Step 3 | Face match/liveness | +20 | Prembly |
| Step 4 | Phone verification (optional) | +10 | (Not yet integrated) |

### Document Types

National ID (NIN slip), International Passport, Driver's License, Voter's Card, Utility Bill, Business Registration

### Document States

```
NotSubmitted → Pending → Verified → TrustScore recalculated
                       → Rejected → TrustScore recalculated → Resubmitted → Pending
```

### Payout Bank Account Setup

- Post-BVN verification
- Name cross-matched against verified BVN/NIN records
- Stored on `ApplicationUser` (BankName, BankAccountNumber, BankAccountName)

---

## 15. Infrastructure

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
| PostgreSQL | Supabase (IPv4 Session Pooler) | Pool: 20, Timeout: 30s |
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

### Tech Stack

| Component | Technology | Version |
|-----------|-----------|---------|
| Framework | ASP.NET Core | .NET 10 |
| Language (backend) | C# 13 | - |
| Language (state machine) | F# 10 | - |
| ORM | Entity Framework Core | 10.0 |
| Database | PostgreSQL | 16 |
| Cache/Session | Redis | 7 |
| Message Broker | RabbitMQ | 3.x |
| Object Storage | MinIO / Supabase Storage | Latest |
| Mobile | React Native | Latest |
| Real-time | SignalR | Built-in |
| Container | Docker + Docker Compose | Latest |

---

## 16. UI/UX Design System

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

### UI Components

| Component | Purpose |
|-----------|---------|
| Card | Border + shadow + 20px radius |
| Button | Variants: primary, secondary, outline, danger, ghost, success |
| Input | 14px radius, focus ring |
| Badge | Status: success, warning, danger, info, escrow |
| Timeline | Chained-dot: green (completed), gold (active), gray (future) |
| Modal | 28px radius overlay |
| Toast | Slide-in notification with auto-dismiss |
| Bottom Nav | Fixed mobile navigation |
| Sidebar | Desktop sidebar (≥900px) |
| Flyout | Mobile drawer |

### Design System (from BRD)

- Background: `#000000` (pure black)
- Primary: `#6366F1` (electric indigo)
- Glass3D effect: `backdrop-filter: blur(11px) brightness(0.5) saturate(4)`
- Max 8 glass elements per view, disable blur on mobile

---

## 17. Admin Portal

### Location

React/TS app in `src/PayGuard.AdminWeb/`, built to `src/PayGuard.AdminApi/wwwroot/admin-react/` and served by the AdminApi at `/admin`. The vanilla `wwwroot/admin/` SPA was removed in November 2026; the React console is the only admin UI.

### Role Hierarchy

| Role | Permissions |
|------|------------|
| SuperAdmin | Full access, including admin management |
| Admin | Disputes, users, escrows, transactions |
| SupportAgent | View escrows, basic support, ping still-waiting |
| FraudAnalyst | View transactions, flag accounts |
| Viewer | Read-only dashboard |
| ConfigApprover | Approves Sensitive (Tier 2) config changes only — no Tier 3, no transaction approvals, cannot propose changes itself |

### Dashboard Features

- Summary stat cards (Users, Transactions, Escrow Volume, Revenue, Pending KYC, Active Disputes)
- Transaction Trends chart (daily/weekly/monthly with Chart.js)
- Active Transactions table (6 columns: Reference, Buyer, Seller, Item, Status, Amount)
- SLA compliance cards (KYC 24h, Dispute 48h)
- Sidebar count badges
- Configuration management with real-time search and category grouping
- Adapter provider management (`/admin#adapters`)
- Rule definitions override UI (`/admin#rules`)
- Escrow rule toggles per transition
- Degraded dependencies dashboard

### Admin Configuration

Configurations stored in `admin.system_configurations` table — runtime-switchable, governance-controlled settings controlling:
- Adapter provider routing (payment, identity, IVR)
- Lockdown mode (global freeze, per-feature block)
- Mock mode settings
- Kill switches (registration, transactions, withdrawals, releases)
- Maker-checker thresholds
- Fee percentages, timeouts, rate limits

**Governance Model:**
| Tier | Description |
|------|-------------|
| Tier 1 (Standard) | Applies immediately, single admin action |
| Tier 2 (Sensitive) | Requires maker-checker (two distinct admins) |
| Tier 3 (Critical) | Requires maker-checker + WORM audit log |

Tier 2/3 changes are queued as an approval request carrying the config key and proposed
value; **nothing is written until a second, distinct SuperAdmin approves it, and approving
applies the value** (config row updated + append-only history row marked Approved with
`ApprovedBy`/`ApprovedAt`). The review response reports what was applied. A new key
declared Tier 2/3 is created only on approval, and pending requests are scoped per key.

The tier of a **new** key is floored by its namespace, so a maker cannot self-declare an
emergency brake or credential key as Tier 1 and have it apply instantly: `lockdown.*` and
`kill-switch*` are at least Tier 2, credential-looking names (secret/password/bypass/
private_key/apikey/signing/hmac/webhook) are Tier 3, and such a key can never be created by
an approval at all (secret-ness is not carried on the request, so it would be created
non-secret and read back in plaintext). Existing keys keep their stored tier.

Approval is **tier-aware**: the review endpoint's policy is the Tier-2 one, so a Tier 3
(Critical) request is additionally checked against `SystemConfig.Tier3.Approve` per request
(`ConfigApprovalGate`), which keeps a Tier-2-only approver from applying a Critical key such
as the lockdown bypass token. Both permissions are SuperAdmin-only today, so no shipped role
exercises the difference; the check resolves permissions rather than role names so it holds if
that changes. The admin Approvals view badges Tier 3 rows and confirms explicitly before
applying one.

**Lockdown:** enforcement is route-based (`LockdownMiddleware`) for `lockdown.global` plus
the aspects `registration`, `transactions`, `releases`, `disputes`; only POST/PUT/DELETE are
gated. `GET /api/v1/system/lockdown` (anonymous) publishes the authoritative state
(`{global, aspects, active, checkedAt}`) for client apps and admin tooling.

**Environment Banner:** Color-coded (Production=Red, Staging=Yellow, Development=Blue) with text showing environment name.

---

## 18. Mobile App (React Native)

### Location

`src/PayGuard.Mobile/` — 59 TypeScript/TSX files, ~3,542 lines

### Architecture

```
SafeAreaProvider
  → ThemeProvider
    → AuthProvider
      → ToastProvider
        → SignalRProvider
          → RootNavigator
            → Screen stack
```

### Screens (20 total)

| Screen | Purpose |
|--------|---------|
| LoginScreen | Login with username/email + password |
| RegisterScreen | 4-step registration (NIN→email OTP→setup credentials) |
| DashboardScreen | Wallet balance, recent escrows |
| ContractsScreen | Active escrow contracts |
| TransactionsScreen | Transaction list |
| TransactionDetailScreen | Timeline, status, trust scores |
| PaymentLinksScreen | Payment link management |
| CreatePaymentLinkScreen | Create new payment link |
| WalletScreen | Balance and transaction history |
| DisputesScreen | Active disputes |
| DisputeDetailScreen | Dispute messages & evidence |
| NotificationsScreen | Notification list |
| KycScreen | Submit documents, verify identity |
| SettingsScreen | Preferences, theme toggle |
| ProfileScreen | User details |
| AboutScreen | App info |
| TrustScoreScreen | Two-axis trust score display |
| TrustScoreDetailsScreen | Score factors & changes |

### Key Features

- Real-time updates via SignalR (transaction status, notifications)
- Pull-to-refresh on all list screens
- Dark/light theme toggle
- Offline connectivity banner
- System lockdown banner — raised by a lockdown 503, then confirmed against
  `GET /api/v1/system/lockdown` on mount, every 60s and on app foreground, so it clears
  by itself as soon as the lockdown is lifted
- Admin blocking (admin users redirected to web portal)
- Device binding enforcement
- Toast notifications with auto-dismiss
- FCM push notification registration

---

## 19. Hardening Specifications & Compliance

### Compliance Status Summary

| Priority Tier | Total | Implemented | Partial | Deferred | Needs Decision |
|--------------|-------|-------------|---------|----------|---------------|
| P0 (Critical) | 5 | 4 | 1 | 0 | 0 |
| P1 (High) | 4 | 2 | 1 | 1 | 0 |
| P2 (Medium) | 3 | 2 | 0 | 1 | 0 |
| **Total** | **12** | **8** | **2** | **2** | **0** |

### P0 Items (Critical)

| # | Item | Status | Evidence |
|---|------|--------|----------|
| 1 | Wallet decommission | ✅ Implemented | Credits frozen, payouts route through Paystack Transfer |
| 2 | Identity verification build | ✅ Implemented | PremblyIdentityAdapter with NIN/BVN/face-match |
| 3 | Settlement mechanism wiring | ✅ Implemented | EscrowService calls TransferService |
| 4 | State machine hardening | ✅ Partial | F# enforces transitions, EscrowService has additional guards |
| 5 | Multi-BaaS provider architecture | ✅ Implemented | `IPaymentProviderAdapter` + ProviderRegistry |

### P1 Items (High)

| # | Item | Status |
|---|------|--------|
| 1 | Maker-Checker for fund release | 🔄 Partial |
| 2 | SuperAdmin Configuration System | ✅ Implemented |
| 3 | Audit log enhancements | ✅ Implemented |
| 4 | Rate limiting improvements | 🔄 Deferred |

### P2 Items (Medium)

| # | Item | Status |
|---|------|--------|
| 1 | Retention policy enforcement | 🔄 Deferred |
| 2 | Kill switch integration | ✅ Implemented |
| 3 | Test matrix (§18) | ✅ Implemented |

---

## 20. Ledger & Audit Trail

### Current Implementation

**5 append-only tables:**

| Table | Schema | Purpose | Append-only? |
|-------|--------|---------|-------------|
| `trust_score_event_ledger` | scoring | Score change history | ✅ |
| `session_event_logs` | identity | Session lifecycle events | ✅ |
| `ivr_call_logs` | escrow | IVR call records | ✅ |
| `refresh_token_usage_log` | identity | Token refresh history | ✅ |
| `audit_logs` | admin | Request audit records | ✅ (INSERT-only DB role) |

### Audit Log Hash Chaining

Each `audit_logs` record contains:
- `RecordHash` — hash of record content
- `PreviousHash` — hash of previous record
- Breaking the chain → detectable by verification job

### Unified Audit Event Pipeline (Deliberately not adopted)

`PAYGUARD_AUDIT_TRAIL_ARCHITECTURE.md` proposed a unified `audit_events` table (hash chaining,
JSONB payloads, per-partition sequence numbers). The shipped design achieves the same guarantees
through hash-chained `audit_logs` (`RecordHash`/`PreviousHash`, SHA-256) + the immudb write path
(`ImmuDbAuditService` + `ImmutableAuditOutboxWorker`), the on-demand `VerifyAuditChain` endpoint,
and the scheduled `AuditChainIntegrityWorker`; DB-role-level append-only ships as
`scripts/admin-audit-append-only.sql`. No functional gap remains — a rebuild was judged churn
with no security gain.

---

## 21. Environment Separation

### Environments

| Environment | Purpose | Real External Calls? |
|-------------|---------|---------------------|
| Local/Dev | Individual development | Never — mocked adapters only |
| Staging | Integration testing | Sandbox/test credentials only |
| Production | Real users, real money | Live credentials |

### Key Safeguards

- **Credential isolation:** Separate credentials per environment, startup assertion prevents production boot with test keys
- **Data isolation:** No real production data in Staging/Dev (anonymized)
- **Network isolation:** No network path between environments
- **Deploy gate:** Production deploy requires explicit named human approval
- **Environment banner:** Admin UI shows unambiguous color-coded environment banner
- **Break-glass access:** Time-boxed, logged, auto-expiring production DB access

### Implemented Status

- ✅ Environment banner in admin UI
- ✅ Production deploy approval gate in CI/CD
- ✅ DB append-only enforcement (triggers + INSERT-only role)
- ✅ PII masking in audit records
- ✅ Data anonymization SQL pipeline (`scripts/anonymize-for-staging.sql`)
- ✅ Production credential startup validator
- ❌ Break-glass access (P2 — not implemented)
- ❌ Config change two-person rule (P1 — planned)
- ❌ Post-deploy credential rotation (P2 — planned)

---

## 22. Regulatory Landscape

### Key Regulations & Status

| Regulation | Covers | Status |
|-----------|--------|--------|
| CBN Payment System | Licensing, custody | ✅ Non-custodial model — outside licensing perimeter |
| NDPA 2023 + GAID | Data protection | ⚠️ DCMI registration needed at scale |
| NIMC Act 2026 | NIN verification | ❓ Relying Party status — confirm with counsel |
| NCC | SMS/IVR telecoms | ❓ IVR use case — confirm with counsel |
| MLPPA 2022 | AML/CFT | ❓ SCUML registration — confirm with counsel |
| FCCPA 2018 | Consumer protection | ✅ General compliance |

### Priority Actions

1. **Now:** NDPA/DCMI registration path and DPO designation
2. **Now:** NIMC Relying Party question (Prembly's coverage)
3. **Now:** SCUML/AML registration question (BaaS partner coverage)
4. **Before scaling:** NCC confirmation on IVR use case
5. **Maturity target:** ISO 27001/27701/22301 adoption

---

## 23. Background Jobs

| Job | Interval | Description |
|-----|----------|-------------|
| `TransactionAutoCancelService` | 15 min | Cancels `AwaitingFunding` transactions after 24h |
| `TransactionAutoReleaseService` | 15 min | Releases delivered transactions after 14 days |
| `DeliveryOverdueCheckService` | 10 min | Flags overdue deliveries |
| `ReturnDeadlineCheckService` | Hourly | Flags overdue returns |
| `PendingPaymentReminderService` | Hourly | Sends reminders for unpaid transactions after 24h |
| `SessionExpiryService` | 15 min | Expires idle/absolute sessions |
| `TrustScoreCalculationService` | Hourly | Recomputes trust scores |
| `WINDOW_ROLLOFF job` | Hourly | Ages out transactions beyond 90-day window |
| `RiderReputationRollupService` | Daily | Recomputes rider reputation scores |
| `NotificationDigestService` | Daily | Sends digest of unread notifications |
| `PaymentLinkExpiryService` | 15 min | Expires stale payment links |
| `IvrRecordingCleanupService` | 24h | Cleans up old IVR recordings (90d retention) |

---

## 24. Testing & Mock Mode

### Test Coverage

| Test Project | Tests | Focus |
|-------------|-------|-------|
| PayGuard.Shared.Tests | 77 | Value objects, Result types, auth-request validation |
| PayGuard.EscrowEngine.Tests | 27 | F# property-based state machine |
| PayGuard.Escrow.Tests | 212 | Escrow service, reconciliation |
| PayGuard.Identity.Tests | 256 | Auth service, sessions, password-policy alignment |
| PayGuard.Dispute.Tests | 121 | Dispute lifecycle |
| PayGuard.Payments.Tests | 164 | Payment service, Paystack |
| PayGuard.Web.Tests | 440 (+1 skipped) | Controllers, integration |
| PayGuard.AdminApi.Tests | 285 (+10 skipped) | Admin endpoints, permission model, approval gate |
| PayGuard.SignalR.Tests | 11 | SignalR hub tests |
| **Total** | **1,593 passed + 11 skipped** | 0 failed in latest full .NET run; see `PROJECT_HEALTH_AUDIT.md`. The 10 AdminApi skips are the opt-in real-stack tests below; the 11th is `EscrowRepositoryTests.Update_SavesChanges`, which needs a live Postgres transaction. |

### Real-stack governance tests

Almost the whole Admin API suite runs on the in-memory EF provider with `IConnectionMultiplexer`
replaced by a mock. That is fast and hermetic, but it is not Postgres, and the config-governance
fixes are exactly where the difference bites: masking happens in the repository's projection, so an
in-memory read would just restate the assumption instead of testing it.

`RealStackGovernanceTests` therefore runs against a real Postgres and a real Redis. It is opt-in —
skipped unless `PAYGUARD_TEST_REAL_STACK=true` with `ConnectionStrings__Default` and
`ConnectionStrings__Redis` set — and the `admin-build-test` CI job runs it explicitly against its
Postgres/Redis service containers on every push and PR. It covers the masked-vs-raw read split, the
lockdown bypass token (unset / empty / configured / the `****` fail-open), the new-key tier floor,
credential-named keys being refused, approved-key creation, Redis key/TTL behaviour for token
blacklisting, and the migration schema check below — 10 tests.

Scope note: the harness builds each module's persistence stack rather than booting the whole Admin
host, which keeps rate limiters, background services and provider wiring out of what is meant to be
a database test.

Local runs: point it at a database you do not mind migrating, and remember the compose Redis
requires its password in the connection string:

```bash
PAYGUARD_TEST_REAL_STACK=true \
PAYGUARD_TEST_POSTGRES='Host=localhost;Port=5432;Database=payguard_realtest;Username=payguard;Password=payguard_dev' \
PAYGUARD_TEST_REDIS='localhost:6379,password=payguard_dev,abortConnect=False' \
  dotnet test tests/PayGuard.AdminApi.Tests --filter FullyQualifiedName~RealStackGovernanceTests
```

**Migrations reproduce the host's schema** (corrected September 21, 2026). An earlier revision of
this section claimed the opposite, naming `dispute.dispute_messages` as existing only via the raw
`CREATE TABLE IF NOT EXISTS` bootstrap in `Program.cs`. That was an artefact of the harness: it ran
only the Admin migrations, so a dispute table was naturally absent, and the absence was recorded as
drift. Measured properly — Dispute migrations applied to a database that started empty —
`dispute.dispute_messages`, `dispute_evidence` and `dispute_fault_links` are all created with every
hardening column (`IsAdminMessage`, `SenderRole`, `Flagged`, `FlaggedReason`, `UpdatedAt`).
`MigrationsAloneCreateTheDisputeMessageTable` asserts that instead of assuming it, so the claim
cannot silently regress; it creates a throwaway database for the occasion and drops it again,
because against a reused database the same assertions hold whether or not the migrations create
anything. The raw bootstrap remains as belt-and-braces for databases that predate those migrations.

### Mock Mode Activation

The app runs in mock mode when Paystack:SecretKey and/or Prembly:SecretKey are empty, null, or contain "mock" or "test" (case-insensitive).

### Test Profiles

These are the profiles in `src/PayGuard.Shared/MockData/MockProfiles.cs`; the mock providers pick
one by the **last digit** of the identifier presented (0/5 → profile 1, 1/6 → profile 2, …).

| # | Name | NIN | BVN | Phone | Email | Password |
|---|------|-----|-----|-------|-------|----------|
| 1 | Adebayo Okafor | 12345678910 | 22345678910 | 08011111111 | adebayo.okafor@test.com | PayGuard2024! |
| 2 | Chiamaka Eze | 12345678921 | 22345678921 | 08022222222 | chiamaka.eze@test.com | PayGuard2024! |
| 3 | Emeka Okonkwo | 12345678932 | 22345678932 | 08033333333 | emeka.okonkwo@test.com | PayGuard2024! |
| 4 | Funmilayo Balogun | 12345678943 | 22345678943 | 08044444444 | funmilayo.balogun@test.com | PayGuard2024! |
| 5 | Ibrahim Musa | 12345678954 | 22345678954 | 08055555555 | ibrahim.musa@test.com | PayGuard2024! |

The password is `PayGuard2024!` (12 characters) because Identity requires at least 12; the older
`Test@123` could never be set. Accounts are device-bound — log in with the deviceId that registered
them. Note that these profiles are created by the mock flow, not by any SQL seed.

---

## 25. Implementation Deviations & Known Gaps

### Known Deviations from Spec

| Ticket | Spec Requirement | What Was Done | Status |
|--------|-----------------|---------------|--------|
| Wallet decommission | Delete Wallet module | Kept wallet code (serves other purposes) | ✅ Acceptable |
| Settlement mechanism | Payout_accounts table | Payout info on ApplicationUser | ✅ Acceptable |
| Maker-checker | Dual approval | Stubbed but not wired | 📋 P1 deferred |
| Config versioning | Optimistic concurrency | API accepts `ExpectedVersion` but doesn't enforce | 📋 Not implemented |
| Tier-based access | Tier 0/1/2 | All config endpoints are SuperAdmin-only | 📋 Not implemented |

### Known Gaps

| Gap | Severity | Status |
|-----|----------|--------|
| No real telephony credentials configured | Medium | 📋 Set env vars for production |
| Settlement velocity KPI dashboard | Low | 📋 Future enhancement |
| Money columns not migrated to integer kobo | Low | 📋 Business decision pending |
| Face-match confidence threshold hardcoded | Low | 📋 Make configurable |
| NIN/BVN/biometric data retention period | Medium | 📋 Legal sign-off needed |

---

## 26. Outstanding Audit Findings

### P2 Items (Not Yet Implemented)

| # | Item | Description |
|---|------|-------------|
| 1 | Retention/export | Configurable retention + verifiable audit export |
| 2 | Break-glass access | Emergency admin bypass with auto-notification |
| 3 | Config change two-person rule | Require second admin approval |
| 4 | Post-deploy credential rotation | Automated rotation after deployments |
| 5 | Staging DB auto-refresh | Scheduled refresh from anonymized production |
| 6 | Error events data model | `error_events` table for trend analysis |

### P1 Items (Previously Implemented)

All 16 items from 7 implementation sessions completed:
- ✅ Correlation ID middleware
- ✅ Enhanced ExceptionHandlingMiddleware with ErrorCatalog
- ✅ AuditLog hash chaining
- ✅ Central ErrorCatalog (22 exception mappings)
- ✅ ActorType on audit records
- ✅ Unified audit endpoint
- ✅ Environment banner
- ✅ Production deploy gate
- ✅ DB append-only enforcement
- ✅ PII masking in audit records
- ✅ DependencyHealthMonitor
- ✅ Degraded dependencies dashboard
- ✅ Failure injection tests
- ✅ Data anonymization pipeline

---

## 27. Project Completion Status

### Sprint Summary

| Sprint | Focus | Stories | Complete |
|--------|-------|---------|----------|
| 1 | Foundation & Core Infrastructure | 14 | 100% |
| 2 | Identity & Auth | 10 | 100% |
| 3 | Escrow Engine & Transactions | 9 | 100% |
| 4b | Payment Links & Fee Model | 10 | 100% |
| 5 | KYC, Trust & Fraud | 20 | 100% |
| 6 | Disputes, Notifications & Real-time | 14 | 100% |
| 7 | Admin Portal & Audit | 10 | 100% |
| 8 | Testing, Security & Polish | 15 | 100% |
| 9 | Production Readiness | 12 | 100% |
| 10 | Mobile Phase 1: Scaffold & Auth | 12 | 100% |
| 11 | Mobile Phase 2: Core Screens | 15 | 100% |
| 12 | Mobile Phase 3: Admin, Real-time & Polish | 11 | 100% |

**Feature inventory: 114/114 backend stories and 38/38 mobile stories are tracked as implemented; operational verification is not equivalent to story completion. Latest full .NET run: 1,572 passed, 10 skipped, 0 failed.**

### System Implementation Confidence (Spec vs. Codebase)

| Spec Area | Overall Status |
|-----------|---------------|
| Escrow Orchestration | ✅ ~98% |
| Dispatch Architecture (IVR) | ✅ ~96% |
| Delivery & Return Flow | ✅ ~97% |
| Session Management | ✅ ~99.9% |
| Trust Score — Backend | ✅ ~99.9% |
| Trust Score — Frontend | ✅ ~97% |
| System As-Built Docs | ✅ ~95% |

---

> **See Also:** `PAYGARD_SETUP_AND_OPS.md` (ops guide) | `PAYGARD_SPECIFICATIONS.md` (hardening specs) | `docs/adr/` (ADRs) | `docs/System_Specs/` (full spec details)
> **Document Version:** 2.1 — Consolidated | **Last Updated:** August 7, 2026 | **Validation detail:** `PROJECT_HEALTH_AUDIT.md`
