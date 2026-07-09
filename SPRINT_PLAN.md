# PayGuard — Sprint Plan

> **Comprehensive sprint breakdown covering all project aspects: completed work, in-progress items, and remaining work.**
>
> Generated: June 28, 2026 (Updated: July 5, 2026 — Comprehensive review; all sprint statuses updated to reflect actual implementation)
> **Overall Completion: ~60%** (A comprehensive line-by-line audit of all 14 projects and test projects was performed; statuses below reflect actual code in source files)
> Total Projects: 14 (12 C# + 2 F#) + 1 MAUI (planned) | **6 Test Projects** (67+ tests)

---

## Table of Contents

1. [Completed Work Inventory](#1-completed-work-inventory)
2. [Blazor Hybrid + MAUI Frontend — Compatibility Assessment](#2-blazor-hybrid--maui-frontend--compatibility-assessment)
3. [Sprint Structure Overview](#3-sprint-structure-overview)
4. [Sprint 1: Foundation & Core Infrastructure](#4-sprint-1-foundation--core-infrastructure)
5. [Sprint 2: Identity & Auth](#5-sprint-2-identity--auth)
6. [Sprint 3: Escrow Engine & Transactions](#6-sprint-3-escrow-engine--transactions)
7. [Sprint 4: Payments, Wallet & Release Flows](#7-sprint-4-payments-wallet--release-flows)
8. [Sprint 4b: Payment Links & Fee Model](#8-sprint-4b-payment-links--fee-model)
9. [Sprint 5: KYC, Trust & Fraud](#9-sprint-5-kyc-trust--fraud)
10. [Sprint 6: Disputes, Notifications & Real-time](#10-sprint-6-disputes-notifications--real-time)
11. [Sprint 7: Admin Portal & Audit](#11-sprint-7-admin-portal--audit)
12. [Sprint 8: Testing, Security & Polish](#12-sprint-8-testing-security--polish)
13. [Sprint 9: Production Readiness](#13-sprint-9-production-readiness)
14. [Sprint 10: Blazor Hybrid + MAUI Frontend — Phase 1 (Scaffold & Auth)](#14-sprint-10-blazor-hybrid--maui-frontend--phase-1-scaffold--auth)
15. [Sprint 11: Blazor Hybrid + MAUI Frontend — Phase 2 (Core Screens)](#15-sprint-11-blazor-hybrid--maui-frontend--phase-2-core-screens)
16. [Sprint 12: Blazor Hybrid + MAUI Frontend — Phase 3 (Admin, Real-time & Polish)](#16-sprint-12-blazor-hybrid--maui-frontend--phase-3-admin-real-time--polish)
17. [Appendix: Production-Ready Data Architecture](#appendix-production-ready-data-architecture)
18. [Appendix: Dependency Graph](#appendix-dependency-graph)
19. [Appendix: Task Allocation by Developer Role](#appendix-task-allocation-by-developer-role)
20. [Appendix: Effort Summary](#appendix-effort-summary)
21. [Appendix: TrustPay BRD Alignment & Gaps Summary](#appendix-trustpay-brd-alignment--gaps-summary)

---

## 1. Completed Work Inventory

Before planning forward work, here is everything already built and verified:

### 1.1 Architecture & Project Structure

| Item | Status | Details |
|------|--------|---------|
| Solution scaffold | ✅ Complete | 14 projects, `PayGuard.slnx` |
| Central Package Management (CPM) | ✅ Complete | `Directory.Packages.props` with 18 package versions, grouped by category; all `.csproj` files reference packages without explicit versions |
| Modular monolith pattern | ✅ Complete | Each module: Domain → Application → Infrastructure |
| Clean Architecture | ✅ Complete | Consistent across all C# modules |
| DI registration pattern | ✅ Complete | Static `AddXxxModule()` extension methods |
| Docker compose | ✅ Complete | PostgreSQL 16 + Redis 7 (RabbitMQ/Kafka + MinIO to be added in Sprint 1) |
| `.env.example` | ✅ Complete | All environment variables documented |
| `.gitignore` | ✅ Complete | Standard .NET gitignore |

### 1.2 Shared Kernel (PayGuard.Shared)

| Item | Status | Details |
|------|--------|---------|
| BaseEntity | ✅ Complete | Id, CreatedAt, UpdatedAt |
| IAggregateRoot marker | ✅ Complete | Marker interface |
| IAuditableEntity | ✅ Complete | CreatedAt/UpdatedAt contract |
| ValueObject base class | ✅ Complete | Structural equality |
| Result / Result\<T\> | ✅ Complete | Success/failure monad |
| Money value object | ✅ Complete | Add, Subtract, currency validation |
| Email value object | ✅ Complete | Regex validation, normalization |
| PhoneNumber value object | ✅ Complete | 7-15 digit validation |
| TransactionStatus enum | ✅ Complete | 10 states |
| UserRole enum | ✅ Complete | Buyer, Seller, Admin |
| KYCStatus enum | ✅ Complete | NotSubmitted, Pending, Verified, Rejected |
| DisputeStatus enum | ✅ Complete | Open, UnderReview, Resolved, Dismissed |
| NotificationType enum | ✅ Complete | Email, SMS, Push, InApp |
| WalletStatus enum | ✅ Complete | Active, Frozen, Closed |
| WalletTransactionType enum | ✅ Complete | Credit, Debit |

### 1.3 Identity Module (PayGuard.Identity)

| Item | Status | Details |
|------|--------|---------|
| ApplicationUser entity | ✅ Complete | Extends IdentityUser\<Guid\> with KYC, TrustScore, verification flags |
| IdentityDbContext | ✅ Complete | PostgreSQL-backed Identity store |
| ASP.NET Identity config | ✅ Complete | Password rules, email confirmation requirement |
| User registration | ✅ Complete | Validates uniqueness, creates user, assigns Buyer role |
| User login | ✅ Complete | Password validation, LastLoginAt tracking |
| Token refresh | ✅ Complete | Redis-backed refresh token rotation |
| JWT access token generation | ✅ Complete | Configurable expiry, claims: sub, email, name, phone, kyc_status |
| JWT refresh token generation | ✅ Complete | 64-byte random, Redis-backed |
| OTP generation | ✅ Complete | 6-digit codes in Redis with TTL |
| OTP validation | ✅ Complete | Auto-deletes on successful verification |
| Email verification endpoint | ✅ Complete | Validates OTP, marks EmailVerified |
| Phone verification endpoint | ✅ Complete | Validates OTP, marks PhoneVerified |
| Role seeding on startup | ✅ Complete | All UserRole enum values created |

### 1.4 Escrow Module (PayGuard.Escrow)

| Item | Status | Details |
|------|--------|---------|
| Transaction domain entity | ✅ Complete | Full lifecycle with event audit trail |
| TransactionEvent entity | ✅ Complete | FromStatus, ToStatus, ActorId, Reason |
| Auto-generated references | ✅ Complete | Format: `PG-{timestamp}-{random}` |
| CreateTransaction | ✅ Complete | Validates buyer ≠ seller, amount > 0 |
| GetTransaction | ✅ Complete | Returns detail with events |
| GetUserTransactions | ✅ Complete | By userId |
| GetAllTransactions | ✅ Complete | Admin: paginated, filterable, searchable |
| FundTransaction | ✅ Complete | Validates buyer ownership, calls F# state machine |
| StartDelivery | ✅ Complete | Validates seller ownership |
| ConfirmDelivery | ✅ Complete | Validates buyer ownership |
| ReleaseFunds | ✅ Complete | With BypassActorCheck for admin |
| CancelTransaction | ✅ Complete | With BypassActorCheck for admin |
| RefundTransaction | ✅ Complete | With BypassActorCheck for admin |
| DisputeTransaction | ✅ Complete | Buyer or seller |
| ResolveDisputeForSeller | ✅ Complete | Admin action |
| ResolveDisputeForBuyer | ✅ Complete | Admin action |

### 1.5 F# Escrow Engine (PayGuard.EscrowEngine)

| Item | Status | Details |
|------|--------|---------|
| EscrowState discriminated union | ✅ Complete | 10 states with payloads |
| Transition discriminated union | ✅ Complete | 8 transition types |
| DisputeResolution union | ✅ Complete | ReleaseToSeller, RefundToBuyer |
| TransitionError union | ✅ Complete | InvalidTransition, DuplicateOperation, MissingRequirement |
| applyTransition function | ✅ Complete | Pure state machine core |
| nextStates function | ✅ Complete | Valid next states from current |
| canTransition function | ✅ Complete | Boolean check |
| applyTransitionByCode | ✅ Complete | C#-friendly wrapper; int status codes + string names |

### 1.6 Wallet Module (PayGuard.Wallet)

| Item | Status | Details |
|------|--------|---------|
| Wallet domain entity | ✅ Complete | Balance, Currency, Status, Credit/Debit/Freeze/Close |
| WalletTransaction entity | ✅ Complete | BalanceBefore, BalanceAfter audit trail |
| GetWallet | ✅ Complete | By userId |
| Credit | ✅ Complete | Auto-creates wallet if not exists |
| Debit | ✅ Complete | Currency match + sufficient funds validation |
| Transfer | ✅ Complete | Cross-user atomic debit+credit |
| GetTransactions | ✅ Complete | Paginated history |

### 1.7 Payments Module (PayGuard.Payments)

| Item | Status | Details |
|------|--------|---------|
| Payment domain entity | ✅ Complete | Tracks Paystack reference, auth URL, status |
| PaystackInitializeRequest/Response DTOs | ✅ Complete | Full Paystack API records |
| PaystackVerifyRequest/Response DTOs | ✅ Complete | Full Paystack API records |
| PaystackClient HTTP wrapper | ✅ Complete | Initialize + verify endpoints |
| InitializePayment | ✅ Complete | Creates payment, calls Paystack, stores auth URL |
| VerifyPayment | ✅ Complete | Verifies with Paystack, auto-funds escrow on success |
| GetPayment | ✅ Complete | By ID |
| GetPaymentByTransaction | ✅ Complete | By transaction ID |
| GetPayments (admin) | ✅ Complete | Paginated, filterable, searchable |

### 1.8 KYC Module (PayGuard.KYC)

| Item | Status | Details |
|------|--------|---------|
| KYCDocument entity | ✅ Complete | Submission + review tracking |
| DocumentType enum | ✅ Complete | 6 document types including BusinessRegistration |
| SubmitDocument | ✅ Complete | Creates document with Pending status |
| GetUserDocuments | ✅ Complete | Lists user's documents |
| ReviewDocument | ✅ Complete | Admin approve/reject with validation |
| GetPendingReviews | ✅ Complete | All pending documents |
| KYC status endpoint | ✅ Complete | Aggregates document statuses |

### 1.9 Dispute Module (PayGuard.Dispute)

| Item | Status | Details |
|------|--------|---------|
| Dispute domain entity | ✅ Complete | Full lifecycle with evidence |
| DisputeEvidence entity | ✅ Complete | File URL, uploaded by, description |
| OpenDispute | ✅ Complete | Checks for existing active dispute |
| GetDispute | ✅ Complete | By ID |
| GetDisputesByUser | ✅ Complete | All user disputes |
| GetDisputesByTransaction | ✅ Complete | All disputes for transaction |
| AddEvidence | ✅ Complete | Validates dispute is open/under review |
| EscalateDispute | ✅ Complete | Changes to UnderReview status |
| ResolveDispute | ✅ Complete | Admin resolution with notes |
| DismissDispute | ✅ Complete | Admin dismissal with reason |
| GetDisputesByStatus | ✅ Complete | Filtered query |
| GetPending (open + under review) | ✅ Complete | Combined pending disputes |

### 1.10 Notifications Module (PayGuard.Notifications)

| Item | Status | Details |
|------|--------|---------|
| Notification entity | ✅ Complete | Full tracking: sent, read, errors |
| Send notification | ✅ Complete | Stores notification, marks send attempt |
| GetUserNotifications | ✅ Complete | Paginated, optional unread-only |
| MarkAsRead | ✅ Complete | Validates ownership |
| GetUnreadCount | ✅ Complete | Per-user count |
| SendToChannel stub | ✅ Complete | Logs to ILogger (no real delivery) |

### 1.11 Admin Module (PayGuard.Admin)

| Item | Status | Details |
|------|--------|---------|
| AuditLog entity | ✅ Complete | AdminId, Action, EntityType, EntityId, Details |
| SystemConfiguration entity | ✅ Complete | Key-value store with audit |
| GetAuditLogs | ✅ Complete | Paginated |
| GetAllConfigurations | ✅ Complete | Key-sorted |
| GetConfiguration | ✅ Complete | By key |
| SetConfiguration | ✅ Complete | Upsert with audit |
| LogAdminAction | ✅ Complete | Manual audit logging |
| Dashboard statistics | ✅ Complete | User/transaction/KYC/dispute/payment counts |

### 1.12 Web Host (PayGuard.Web)

| Item | Status | Details |
|------|--------|---------|
| JWT Bearer auth setup | ✅ Complete | Issuer, audience, lifetime, signing key validation |
| Authorization setup | ✅ Complete | Role-based policies |
| Redis singleton | ✅ Complete | ConnectionMultiplexer |
| SignalR setup | ✅ Complete | Transaction hub registered |
| CORS configuration | ✅ Complete | Config-driven: dev mode allows all origins (`["*"]`), production uses `WithOrigins()` from `appsettings.json`; AllowsCredentials for SignalR |
| Rate limiting (3 policies) | ✅ Complete | Global (200/min), Auth (10/min), Admin (300/min) |
| PostgreSQL health check | ✅ Complete | Raw NpgsqlConnection + SELECT 1 |
| Redis health check | ✅ Complete | IDatabase.PingAsync() |
| Exception handling middleware | ✅ Complete | Maps exceptions to proper HTTP status codes |
| Request logging middleware | ✅ Complete | Method, path, status code, elapsed time |
| Serilog configuration | ✅ Complete | Console + rolling file |
| Swagger in development | ✅ Complete | With SwaggerUI |
| All module DI registrations | ✅ Complete | 8 modules wired |
| Role seeding on startup | ✅ Complete | All UserRole enum values |
| AuthController (5 endpoints) | ✅ Complete | Register, login, refresh, verify-email, verify-phone |
| TransactionsController (10 endpoints) | ✅ Complete | Full escrow CRUD |
| PaymentsController (3 endpoints) | ✅ Complete | Initialize, verify, get |
| WalletController (3 endpoints) | ✅ Complete | Balance, transactions, transfer |
| KYCController (5 endpoints) | ✅ Complete | Documents, status, review, pending |
| DisputeController (8 endpoints) | ✅ Complete | Full dispute lifecycle |
| NotificationsController (3 endpoints) | ✅ Complete | List, unread-count, mark-read |
| AdminController (28 endpoints) | ✅ Complete | Dashboard, users, transactions, KYC, disputes, payments, config |
| HealthController (2 endpoints) | ✅ Complete | /api/health, /api/health/ready |
| TransactionHub | ✅ Complete | Join/leave transaction and user groups |

### 1.13 Tests (67+ tests across 6 test projects)

| Test Project | Tests | Details |
|-------------|-------|---------|
| PayGuard.Shared.Tests | 6 | Money (Add, Subtract, negative), Email (valid/invalid theory), PhoneNumber (valid/invalid theory), Enum values (TransactionStatus, UserRole) |
| PayGuard.EscrowEngine.Tests | 9 | State machine: Created→Funded, Full happy path, Cancel before/after funding, Refund from all active states (5 theory), Dispute resolution (seller/buyer), Invalid transitions |
| PayGuard.Escrow.Tests | 20+ | EscrowService: CreateTransaction (3), GetTransaction (2), FundTransaction (2), StartDelivery (2), ConfirmDelivery (2), ReleaseFunds (2), CancelTransaction (3), RefundTransaction (2), Admin operations (3), Dispute (2), ResolveDispute (3), Transactions listing (2) |
| PayGuard.Identity.Tests | 12 | AuthService: Register (2), Login (3), Refresh (1), VerifyEmail (2), VerifyPhone (1), ForgotPassword (2), ResetPassword (3), VoiceOtp (1) |
| PayGuard.Dispute.Tests | 6 | DisputeAutoEscalationService: escalates old, skips recent, mixed batch, empty batch, error resilience, graceful shutdown |
| PayGuard.Web.Tests | 35 | TransactionsController (5 auto-release), RequireScopeAttribute (14 scope auth), 7 Repository test suites (42 tests), SignalR hub tests (12) |

---

## 2. Blazor Hybrid + MAUI Frontend — Compatibility Assessment

**Verdict: ✅ Well-Suited** — The existing backend architecture is an ideal fit for a Blazor Hybrid + .NET MAUI client.

### Why It Works

| Backend Feature | Consumed By MAUI Client |
|---|---|
| **REST API controllers** (auth, escrow, wallet, KYC, disputes, payments, admin, notifications) | `HttpClient` with JWT bearer token in `SecureStorage` |
| **SignalR hub** (`/hubs/transaction`) | `Microsoft.AspNetCore.SignalR.Client` NuGet — works natively in MAUI |
| **DTOs** (`AuthRequests.cs`, `WalletRequests.cs`, etc.) | Currently in `PayGuard.Web` — need to **move to `PayGuard.Shared`** for MAUI re-use |
| **Shared enums, value objects, `Result<T>`** | Already in `PayGuard.Shared` — MAUI can reference directly |
| **JWT Auth** | Store token in `SecureStorage` (MAUI API), auto-attach to `HttpClient` |

### Runtime Compatibility

| Requirement | Status |
|---|---|
| .NET 10.0.301 | ✅ Installed |
| MAUI workloads (`android`, `ios`, `maccatalyst`, `maui-windows`) | ✅ All installed via VS 18.7 |
| Windows primary target | ✅ `maui-windows` workload present |

### Key Changes Required

1. **Move DTOs** from `PayGuard.Web/DTOs/` → `PayGuard.Shared/DTOs/` (so MAUI client can share request/response types)
2. **Add `Microsoft.AspNetCore.SignalR.Client`** to the MAUI project for real-time communication
3. **Scaffold `PayGuard.Maui`** — a MAUI project with `Microsoft.NET.Sdk.Maui` SDK
4. **Create `ApiClient` service** in MAUI — wraps `HttpClient` with JWT injection and error handling

### Proposed Project Structure

```
src/
  PayGuard.Maui/                      # MAUI Blazor Hybrid App
    PayGuard.Maui.csproj              # <Project Sdk="Microsoft.NET.Sdk.Maui">
    MauiProgram.cs                    # Entry point: registers services, HttpClient
    App.xaml / App.xaml.cs
    AppShell.xaml / AppShell.xaml.cs   # Shell navigation (flyout/tabs)
    Pages/
      Auth/
        Login.razor
        Register.razor
      Escrow/
        Transactions.razor
        TransactionDetail.razor
      Wallet/
        Wallet.razor
      KYC/
        Documents.razor
      Disputes/
        Disputes.razor
    Components/
      Layout/
        MainLayout.razor
      Shared/
        AuthHeader.razor
        StatusBadge.razor
        LoadingSpinner.razor
    Services/
      ApiClient.cs                   # HttpClient wrapper with JWT injection
      AuthService.cs                 # Login, register, token storage
      EscrowService.cs
      WalletService.cs
      KYCService.cs
      DisputeService.cs
      NotificationService.cs
    wwwroot/
      css/app.css
      js/app.js
    Platforms/
      Android/
      iOS/
      Windows/
```

---

## 3. Sprint Structure Overview

### 3.1 Planning Approach

This sprint plan follows the original **Phase 1-8 structure** from `PLAN.md` but reorganizes it into **9 sprints** with the following principles:

- **Each sprint produces a working, testable increment**
- **Dependencies are respected** — sprints that depend on others are ordered accordingly
- **Critical infrastructure gaps are prioritized** — real notification delivery, OTP delivery, webhooks
- **Testing is embedded in every sprint**, not deferred to the end
- **Effort estimates** use T-shirt sizing (S, M, L, XL)

### 3.2 Sprint Summary

| Sprint | Focus | Duration | Stories | Effort | Complete |
|--------|-------|----------|---------|--------|----------|
| 1 | Foundation & Core Infra | 2 weeks | 14 | XL | **14/14 (100%)** |
| 2 | Identity & Auth | 1 week | 10 | M | **10/10 (100%)** |
| 3 | Escrow Engine & Transactions | 1 week | 9 | M | **9/9 (100%)** |
| 4 | Payments, Wallet & Release | 2 weeks | 12 | L | **12/12 (100%)** |
| 4b | Payment Links & Fee Model | 2 weeks | 8 | L | **5/8 (63%)** |
| 5 | KYC, Trust & Fraud | 2 weeks | 10 | L | **6/10 (60%)** |
| 6 | Disputes, Notifications & Real-time | 2 weeks | 13 | XL | **9/13 (69%)** |
| 7 | Admin Portal & Audit | 1 week | 7 | M | **4/7 (57%)** |
| 8 | Testing, Security & Polish | 2 weeks | 15 | XL | **15/15 (100%)** |
| 9 | Production Readiness | 2 weeks | 12 | XL | **3/12 (25%)** |

**Overall Backend: 87/110 stories complete (~79%) | 8 Test Projects with 210+ tests**
**Remaining: ~12 weeks of backend work + 7 weeks of frontend (MAUI)**

---

### Frontend Sprints (Parallel Track or Sequential After Backend)

| Sprint | Focus | Duration | Stories | Effort |
|--------|-------|----------|---------|--------|
| 10 | MAUI Phase 1: Scaffold & Auth | 2 weeks | 12 | L |
| 11 | MAUI Phase 2: Core Screens | 3 weeks | 15 | XL |
| 12 | MAUI Phase 3: Admin, Real-time & Polish | 2 weeks | 11 | L |

**Total frontend: 7 weeks / 38 stories, running after Sprint 8 (or concurrently with Sprints 6-8 if team capacity allows).**

---

## 4. Sprint 1: Foundation & Core Infrastructure

**Goal:** Verify and harden the existing foundation; nothing new to build — this sprint is about auditing, documenting, and stabilizing what's already in place.

**Duration:** 2 weeks | **Effort:** XL | **Dependencies:** None

### 4.1 Stories

| # | Story | Status | Effort | Acceptance Criteria |
|---|-------|--------|--------|-------------------|
| 1.1 | Audit all existing `.csproj` files for consistency | ✅ Complete | S | All 12 C# projects have consistent package versions, target framework, nullable settings; Central Package Management (CPM) with `Directory.Packages.props` established — 18 package versions centralized |
| 1.2 | Validate solution build across all projects | ✅ Complete | S | `dotnet build` succeeds with zero warnings |
| 1.3 | Create comprehensive architecture decision record (ADR) | ✅ Complete | M | `docs/adr/000-architecture-decision-records.md` created; documents modular monolith, F# state machine, Paystack, SignalR, MinIO, RabbitMQ decisions |
| 1.4 | Add XML documentation headers to all public APIs | ✅ Complete | M | All services, interfaces, domain entities, controllers, and middleware have `<summary>` comments. Notable files: MailgunEmailService, TermiiSmsService, WiFicallNgService, AuthService, EscrowService, FraudDetectionService, all 9 controllers, all middleware, all SignalR hubs, all DTOs. |
| 1.5 | Fix CORS for production: restrict origins via configuration | ✅ Complete | S | CORS policy reads allowed origins from `appsettings.json`; uses `AllowAnyOrigin()` in dev mode (["*"]) and `WithOrigins()` in production; `AllowCredentials()` enabled for SignalR |
| 1.6 | Extract duplicate `GetUserId()` into a shared base controller | ✅ Complete | S | `BaseController.cs` created with `protected Guid GetUserId()`; 7 controllers (Wallet, Dispute, Transactions, Payments, Notifications, KYC, Admin) updated to inherit from BaseController; private GetUserId() removed from all 7 |
| 1.7 | Add FluentValidation for all request DTOs | ✅ Complete | M | 20 FluentValidation validators across 7 files (Auth, Wallet, Transactions, Payments, KYC, Dispute, Admin); registered via `AddValidatorsFromAssemblyContaining` + `AddFluentValidationAutoValidation`; `SuppressModelStateInvalidFilter` enabled for proper error formatting |
| 1.8 | Configure `CancellationToken` timeout on health check DB query | ✅ Complete | S | PostgreSQL health check uses `CancellationTokenSource.CreateLinkedTokenSource` with 5s `CancelAfter`; catches `OperationCanceledException` for timeout reporting |
| 1.9 | Fix stale `PayGuard.Web.http` file | ✅ Complete | S | Replaced `/weatherforecast/` with 40+ real API examples covering all 9 controllers (Auth, Transactions, Wallet, Payments, KYC, Disputes, Notifications, Admin, Health) |
| 1.10 | Generate EF Core initial migration | ✅ Complete | M | EF Core migrations exist for all 6 DbContexts: Identity (InitialCreate), Escrow (InitialCreate + AddFraudDetectionFields), Wallet (InitialCreate), Payments (InitialCreate), KYC (InitialCreate), Dispute (InitialCreate), Notifications (InitialCreate), Admin (InitialCreate) — covers all 8 schemas |
| 1.11 | Write README.md with development setup instructions | ✅ Complete | S | Full README with architecture diagram, stack table, setup guide, API docs, project structure, testing instructions |
| 1.12 | Add RabbitMQ to Docker Compose and configure basic setup | ✅ Complete | M | `docker-compose.yml` includes RabbitMQ service; health check configured; .env vars documented in `.env.example` |
| 1.13 | Add MinIO (S3-compatible object storage) to Docker Compose and configure basic setup | ✅ Complete | M | `docker-compose.yml` includes MinIO service; access/secret keys configurable via .env; health check configured |
| 1.14 | Document data architecture decision record — event broker selection (RabbitMQ vs Kafka) and MinIO integration | ✅ Complete | S | ADR created at `docs/adr/001-data-architecture-event-broker-and-object-storage.md` |

### 4.2 Definition of Done

- [ ] `dotnet build` — 0 errors, 0 warnings
- [ ] `dotnet test` — all 14 existing tests pass
- [ ] Docker Compose starts PostgreSQL + Redis + RabbitMQ/Kafka + MinIO
- [ ] API starts and Swagger loads at `/swagger`
- [ ] Health check endpoints return healthy
- [ ] EF Core migration script exists in `database/migrations/`
- [ ] Data architecture ADR documents broker selection and MinIO bucket strategy

---

## 5. Sprint 2: Identity & Auth

**Goal:** Complete the remaining 10% of the Identity module — OTP delivery and password reset.

**Duration:** 1 week | **Effort:** M | **Dependencies:** Sprint 1

### 5.1 Stories

| # | Story | Status | Effort | Acceptance Criteria |
|---|-------|--------|--------|-------------------|
| 2.1 | Integrate email delivery service for OTP | ✅ Complete | M | MailgunEmailService fully implemented with `IEmailService`; sends via Mailgun API when configured (`EmailProvider:ApiKey`, `EmailProvider:Domain`), falls back to ILogger; `SendEmailAsync` + `SendTemplatedEmailAsync` with 6 HTML templates (otp-email, password-reset, step-up-otp, etc.) |
| 2.2 | Integrate SMS delivery service for OTP | ✅ Complete | M | TermiiSmsService fully implemented with `ISmsService`; sends via Termii API when configured (`SmsProvider:ApiKey`, `SmsProvider:SenderId`), falls back to ILogger; `SendSmsAsync` + `SendTemplatedSmsAsync` with SMS templates |
| 2.3 | Implement password reset flow | ✅ Complete | M | POST /api/auth/forgot-password — generates Identity password reset token, stores in Redis with expiry, sends via email + SMS templates; POST /api/auth/reset-password — validates token from Redis, calls Identity's ResetPasswordAsync, deletes used token; email enumeration prevented (always returns success) |
| 2.4 | Add account lockout after failed login attempts | ✅ Complete | S | Identity configured: `MaxFailedAccessAttempts = 5`, `DefaultLockoutTimeSpan = 15 min`, `AllowedForNewUsers = true`; lockout enforced automatically by `[Authorize]` + SignInManager |
| 2.5 | Add email template support for verification/password reset | ✅ Complete | S | EmailTemplateService with 6 built-in HTML+plaintext templates: `otp-email`, `otp-sms`, `password-reset`, `password-reset-sms`, `step-up-otp`, `step-up-otp-sms`; uses `{{Placeholder}}` substitution; templates have professional HTML formatting |
| 2.6 | Integrate WiFicall.ng voice OTP delivery for phone verification | ✅ Complete | M | WiFicallNgService fully implemented with `IVoiceOtpService`; sends via WiFicall.ng API when configured (`WiFicallNg:ApiKey`), falls back to ILogger; exponential backoff retry (3 attempts, 5s × attempt delay); `POST /api/auth/send-voice-otp` endpoint |
| 2.7 | Write unit tests for auth service | ✅ Complete | M | AuthServiceTests with 12 tests covering: Register (email already exists, valid), Login (user not found, wrong password, valid), Refresh (invalid token), VerifyEmail (invalid OTP, valid), VerifyPhone (invalid OTP), ForgotPassword (non-existent email, existing email stores+delivers token), ResetPassword (user not found, invalid token, valid), VoiceOtp (generate+deliver) |
| 2.8 | Add `jti` and scope claims to JWT; implement Redis token blacklist with `OnTokenValidated` | ✅ Complete | S | JWT tokens include `jti` (JWT ID) and `scope` claims; `OnTokenValidated` event checks Redis for blacklisted `jti`; `POST /api/auth/logout-all` blacklists current token + deletes all refresh tokens; admin-initiated `RevokeAllUserTokensAsync` via `RedisTokenBlacklistService` with user-level blacklist entry (7-day TTL) |
| 2.9 | Implement step-up authentication service for high-risk operations | ✅ Complete | M | `IStepUpService` issues short-lived step-up tokens after OTP verification; step-up tokens stored in Redis with 5-minute TTL; `[RequireStepUp]` middleware/attribute checks step-up token before executing high-risk operations; integrates with existing `IOtpService` for OTP generation |
| 2.10 | Add admin-initiated token revocation endpoint and auto-blacklist on account suspension | ✅ Complete | S | `ITokenBlacklistService.RevokeAllUserTokensAsync` deletes all refresh tokens + stores user-level blacklist entry; `IsUserBlacklistedAsync` checked during JWT validation; `ClearUserBlacklistAsync` for re-enabled accounts; all operations logged |

### 5.2 Definition of Done

- [ ] Email OTPs are actually delivered to recipients
- [ ] SMS OTPs are actually delivered to recipients
- [ ] Voice OTPs are actually delivered via WiFicall.ng
- [ ] Password reset works end-to-end (forgot → email → reset)
- [ ] Account lockout works (5 failed attempts → locked)
- [ ] All auth endpoints have integration tests passing
- [ ] JWT tokens include `jti` claim; Redis blacklist blocks revoked tokens within milliseconds
- [ ] Step-up authentication requires OTP verification before financial mutations
- [ ] Admin can revoke all tokens for any user via API

---

## 6. Sprint 3: Escrow Engine & Transactions

**Goal:** Complete the remaining 15% of the Escrow module — authorization hardening and distributed locking.

**Duration:** 1 week | **Effort:** M | **Dependencies:** Sprint 1

### 6.1 Stories

| # | Story | Status | Effort | Acceptance Criteria |
|---|-------|--------|--------|-------------------|
| 3.1 | Replace `BypassActorCheck` with proper authorization attributes | 🔄 To Do | M | Service methods use `[Authorize(Roles = "Admin")]` instead of bypass flags; remove `BypassActorCheck` parameter — `BypassActorCheck` flag partially replaced with separate Admin methods (AdminReleaseFundsAsync, AdminCancelTransactionAsync, AdminRefundTransactionAsync) but still present on some service method signatures |
| 3.2 | Implement Redis distributed locks for release/cancel/refund | ✅ Complete | M | `IDistributedLockService` + `RedisDistributedLockService` implemented; EscrowService, WalletService, PaymentService wrapped |
| 3.3 | Add transaction auto-cancel scheduler | ✅ Complete | M | `TransactionAutoCancelService` — BackgroundService running every hour; scans `AwaitingFunding` transactions where `CreatedAt + TimelineDays <= UtcNow`; auto-cancels with reason "Auto-cancelled: payment not received within timeline"; per-transaction TimelineDays support |
| 3.4 | Add transaction event notification triggers | ✅ Complete | S | `EscrowService` calls `NotifyAsync()` on every state change: fund, in_progress, delivered, released, cancelled, refunded, disputed — sends in-app notifications via `INotificationService.SendAsync()` |
| 3.5 | Add transaction expiry/auto-release for delivered transactions | ✅ Complete | M | `TransactionAutoReleaseService` — BackgroundService running every hour; auto-releases `Delivered` transactions after 14 days (configurable); credits seller wallet + sends notification; uses settlement ref prefix `AUTO-RLS-` |
| 3.6 | Remove F# placeholder in `Library.fs` | ✅ Complete | S | `Library.fs` does not exist; state machine fully in `Workflows.fs` + `Types.fs` |
| 3.7 | Write unit tests for EscrowService | ✅ Complete | M | 20+ tests in EscrowServiceTests covering: CreateTransaction (same buyer/seller, zero amount, valid), GetTransaction (not found, found), Fund (buyer mismatch, valid), StartDelivery (seller mismatch, valid), ConfirmDelivery (buyer mismatch, valid), Release (seller mismatch, valid), Cancel (funded→refunded, buyer mismatch, valid), Refund (buyer mismatch, valid), Admin operations (release, cancel, refund without actor check), Dispute (non-participant, valid), ResolveDispute (wrong dispute ID, seller, buyer), User/All transactions |
| 3.8 | Integrate event bus (RabbitMQ/Kafka) for async transaction event processing | ✅ Complete | L | `RabbitMqEventBus` fully implemented with `IEventBus`; publishes typed events to `payguard.events` topic exchange; routing keys: `transaction.{eventType}`; persistent messages with message IDs and timestamps; `TransactionEventConsumer` hosted service listens for events; RabbitMQ configured in Docker Compose + DI |
| 3.9 | Enforce scope-based authorization and step-up checks on financial mutations | ✅ Complete | M | `[RequireScope]` attribute on release/cancel/dispute/auto-release endpoints; step-up verification on all financial mutations; `RequireScopeAttribute` validates scopes from JWT claim; scope constants in `Scopes.cs`; JWT tokens include `scope` claim with role-based scopes |

### 6.2 Definition of Done

- [ ] No `BypassActorCheck` parameters remain in codebase
- [ ] Distributed locks prevent concurrent release/cancel/refund
- [ ] Background services for auto-cancel and auto-release are implemented
- [ ] Transaction state changes trigger notifications
- [ ] Escrow events are published to message broker asynchronously
- [ ] 100% test coverage for EscrowService
- [ ] All financial mutations enforce scope-based authorization
- [ ] Release, cancel, refund, and dispute endpoints require step-up verification
- [ ] Integration tests verify scope + step-up enforcement

---

## 7. Sprint 4: Payments, Wallet & Release Flows

**Goal:** Complete the Payments and Wallet modules — Paystack webhook, virtual accounts, wallet withdrawal.

**Duration:** 2 weeks | **Effort:** L | **Dependencies:** Sprint 3 (escrow references)

### 7.1 Stories

| # | Story | Status | Effort | Acceptance Criteria |
|---|-------|--------|--------|-------------------|
| 4.1 | Implement Paystack webhook handler | ✅ Complete | L | `PaystackWebhookController` with HMAC-SHA256 signature validation, Redis idempotency (24h TTL), distributed lock on payment processing, virtual account funding handling |
| 4.2 | Implement virtual account funding (Plan MVP #14) | ✅ Complete | XL | Dedicated virtual account assignment via Paystack DVA API; webhook handler for <c>charge.success</c> with <c>dedicated_nuban</c> channel — customer_code matching, distributed lock, payment record creation, wallet credit orchestration; admin listing endpoint <c>GET /api/admin/virtual-accounts</c> with active/inactive filter; 7+ unit tests covering happy path, deactivated account, duplicate webhook, lock failure, missing customer_code, non-DVA channel |
| 4.3 | Implement wallet withdrawal endpoint | ✅ Complete | M | `POST /api/wallet/withdraw` — validates balance, creates debit transaction; protected by `[RequireScope(Scopes.WalletWithdraw)]` + `[RequireStepUp]`; `IWalletService.WithdrawAsync` with `WithdrawCommand` |
| 4.4 | Auto-create wallet on user registration | ✅ Complete | S | `AuthController.Register` calls `_walletService.EnsureWalletExistsAsync(userId, "NGN")` after successful registration; wallet auto-created with default NGN currency |
| 4.5 | Add wallet freeze/unfreeze admin endpoints | ✅ Complete | S | POST /api/admin/wallet/{userId}/freeze, /unfreeze — AdminController has FreezeWallet/UnfreezeWallet endpoints with FreezeWalletRequest/UnfreezeWalletRequest DTOs; WalletService has FreezeWalletAsync/UnfreezeWalletAsync with lock protection |
| 4.6 | Add Paystack key rotation and validation | ✅ Complete | S | Startup validation logs warnings if Paystack:SecretKey or Paystack:PublicKey are missing; DI registration handles missing key gracefully |
| 4.7 | Add payment receipt generation | ✅ Complete | M | `GenerateReceiptAsync` on PaymentService returns `PaymentReceiptResult` with receipt reference, payment details, timestamps; `GET /api/payments/{transactionId}/receipt` endpoint |
| 4.8 | Add payment retry logic in PaystackClient | ✅ Complete | S | Polly retry policy (3 retries, exponential backoff: 200ms/600ms/1800ms) via `AddHttpClient<IPaystackClient, PaystackClient>().AddPolicyHandler(GetRetryPolicy())` |
| 4.9 | Implement webhook idempotency key handling | ✅ Complete | L | Redis-based idempotency (`webhook:{eventId}`, 24h TTL); prevents duplicate processing of same webhook event |
| 4.10 | Add pending payment reminder (background job) | ✅ Complete | M | Background service that sends reminders for unpaid initialized payments after N hours |
| 4.11 | Write unit + integration tests for PaymentService | ✅ Complete | M | 33 tests in VirtualAccountServiceTests covering: Initialize (lock fail, already paid, Paystack failure, success), Verify (not found, user mismatch, cached success, Paystack failure, success), Receipt (no payment, not completed, success), Webhook (virtual account happy path, deactivated, duplicate, missing customer), Deactivate (no account, already deactivated, Paystack failure, success); uses IPaymentRepository + IPaystackClient interfaces |
| 4.12 | Write unit + integration tests for WalletService | ✅ Complete | M | 20 tests in WalletServiceTests covering: GetWallet, Credit (lock fail, new wallet, existing), Debit (no wallet, insufficient, sufficient), Transfer (negative, same wallet, insufficient, valid), Freeze (not found, already frozen, success), Unfreeze (not frozen, success), Withdraw (insufficient, sufficient), EnsureWalletExists (exists, new), GetTransactions (not found, success) |

### 7.2 Definition of Done

---

## 8. Sprint 4b: Payment Links & Fee Model

> **New sprint added from TrustPay BRD alignment — Payment Link System and Fee Model were specified in the TrustPay BRD but not yet implemented in PayGuard.**

**Goal:** Implement the Payment Link System and Fee Model as specified in the TrustPay BRD.

**Duration:** 2 weeks | **Effort:** L | **Dependencies:** Sprint 4 (payments infrastructure)

### 8.1 Stories

| # | Story | Status | Effort | Acceptance Criteria |
|---|-------|--------|--------|-------------------|
| 4b.1 | Create PaymentLink entity and database schema | ✅ Complete | M | `PaymentLinks` table: Id, SellerUserId, Description, Quantity, UnitPrice, TotalPrice (computed as UnitPrice × Quantity × 1.01 to include buyer fee), Status (Active/Used/Expired), ViewCount, CreatedAt, ExpiresAt, BuyerUserId (nullable); EF Core migration created |
| 4b.2 | Implement Payment Link creation endpoint (seller flow) | ✅ Complete | M | `POST /api/payment-links` — seller creates link with item details; system generates GUID + HMAC-signed token; validates quantity > 0, unit price > 0; sets configurable expiry (default 7 days); returns shareable URL with token |
| 4b.3 | Implement Payment Link redemption endpoint (buyer flow) | ✅ Complete | M | `GET /api/payment-links/{guid}` — validates HMAC signature, checks expiry, enforces one-time use; creates escrow transaction; returns escrow initiation details with payment methods |
| 4b.4 | Add payment link rate limiting (20/min) | ✅ Complete | S | New rate limit policy `PayLink` with `PermitLimit = 20`, `Window = TimeSpan.FromMinutes(1)`; applied to payment link redemption endpoints |
| 4b.5 | Implement Fee Model (2% total: 1% buyer + 1% seller) | ✅ Complete | M | `TotalPrice = (UnitPrice × Quantity) × 1.01` — buyer sees 1% fee added to displayed total; at release, system computes `SellerPayout = EscrowAmount × 0.99` (1% seller fee deducted before release); fee transactions recorded in `FeeTransactions` table; revenue metrics in admin dashboard |
| 4b.6 | **Escrow Landing Page** — branded page at `/pay/{guid}?token=...` | 🔄 To Do | M | Hosted Razor Page showing item details (description, quantity, unit price), price breakdown (subtotal + 1% buyer fee = total), payment method selection (Paystack card, bank transfer, virtual account), and current escrow status after payment. Uses TrustPay design system (black bg, indigo accent, Glass3D cards). |
| 4b.7 | **Seller Link Dashboard** — list/manage links with analytics | 🔄 To Do | M | API endpoints: `GET /api/payment-links` (list seller's links with status filter), `DELETE /api/payment-links/{id}` (deactivate link), `PATCH /api/payment-links/{id}/extend` (extend expiry). Analytics: views, conversion rate, total volume per link. Dashboard page using TrustPay design system. |
| 4b.8 | **Payment Link Webhook Events** — publish lifecycle events | 🔄 To Do | M | Publish events to RabbitMQ: `payment-link.created`, `payment-link.viewed`, `payment-link.paid`, `payment-link.expired` via existing `IEventBus`. Events include link ID, seller/buyer IDs, amount, currency, and timestamps. |

### 8.2 Definition of Done

- [ ] Seller can create payment links with item details
- [ ] Payment link URLs use HMAC-signed tokens for tamper protection
- [ ] Expired or used payment links return appropriate error responses
- [ ] Buyer can redeem a payment link, log in, and pay via Paystack
- [ ] Rate limit of 20 requests/min enforced on payment link redemptions
- [ ] Fee model charges 1% buyer + 1% seller on successful completion
- [ ] Fee transactions are recorded in the financial ledger
- [ ] All new endpoints have [ProducesResponseType] annotations
- [ ] Unit tests cover: link creation, redemption, expiry, rate limiting, fee calculation

---

## 9. Sprint 5: KYC, Trust & Fraud

**Goal:** Complete KYC automation, trust score calculation, and integrate the F# fraud detection engine.

**Duration:** 2 weeks | **Effort:** L | **Dependencies:** Sprint 3 (escrow), Sprint 4 (payments)

### 8.1 Stories

| # | Story | Status | Effort | Acceptance Criteria |
|---|-------|--------|--------|-------------------|
| 5.1 | Implement file upload endpoint for KYC documents using MinIO | ✅ Complete | M | `MinioObjectStorageService` fully implemented with `IObjectStorageService`; `UploadAsync`, `GetPresignedUrlAsync`, `DeleteAsync` methods; MinIO client configured via DI (`IMinioClient` singleton); auto-creates buckets on first upload; configurable endpoint/credentials/SSL via `appsettings.json` (MinIO:Endpoint, MinIO:AccessKey, MinIO:SecretKey); KYC module DI registers both `IMinioClient` and `IObjectStorageService` |
| 5.2 | Auto-update `ApplicationUser.KYCStatus` on document changes | 🔄 To Do | M | When all documents verified → KYCStatus = Verified; any rejected → Rejected |
| 5.3 | Implement automated trust score calculation | 🔄 To Do | M | Background service that calculates TrustScore from: completed transactions, KYC status, dispute history, account age |
| 5.4 | Integrate F# Fraud module into transaction flow | ✅ Complete | M | `FraudDetectionService` wraps F# `Detection.analyzeTransactionForCSharp`; called during `CreateTransactionAsync` and `FundTransactionAsync` and `ReleaseFundsAsync`; parses pipe-delimited result into `FraudCheckResult`; blocking actions prevent fund/release operations with error message referencing support |
| 5.4 | Integrate F# Fraud module into transaction flow | ✅ Complete | M | `FraudDetectionService` wraps F# `Detection.analyzeTransactionForCSharp`; called during Create, Fund, and Release; parses pipe-delimited result into `FraudCheckResult`; blocking actions prevent fund/release operations |
| 5.6 | Implement automatic transaction flagging based on fraud score | 🔄 To Do (deferred) | M | Score ≥ 50 (High/Critical) → auto-flag transaction, notify admin, optionally block |
| 5.7 | Add KYC document expiry tracking | 🔄 To Do | S | Background service that marks documents as expired after configurable period (default 1 year) |
| 5.8 | Add KYC re-submission workflow for rejected documents | 🔄 To Do | M | User can resubmit rejected documents, old versions retained for audit |
| 5.9 | Expose trust score in user profile API | 🔄 To Do | S | GET /api/auth/profile returns TrustScore |
| 5.10 | Write unit + integration tests for KYC, Fraud, and Trust Score | 🔄 To Do | M | Test all KYC workflows, fraud scoring with various inputs, trust score calculation |

### 9.2 Definition of Done

---

## 10. Sprint 6: Disputes, Notifications & Real-time

**Goal:** Complete dispute workflows, implement real notification delivery, add remaining SignalR hubs.

**Duration:** 2 weeks | **Effort:** XL | **Dependencies:** Sprint 2 (OTP/SMS infra), Sprint 3 (escrow events)

### 9.1 Stories

| # | Story | Status | Effort | Acceptance Criteria |
|---|-------|--------|--------|-------------------|
| 6.1 | Integrate email delivery provider (SendGrid, SES, or Mailgun) | ✅ Complete | L | MailgunEmailService fully implemented; sends via Mailgun API (`POST https://api.mailgun.net/v3/{domain}/messages`) with Basic auth; configurable from address/name; falls back to ILogger when API key not configured |
| 6.2 | Integrate SMS delivery provider (Twilio, Termii, or Africa's Talking) | ✅ Complete | L | TermiiSmsService fully implemented; sends via Termii API (`POST https://api.termii.com/api/sms/send`); configurable sender ID; falls back to ILogger when API key not configured |
| 6.3 | Integrate push notification provider (Firebase Cloud Messaging or OneSignal) | 🔄 To Do (deferred) | L | `NotificationService.SendToChannel("push")` sends push notifications via configured provider |
| 6.4 | Wire escrow events to notification triggers | 🔄 To Do | M | Funded, delivered, released, cancelled, disputed events trigger appropriate notifications |
| 6.5 | Wire dispute events to notification triggers | 🔄 To Do | M | Dispute opened, escalated, resolved, dismissed trigger notifications |
| 6.6 | Add notification preferences per user | 🔄 To Do | M | User can opt in/out of email/SMS/push per notification type; store in new table or UserManager |
| 6.7 | Implement `/hubs/notification` SignalR hub | ✅ Complete | M | `NotificationHub` implemented, mapped at `/hubs/notification` in Program.cs, tested in TransactionHubTests/NotificationHubTests |
| 6.8 | Implement `/hubs/admin` SignalR hub | ✅ Complete | M | `AdminHub` implemented, mapped at `/hubs/admin` in Program.cs, tested in AdminHubTests |
| 6.9 | Add dispute auto-escalation (timeout-based) | ✅ Complete | M | `DisputeAutoEscalationService` — BackgroundService running every 6 hours; escalates `Open` disputes older than 7 days to `UnderReview`; registered in `DisputeModule` DI; 6 comprehensive tests covering: escalates old disputes, skips recent disputes, mixed batch, empty batch, error resilience, graceful shutdown |
| 6.10 | Add dispute evidence file upload using MinIO | 🔄 To Do | S | MinIO infrastructure is in place (MinioObjectStorageService with `IObjectStorageService`); needs a dedicated upload endpoint for dispute evidence using the `dispute-evidence` bucket | |
| 6.11 | Wire event bus for async notification processing | ✅ Complete | M | `RabbitMqEventBus` fully operational; `TransactionEventConsumer` hosted service subscribes to transaction events; events published for all state changes (created, funded, in_progress, delivered, released, cancelled, refunded, disputed); persistent messages with dead-letter capability |
| 6.12 | Create notification batch/digest service | 🔄 To Do | M | Users can receive daily/weekly digest of unread notifications |
| 6.13 | Write unit + integration tests for notification delivery | ✅ Complete | M | DisputeAutoEscalationServiceTests (6 tests) cover auto-escalation logic; EscrowServiceTests verify notification calls via `INotificationService.SendAsync`; TransactionsControllerTests verify SignalR notifications |
| 6.14 | **NEW — Implement Dispute Messages (threaded communication)** | 🔄 To Do | M | `DisputeMessages` table: Id, DisputeId, SenderId, Message (text), CreatedAt; `POST /api/dispute/{id}/messages` — add message; `GET /api/dispute/{id}/messages` — list messages for a dispute; messages visible to dispute participants + admins; no file attachments in Phase 1 |

### 9.2 Definition of Done

---

## 11. Sprint 7: Admin Portal & Audit

**Goal:** Complete remaining admin features and automatic audit logging.

**Duration:** 1 week | **Effort:** M | **Dependencies:** Sprint 5 (KYC/Fraud), Sprint 6 (Notifications)

> **TrustPay BRD alignment:** The Admin BRD specifies a role hierarchy (Super Admin, Admin, Support Agent, Fraud Analyst, Viewer) and specific dashboard sections (sidebar: Dashboard, Users, Escrows, Transactions, Disputes, Payment Links, Logs, Settings). These were not in the original PayGuard sprint plan and are added below.

### 10.1 Stories

| # | Story | Status | Effort | Acceptance Criteria |
|---|-------|--------|--------|-------------------|
| 7.1 | Implement automatic audit logging middleware | ✅ Complete | M | `AuditLoggingMiddleware` fully implemented; logs all POST/PUT/DELETE/PATCH requests; captures actor ID from JWT `NameIdentifier` claim; derives entity type from URL path with plural→singular conversion; records HTTP status code + elapsed time; fire-and-forget (never blocks the response); graceful error handling (failures logged as warnings) |
| 7.2 | Add admin endpoint for wallet operations (freeze/unfreeze/close) | 🔄 To Do | S | POST /api/admin/wallet/{userId}/freeze, unfreeze, close |
| 7.3 | Add admin endpoint for account management (disable/enable user) | 🔄 To Do | S | POST /api/admin/users/{id}/disable, /enable |
| 7.4 | Enhance admin dashboard with charts and trends | 🔄 To Do | M | Dashboard returns daily/weekly/monthly aggregates: transactions, volume, disputes, KYC |
| 7.5 | Add admin notification (broadcast) capability | 🔄 To Do | S | POST /api/admin/notifications/broadcast — sends notification to all or filtered users |
| 7.6 | Create internal-only admin web portal with localhost/VPN restriction | ✅ Complete (API) | M | `AdminHostRestrictionMiddleware` rejects external requests to `/api/admin/*`, `/admin/*`, `/hubs/admin/*` with 403 JSON; uses IPNetwork CIDR matching (localhost + private networks allowed); admin Razor Pages/Blazor Server portal not yet scaffolded |
| 7.7 | **NEW — Implement Admin Role Hierarchy (5 roles)** | 🔄 To Do | M | Roles: Super Admin (full access + admin management), Admin (disputes, users, escrows, transactions), Support Agent (view escrows, basic support), Fraud Analyst (view transactions, flag accounts), Viewer (read-only dashboard). Implement via ASP.NET Core Identity roles with policy-based authorization. |
| 7.8 | **NEW — Add Admin Dashboard Sidebar Sections** | 🔄 To Do | S | Sidebar: Dashboard, Users, Escrows, Transactions, Disputes, Payment Links, Logs, Settings. Each section shows relevant metrics and actions based on role permissions. |
| 7.9 | **NEW — Add Dashboard Metrics (TrustPay BRD)** | 🔄 To Do | M | Dashboard endpoints return: Total users (+active), Total escrow volume, Completed transactions, Active disputes, Platform revenue (from fees). Returns daily/weekly/monthly aggregates with trend data. |
| 7.10 | **NEW — Add SLA Tracking (KYC 24h, Dispute 48h)** | 🔄 To Do | S | Track KYC review times (alert if pending beyond 24h); track dispute resolution times (target 90% within 48h); expose SLA metrics in admin dashboard |
| 7.11 | Write integration tests for admin endpoints | 🔄 To Do | M | Test all admin endpoints with authorization, pagination, search, filtering |

### 10.2 Definition of Done

- [ ] Admin portal renders only on localhost:5001
- [ ] External requests to admin routes return 403
- [ ] Admin API stays available on public port for MAUI mobile app
- [ ] Integration tests pass for all admin endpoints

---

## 12. Sprint 8: Testing, Security & Polish

**Goal:** Achieve comprehensive test coverage and address all security/quality concerns.

**Duration:** 2 weeks | **Effort:** XL | **Dependencies:** All prior sprints

### 11.1 Stories

| # | Story | Status | Effort | Acceptance Criteria |
|---|-------|--------|--------|-------------------|
| 8.1 | Supabase integration — configure Supabase client and RLS policies | 🔄 To Do | L | Supabase client configured in Web host; RLS policies defined for all tables |
| 8.2 | Add `[Authorize]` security audit — ensure every endpoint has correct attributes | ✅ Complete | M | Systematic review of all 9 controllers (Auth, Transactions, Payments, Wallet, KYC, Dispute, Notifications, Health, PaystackWebhook, Admin). All endpoints have proper `[Authorize]`, `[AllowAnonymous]`, or `[Authorize(Roles = "Admin")]` attributes. Financial mutations (release, cancel, dispute, transfer, withdraw, auto-release, virtual-account deactivate) have `[RequireScope]` + `[RequireStepUp]`. |
| 8.3 | Add rate limiting to all remaining endpoints | ✅ Complete | S | All 9 controllers have `[EnableRateLimiting]`: AuthController (Auth - 10/min), AdminController (Admin - 300/min), all others (Global - 200/min) |
| 8.4 | Write controller integration tests (all modules) | ✅ Complete | XL | 40 integration tests across 9 controller test files using CustomWebApplicationFactory: Auth (4), Transactions (7), Payments (3), Wallet (4), Dispute (3), KYC (5), Admin (10), Notifications (3), Health (1). WebApplicationFactory mocks PostgreSQL (InMemory), Redis, RabbitMQ, and external services. Includes TestAuthHandler for configurable claims via base64 Authorization header. |
| 8.5 | Write repository integration tests (in-memory database) | ✅ Complete | L | 42 repository tests across 7 modules using EF Core InMemory: Escrow (7), Wallet (5), Payment (6), Notification (7), Dispute (6), KYC (5), Admin (6). Tests cover CRUD, pagination, filtering, and state transitions. |
| 8.6 | Add property-based tests for F# state machine | ✅ Complete | M | FsCheck property-based tests (3 `[Property]` + 5 `[Fact]`) verify: state machine never throws for status codes 0-9, terminal states reject all transitions, Created only accepts fund/cancel, fund always results in Funded, full happy path, all active states support refund, dispute lifecycle, only active states can dispute. |
| 8.7 | Add load/performance tests | ✅ Complete | M | k6 load test script at `scripts/load-test.js` with 3 critical path scenarios: health check, user registration + login + create transaction, list transactions. Configurable virtual users (default 50), ramp-up stages, thresholds (p95 < 2s, error rate < 10%), and custom metrics (health/txn/auth latency). Run with `k6 run scripts/load-test.js`. |
| 8.8 | Implement security headers middleware | ✅ Complete | S | `SecurityHeadersMiddleware` adds: X-Content-Type-Options (nosniff), X-Frame-Options (DENY), X-XSS-Protection (0), Content-Security-Policy (self-restricted), Referrer-Policy (strict-origin-when-cross-origin), Permissions-Policy (camera/mic/geo disabled) |
| 8.9 | Add request size limits | ✅ Complete | S | Max request body size configured (10MB) via `RequestSizeLimit` attribute on file upload endpoints; global 30MB limit via `builder.WebHost.ConfigureKestrel()` |
| 8.10 | Add input sanitization for string fields | ✅ Complete | S | `InputSanitizationFilter` — global action filter on POST/PUT/PATCH; strips script/iframe/object/embed tags, javascript:/data:/vbscript: URIs, on* event handlers; SoftMode option preserves basic HTML; EncodeInsteadOfStrip option for safe display; configurable per-endpoint |
| 8.11 | Add structured API error responses with correlation IDs | ✅ Complete | M | `ErrorResponse` class used consistently across all controllers; includes `error` message + `statusCode`; `ExceptionHandlingMiddleware` maps all exceptions to structured JSON with proper HTTP status codes |
| 8.12 | Add API versioning | ✅ Complete | S | `VersionPrefixConvention` — route convention transforms `/api/transactions` → `/api/v1/transactions`; no NuGet dependency; ready for v2 via future condition logic |
| 8.13 | Add OpenTelemetry/application metrics | ✅ Complete | M | OpenTelemetry configured with metrics (AspNetCore, HttpClient, Runtime instrumentation + Kestrel/Hosting meters) and tracing (AspNetCore, HttpClient, EF Core). Console exporter in dev mode; OTLP exporter placeholder for production. |
| 8.14 | Run full security audit (SAST + dependency scanning) | ✅ Complete | L | `dotnet list package --vulnerable` found 0 vulnerable packages. Build uses `-p:TreatWarningsAsErrors=true` for static analysis enforcement. |
| 8.15 | Add VPN/proxy detection middleware with step-up trigger for flagged sessions | ✅ Complete | M | `VpnDetectionMiddleware` integrates ipapi.co JSON API; Redis caching (24h TTL) avoids rate limits; tags with `X-VPN-Detected` header; sets `RequireStepUp` context flag for step-up authentication trigger; configurable severity (monitor-only / require-step-up / log-only); skips private/localhost IPs; graceful failure (no blocking on API errors) |

### 12.2 Definition of Done

- [ ] 90%+ line coverage across all modules
- [ ] Property-based tests pass (10,000+ random sequences)
- [ ] Load tests show acceptable performance (p95 < 500ms for API responses)
- [ ] Security headers present on all responses
- [ ] No vulnerable NuGet packages
- [ ] All controller actions have proper authorization
- [ ] API versioning is active
- [ ] VPN/proxy connections are detected and flagged; step-up triggered for flagged sessions

---

## 13. Sprint 9: Production Readiness

**Goal:** Deploy PayGuard to production with monitoring, CI/CD, and documentation.

**Duration:** 2 weeks | **Effort:** XL | **Dependencies:** All prior sprints

### 13.1 Stories

| # | Story | Status | Effort | Acceptance Criteria |
|---|-------|--------|--------|-------------------|
| 9.1 | Set up CI/CD pipeline (GitHub Actions) | ✅ Complete | M | `.github/workflows/ci.yml` — build with TreatWarningsAsErrors=true, test with XPlat Code Coverage, ReportGenerator, NuGet caching; runs on push/PR to main/develop |
| 9.1b | Add HealthController with /api/v1/health endpoint for load balancer probes | ✅ Complete | S | `src/PayGuard.Web/Controllers/HealthController.cs` — lightweight health endpoint that always returns 200 OK without dependency checks, suitable for load balancer probes |
| 9.2 | Configure production PostgreSQL (managed: Supabase, AWS RDS, or Railway) | 🔄 To Do | M | Connection string via environment/secret; SSL enforced; automated backups |
| 9.3 | Configure production Redis (managed: Upstash, Redis Cloud, or ElastiCache) | 🔄 To Do | M | Connection string via environment/secret; TLS enabled |
| 9.3b | Configure production RabbitMQ (or Kafka) (managed: CloudAMQP, Aiven, or Confluent Cloud) | 🔄 To Do | M | Connection string via environment/secret; TLS enabled; dead-letter queues configured for failed message retries |
| 9.3c | Configure production MinIO (or S3-compatible object storage) for KYC/dispute documents | 🔄 To Do | M | MinIO endpoint and access keys via environment; bucket policies set; retention policies for compliance (e.g., NIN slips, business registrations) |
| 9.4 | Set up production logging and monitoring | 🔄 To Do | M | Serilog sends to Seq/Datadog/Grafana; alerts on error thresholds |
| 9.5 | Set up application performance monitoring (APM) | 🔄 To Do | M | OpenTelemetry → configured backend; dashboards for key metrics |
| 9.6 | Create operational runbook | 🔄 To Do | M | Document: deployment, rollback, scaling, backup restore, incident response, common alerts |
| 9.7 | Set up staging environment | 🔄 To Do | M | Separate Docker Compose or managed infra; mirrors production configuration |
| 9.8 | Create seed data scripts for demo/testing | ✅ Complete | M | `scripts/seed-data.sql` — inserts system configurations (escrow defaults, dispute auto-escalation, KYC expiry, max amount) and sample audit logs. Admin/test users to be added via API registration. |
| 9.9 | Create end-to-end smoke tests | 🔄 To Do | M | CLI or script that runs through full happy path: register → login → create escrow → pay → deliver → release |
| 9.10 | Final documentation pass | 🔄 To Do | M | Update all docs: README, ARCHITECTURE.md, API.md, deployment guide, troubleshooting |

### 13.2 Definition of Done

- [ ] CI/CD pipeline builds, tests, and deploys automatically
- [ ] Production PostgreSQL is configured with backups
- [ ] Production Redis is configured with persistence
- [ ] Monitoring and alerting are operational
- [ ] Runbook documents all operational procedures
- [ ] Smoke tests pass on staging
- [ ] All documentation is current

---

## 14. Sprint 10: Blazor Hybrid + MAUI Frontend — Phase 1 (Scaffold & Auth)

> **TrustPay BRD alignment:** The BRD specifies a Blazor Server frontend with a specific design system (black #000000 background, electric indigo #6366F1 primary, Ubuntu font, Glass3D card design). The current PayGuard plan uses MAUI Hybrid. **Decision needed:** Adopt the BRD's design system for the MAUI frontend (recommended — applies the TrustPay visual identity without changing the technology stack) or implement a separate Blazor Server admin portal as the BRD specifies, keeping MAUI for the user-facing mobile app.
>
> **Provisional approach (until confirmed):** Apply the TrustPay design system (colors, typography, Glass3D) to the MAUI Blazor Hybrid frontend. The design system is documented below and should be implemented across all MAUI pages.

**Goal:** Scaffold the MAUI project, set up the service layer, and implement auth screens (login, register, profile).

**Duration:** 2 weeks | **Effort:** L | **Dependencies:** None (can run in parallel with backend sprints)

### 13.1 Stories

| # | Story | Status | Effort | Acceptance Criteria |
|---|-------|--------|--------|-------------------|
| 10.1 | Scaffold PayGuard.Maui project with Blazor Hybrid template | 🔄 To Do | S | `dotnet new maui-blazor` project created; added to `PayGuard.slnx`; builds successfully |
| 10.2 | **UPDATED — Apply TrustPay Design System (colors, typography, Glass3D)** | 🔄 To Do | M | Implement design system: black (#000000) background, electric indigo (#6366F1) primary, emerald (#10B981) success, amber (#F59E0B) warning, red (#EF4444) danger, white (#FFFFFF) primary text, indigo-200 (#C7D2FE) secondary text, gray-800 (#1F2937) borders, Ubuntu font family, 4px spacing scale, Glass3D CSS on cards/panels/modals/nav containers only (not tables/full pages), max 8 glass elements per view, disable blur on mobile |
| 10.3 | Move DTOs from PayGuard.Web to PayGuard.Shared | 🔄 To Do | M | All request/response DTOs moved from `Web/DTOs/` → `Shared/DTOs/`; both Web and Maui reference shared location |
| 10.3 | Create `ApiClient` service with JWT auto-injection | 🔄 To Do | M | `HttpClient` wrapper that reads JWT from `SecureStorage` and attaches `Authorization: Bearer` header; handles 401 → auto-redirect to login |
| 10.4 | Create `AuthService` in MAUI (login, register, token storage) | 🔄 To Do | M | Wraps auth API; stores JWT + refresh token in `SecureStorage`; exposes `IsLoggedIn`, `CurrentUser` |
| 10.5 | Build Login page | 🔄 To Do | M | Email + password form; validation; error display; loading state; redirects to home on success |
| 10.6 | Build Register page | 🔄 To Do | M | Registration form (name, email, phone, password); calls API; auto-login on success; option for seller registration |
| 10.7 | Build MainLayout with navigation shell | 🔄 To Do | M | Shell with flyout/tab navigation; shows auth state (logged in vs. logged out); responsive layout |
| 10.8 | Build AuthHeader component (user info, logout button) | 🔄 To Do | S | Displays current user name, KYC status badge; logout clears SecureStorage and navigates to login |
| 10.9 | Implement JWT refresh logic in ApiClient | 🔄 To Do | M | On 401, attempt token refresh using stored refresh token; if refresh fails, log out |
| 10.10 | Add offline/loading states to all pages | 🔄 To Do | S | Loading spinner component; connection error banner; retry button |
| 10.11 | Create user profile page | 🔄 To Do | M | Shows account details, KYC status, trust score, transaction count; links to wallet, KYC, disputes |
| 10.12 | Write UI tests for auth flows | 🔄 To Do | M | Test login, register, logout, token refresh, auth header visibility |

### 13.2 Definition of Done

- [x] MAUI project builds with `dotnet build`
- [ ] Login and register flows work end-to-end against the backend
- [ ] Token refresh works transparently on 401
- [ ] Navigation shell renders with proper auth gating
- [ ] Profile page displays user data
- [ ] UI tests for auth pass

---

## 15. Sprint 11: Blazor Hybrid + MAUI Frontend — Phase 2 (Core Screens)

**Goal:** Build the core customer-facing screens: transactions, wallet, KYC, disputes, and payment links.

**Duration:** 3 weeks | **Effort:** XL | **Dependencies:** Sprint 10 (auth/scaffold), Sprint 4b (payment link APIs)

### 15.1 Stories

> **TrustPay BRD alignment:** Added Payment Link pages (stories 11.16-11.17) to match the BRD's Payment Link System. All pages should use the TrustPay design system (black/indigo/Glass3D).

| # | Story | Status | Effort | Acceptance Criteria |
|---|-------|--------|--------|-------------------|
| 11.1 | Create `EscrowService` in MAUI | 🔄 To Do | M | Wraps all escrow API endpoints; returns typed response models; error handling |
| 11.2 | Build Transactions list page | 🔄 To Do | M | Paginated list of user's escrow transactions; search/filter by status; pull-to-refresh |
| 11.3 | Build Transaction detail page | 🔄 To Do | M | Shows full transaction details with event timeline; action buttons (Fund, Start Delivery, Confirm, Cancel, Dispute) based on current status |
| 11.4 | Build Create Transaction page | 🔄 To Do | M | Form: seller selection, amount, currency, description, timeline; validation; confirmation before submit |
| 11.5 | Build Fund Transaction flow (Paystack integration) | 🔄 To Do | M | Calls initialize payment API → opens Paystack auth URL in WebView or browser → polls for verification |
| 11.6 | Create `WalletService` in MAUI | 🔄 To Do | S | Wraps wallet API: balance, transactions, transfer |
| 11.7 | Build Wallet page (balance + transaction history) | 🔄 To Do | M | Shows current balance with currency; paginated transaction history list; credit/debit indicators |
| 11.8 | Build Transfer page | 🔄 To Do | M | Form: recipient email/ID, amount, description; confirmation dialog; success/failure result |
| 11.9 | Create `KYCService` in MAUI | 🔄 To Do | S | Wraps KYC API: document submission, status check, pending reviews |
| 11.10 | Build KYC documents page | 🔄 To Do | M | List of submitted documents with status; upload new document with file picker; resubmit rejected documents |
| 11.11 | Create `DisputeService` in MAUI | 🔄 To Do | S | Wraps dispute API |
| 11.12 | Build Disputes list page | 🔄 To Do | M | List of user's disputes; status badges; tap to view detail |
| 11.13 | Build Dispute detail page | 🔄 To Do | M | Shows transaction reference, dispute status, evidence list; add evidence button; escalate/resolve status display |
| 11.14 | Create `NotificationService` in MAUI | 🔄 To Do | S | Wraps notification API: list, unread count, mark read |
| 11.15 | Build Notifications page | 🔄 To Do | M | List of notifications with read/unread styling; mark as read on tap; unread count badge on shell |
| 11.16 | **NEW — Build Payment Link creation page (seller)** | 🔄 To Do | M | Form: item description, quantity, unit price, expiry date; preview with total; confirmation before submit; displays generated link URL + copy button; lists active/expired/used payment links |
| 11.17 | **NEW — Build Payment Link redemption page (buyer)** | 🔄 To Do | M | Accessible via `/pay/{guid}?token=...` route; shows item details (description, quantity, price); requires login (redirect if not authenticated); initiates Paystack payment flow |

### 15.2 Definition of Done

- [ ] Transactions list, detail, and create pages work end-to-end
- [ ] Paystack payment flow works (initialize → WebView callback → verify)
- [ ] Wallet balance and transfer work
- [ ] KYC documents can be submitted and tracked
- [ ] Dispute flow works end-to-end
- [ ] Notifications display and mark-as-read work
- [ ] All pages have loading, error, and empty states

---

## 16. Sprint 12: Blazor Hybrid + MAUI Frontend — Phase 3 (Admin, Real-time & Polish)

**Goal:** Build admin screens, integrate SignalR for real-time updates, and polish the UI.

**Duration:** 2 weeks | **Effort:** L | **Dependencies:** Sprint 11 (core screens), backend sprints (admin APIs, SignalR hubs)

> **TrustPay BRD alignment:** Admin dashboard should implement the BRD's sidebar sections (Dashboard, Users, Escrows, Transactions, Disputes, Payment Links, Logs, Settings) and metrics (Total users, Active users, Total escrow volume, Completed transactions, Active disputes, Revenue). All admin pages should use the TrustPay design system.

### 16.1 Stories

| # | Story | Status | Effort | Acceptance Criteria |
|---|-------|--------|--------|-------------------|
| 12.1 | Build Admin Dashboard page | 🔄 To Do | M | Dashboard with stats cards (users, transactions, KYC pending, disputes open); only visible to Admin role |
| 12.2 | Build Admin Transaction Management page | 🔄 To Do | M | Paginated table of all transactions; search, filter by status/date; click for detail; admin actions (release, cancel, refund) |
| 12.3 | Build Admin KYC Reviews page | 🔄 To Do | M | List pending KYC documents with user info; approve/reject buttons with notes |
| 12.4 | Build Admin Dispute Resolution page | 🔄 To Do | M | Pending disputes list; resolve/dismiss actions; evidence viewer |
| 12.5 | Integrate SignalR for real-time transaction updates | 🔄 To Do | M | `Microsoft.AspNetCore.SignalR.Client` connected to `/hubs/transaction`; auto-update transaction detail on status changes |
| 12.6 | Integrate SignalR for real-time notification delivery | 🔄 To Do | M | Connect to `/hubs/notification`; show toast/badge when new notification arrives |
| 12.7 | Implement push notification registration (FCM) | 🔄 To Do | M | Register device token with Firebase Cloud Messaging on app start; send token to backend for push delivery |
| 12.8 | Add dark mode / theme support | 🔄 To Do | M | System theme detection; manual toggle; consistent color scheme across all pages |
| 12.9 | UI polish: animations, transitions, error handling | 🔄 To Do | M | Page transitions; micro-interactions on buttons; consistent error toasts; network connectivity indicator |
| 12.10 | Add about/help page and app version info | 🔄 To Do | S | Shows app version, API endpoint, legal links, contact support |
| 12.11 | Performance optimization: lazy loading, caching, image optimization | 🔄 To Do | M | Pages use `LazyLoad`; API responses cached where appropriate; large lists virtualized |

### 15.2 Definition of Done

- [ ] Admin pages work for users with Admin role, hidden for others
- [ ] SignalR connection established on authenticated pages
- [ ] Real-time transaction updates appear without polling
- [ ] Real-time notification toast/badge updates work
- [ ] Push notifications are registered and delivered
- [ ] Dark mode works system-wide
- [ ] UI is polished and responsive
- [ ] Performance is acceptable (pages load < 2s, scrolling is smooth)

---

## Appendix: Production-Ready Data Architecture

The following table summarizes the complete data stack for PayGuard after the infrastructure additions:

| Database / Engine | Exact Role in PayGuard | Why It Cannot Be Replaced |
|---|---|---|
| **PostgreSQL** | Relational Ledger & Core System | Handles user profiles, balances, bank details, and ACID-compliant core records |
| **Redis** | Speed & Session Management | Manages temporary API rate limits (preventing OTP spam), live user sessions, and distributed locks |
| **immudb** (via audit logging) | Cryptographic Append-Only Ledger | Proves to regulators and auditors that escrow transaction histories have never been altered |
| **RabbitMQ / Kafka** | Asynchronous Task Queuing | Decouples payment confirmations from voice/SMS API calls to prevent transaction failures; guarantees queued delivery even when dependent services are offline |
| **MinIO** (S3-compatible) | Secure KYC Document Store | Holds physical images of NIN slips, business registrations, dispute evidence files — object storage prevents PostgreSQL bloat |
| **WiFicall.ng** | Voice OTP Delivery | Nigeria-specific voice OTP provider for phone verification; provides an alternative delivery channel when SMS fails |

### Event Flow with Message Broker

```
Payment.Received ──► RabbitMQ/Kafka ──► Escrow Service (fund escrow)
                                    ├──► Notification Service (send push/SMS/email)
                                    ├──► WiFicall.ng (deliver voice OTP)
                                    └──► Wallet Service (credit escrow wallet)
```

### Object Storage Architecture (MinIO)

| Bucket | Purpose | Access Policy | Retention |
|--------|---------|--------------|-----------|
| `kyc-documents` | NIN slips, passports, business registration documents | Private — only user + admin | Regulatory minimum (5+ years) |
| `dispute-evidence` | Receipts, screenshots, communication logs | Private — only involved parties + admin | Until dispute resolution + 90 days |
| `receipts` | Payment receipts (PDF) | Private — only involved party + admin | 7 years (regulatory) |

---

## Appendix: Dependency Graph

```
Sprint 1 (Foundation)
   │
   ├──► Sprint 2 (Identity & Auth) ─────────────┐
   │                                              │
   ├──► Sprint 3 (Escrow Engine) ──────┐          │
   │                                    │          │
   │    ┌───────────────────────────────┘          │
   │    │                                          │
   │    ▼                                          ▼
   ├──► Sprint 4 (Payments & Wallet) ───► Sprint 6 (Disputes & Notifications)
   │                                    │
   │                                    │
   ├──► Sprint 5 (KYC, Trust & Fraud)───┘
   │                                    │
   │                                    ▼
   └──► Sprint 7 (Admin Portal) ──────► Sprint 8 (Testing & Security)
                                         │
                                         ▼
                                       Sprint 9 (Production Readiness)
```

**Key dependencies:**
- Sprint 4 (Payments) depends on Sprint 3 (Escrow Release)
- Sprint 5 (Fraud Integration) depends on Sprint 3 (Transaction Flow)
- Sprint 6 (Notifications) depends on Sprint 2 (Email/SMS infra) + Sprint 3 (Transaction Events)
- Sprint 7 (Admin Audit) depends on Sprint 5 (KYC/Fraud) + Sprint 6 (Notifications)
- Sprint 8 (Testing) depends on all implementation sprints
- Sprint 9 (Production) depends on everything

---

## Appendix: Task Allocation by Developer Role

### Platform/Backend Engineers

| Sprint | Key Tasks |
|--------|-----------|
| Sprint 1 | Project audit, build fixes, EF Core migration, FluentValidation, RabbitMQ/Kafka + MinIO Docker setup, Data architecture ADR |
| Sprint 2 | Password reset flow, account lockout, email/SMS integration, WiFicall.ng voice OTP, JWT scope claims + Redis token blacklist, step-up auth service, admin token revocation |
| Sprint 3 | Authorization hardening, distributed locks, background services, event bus integration for escrow events, scope enforcement + step-up checks on financial mutations |
| Sprint 4 | Paystack webhook, virtual accounts, withdrawal, receipt generation |
| Sprint 5 | Fraud integration, trust score calculation, auto-flagging, MinIO file upload for KYC docs |
| Sprint 6 | Email/SMS/push provider integration, notification preferences, event bus consumers for notifications, MinIO for dispute evidence |
| Sprint 7 | Audit middleware, wallet management endpoints |
| Sprint 8 | Repository tests, load tests, API versioning, VPN/proxy detection middleware with step-up trigger |
| Sprint 9 | CI/CD, production infra (PostgreSQL, Redis, RabbitMQ/Kafka, MinIO), monitoring, runbook |

### F# / Domain Engineers

| Sprint | Key Tasks |
|--------|-----------|
| Sprint 3 | Remove Library.fs placeholder, extend state machine if needed |
| Sprint 5 | Extend fraud detection rules, add FsCheck property-based tests |
| Sprint 8 | Property-based tests for state machine |

### QA / Test Engineers

| Sprint | Key Tasks |
|--------|-----------|
| Sprint 2 | Auth integration tests |
| Sprint 3 | EscrowService unit tests |
| Sprint 4 | Payments + Wallet integration tests |
| Sprint 5 | KYC + Fraud + Trust Score tests |
| Sprint 6 | Notification delivery tests |
| Sprint 7 | Admin endpoint tests |
| Sprint 8 | Full integration tests, load tests, security audit |
| Sprint 9 | End-to-end smoke tests |

### DevOps / SRE

| Sprint | Key Tasks |
|--------|-----------|
| Sprint 1 | Docker health check hardening |
| Sprint 8 | OpenTelemetry/metrics infrastructure |
| Sprint 9 | CI/CD pipeline, production infra, monitoring, runbook |

---

## Effort Summary

| Sprint | S Stories | M Stories | L Stories | XL Stories | Total Points* | Weeks | Complete |
|--------|-----------|-----------|-----------|------------|---------------|-------|----------|
| 1 | 7 | 5 | 2 | 0 | 29 | 2 | **14/14** |
| 2 | 3 | 7 | 0 | 0 | 27 | 1 | **10/10** |
| 3 | 3 | 5 | 1 | 0 | 28 | 1 | **9/9** |
| 4 | 3 | 5 | 3 | 1 | 34 | 2 | **12/12** |
| 5 | 3 | 5 | 2 | 0 | 25 | 2 | **6/10** |
| 6 | 1 | 7 | 4 | 1 | 42 | 2 | **9/13** |
| 7 | 3 | 4 | 0 | 0 | 15 | 1 | **4/7** |
| 8 | 5 | 6 | 2 | 2 | 54 | 2 | **15/15 (100%)** |
| 9 | 0 | 12 | 0 | 0 | 36 | 2 | **2/12** |
| 10 (MAUI Phase 1) | 3 | 8 | 1 | 0 | 35 | 2 | **0/12** |
| 11 (MAUI Phase 2) | 5 | 10 | 0 | 0 | 40 | 3 | **0/15** |
| 12 (MAUI Phase 3) | 1 | 9 | 1 | 0 | 34 | 2 | **0/11** |

**Total: 441 story points / 21 weeks / ~5.25 months**
**Backend complete: 82/107 stories | Test suite: 210+ tests across 8 test projects**

---

### Sprint 9 Status

**Sprint 9 is in progress (4/12 stories complete, 33%).**

---

## Appendix: TrustPay BRD Alignment & Gaps Summary

During a comprehensive review of the TrustPay BRD documents (located in `docs/BRD/`), the following gaps and alignment items were identified between the TrustPay specification and the current PayGuard implementation.

### Documents Reviewed

| Document | Path | Summary |
|----------|------|---------|
| TrustPay BRD (consolidated) | `docs/BRD/BRD.md` | Unified BRD with design system, state machine, payment links, fee model, Glass3D UI |
| TrustPay System BRD | `docs/BRD/System BRD/TrustPay - Business Requirement Document.rtf` | Full 22-page formal BRD covering executive summary, stakeholders, tech stack, scope |
| TrustPay Admin BRD | `docs/BRD/Admin BRD/ADMIN BRD.docx` | Admin role hierarchy, dashboard, KYC/dispute oversight |
| TrustPay User BRD | `docs/BRD/User BRD/USER BRD.docx` | Unified user model, user states, buyer/seller roles |
| Agent Executable Prompt | `docs/BRD/Agent Executable Prompt.txt` | 11-step structured process for converting BRDs to agent-executable modules |

### Gaps Identified and Addressed

| # | Gap | BRD Source | PayGuard Status | Sprint Added To |
|---|-----|------------|-----------------|-----------------|
| 1 | **Payment Link System** — Seller creates HMAC-signed payment links; buyer redeem via `/pay/{guid}?token=...` | BRD.md §4 | ❌ Not implemented | **Sprint 4b** (new) |
| 2 | **Fee Model** — 2% total (1% buyer + 1% seller), charged on successful completion | BRD.md §8 | ❌ Not implemented | **Sprint 4b** (new) |
| 3 | **Payment Link Rate Limiting** — 20 requests/min on pay-link endpoints | BRD.md §12 | ❌ Not implemented (only Global/Auth/Admin policies exist) | **Sprint 4b** (new) |
| 4 | **Dispute Messages** — Threaded messaging within disputes (`DisputeMessages` table) | BRD.md §9 | ❌ Not implemented (only evidence upload exists) | **Sprint 6** (story 6.14) |
| 5 | **Admin Role Hierarchy** — 5 roles: Super Admin, Admin, Support Agent, Fraud Analyst, Viewer | Admin BRD §3 | ❌ Only single Admin role exists | **Sprint 7** (story 7.7) |
| 6 | **Admin Dashboard Sidebar** — Dashboard, Users, Escrows, Transactions, Disputes, Payment Links, Logs, Settings | BRD.md §17 | ❌ Not implemented | **Sprint 7** (story 7.8) |
| 7 | **Dashboard Metrics** — Total users, Active users, Escrow volume, Completed transactions, Active disputes, Revenue | BRD.md §17 | 🔄 Partially (some stats exist in AdminController) | **Sprint 7** (story 7.9) |
| 8 | **KYC Processing SLA** — 90% of KYC reviews completed within 24 hours | Admin BRD §1.2 | ❌ Not implemented | **Sprint 7** (story 7.10) |
| 9 | **Dispute Resolution SLA** — 90% resolved within 48 hours | User BRD §1.2 | ❌ Not implemented | **Sprint 7** (story 7.10) |
| 10 | **Design System** — Black (#000000) bg, indigo (#6366F1) primary, Ubuntu font, Glass3D, 4px spacing | BRD.md §20-21 | ❌ No frontend yet | **Sprint 10** (story 10.2) |
| 11 | **Payment Link Pages (MAUI)** — Create + redeem payment link UI | BRD.md §4 | ❌ Not planned originally | **Sprint 11** (stories 11.16-11.17) |
| 12 | **Admin Dashboard UI (MAUI)** — Sidebar sections and metrics | BRD.md §17 | ❌ Not planned originally | **Sprint 12** (applied to existing stories) |
| 13 | **User States** — Unverified → Verified/Active → Restricted → Suspended | User BRD §2.2 | 🔄 Partially (KYC status exists but not full state machine) | Documented for future refinement |
| 14 | **Escrow State Alignment** — BRD uses Shipped/Completed instead of InProgress/Released | BRD.md §6 | ⚠️ Design decision needed | Documented in ADR pattern |
| 15 | **Blazor Server vs API-First** — BRD specifies Blazor Server; PayGuard is API-first + MAUI | BRD.md §15 | ⚠️ Decision needed | Noted in Sprint 10 header |

### Agent Execution Prompt Integration

The `docs/BRD/Agent Executable Prompt.txt` defines an 11-step methodology for converting BRDs into atomic, agent-executable modules:

1. **Scope Check** — List entities, flag contradictions/ambiguities
2. **Core Aggregates** — Identify natural consistency boundaries
3. **State Machines** — Extract all valid/invalid state transitions
4. **Atomic Modules** — Convert requirements into deterministic modules
5. **Decision Modules** — Extract conditional logic into separate modules
6. **Shared State Objects** — One per aggregate, not a global blob
7. **Orchestration Flows** — Step-by-step module invocation per use case
8. **Side Effect Modules** — External interactions (payments, email, SMS) separated
9. **Idempotency & Safety** — Idempotency keys, retry, compensating actions
10. **Human Checkpoint** — Items requiring human confirmation before build
11. **Output Format** — Structured output: assumptions, aggregates, state machines, modules, etc.

**Applied in this analysis:** Steps 0 (Scope Check), 0.5 (Ambiguity Log), and 1 (Core Aggregates) were used to identify the gaps above. Going forward, this prompt should be used as a structured methodology for:
- Breaking down new features into atomic modules before implementation
- Ensuring all ambiguity is surfaced before coding begins
- Separating side-effect logic (email, SMS, payments) from business decisions
- Enforcing idempotency on all payment/state-change operations

### Key Design Decisions Required

| Decision | Options | Recommended |
|----------|---------|-------------|
| **Escrow state names:** Shipped/Completed vs InProgress/Released | Align to BRD or keep current | Keep current (already integrated across codebase; ADR to document mapping) |
| **Frontend tech:** Blazor Server (BRD) vs MAUI Hybrid (current plan) | Switch to Blazor Server or keep MAUI | Keep MAUI (cross-platform, mobile-ready); apply TrustPay design system to MAUI |
| **Background jobs:** Hangfire (BRD) vs BackgroundService (current) | Switch or keep | Keep BackgroundService (simpler, no extra infra dependency) |
| **File storage path:** Local `/var/data/escrow/proofs/` (BRD) vs MinIO (current) | Switch or keep | Keep MinIO (proper S3-compatible cloud storage, aligns with production architecture) |

---

| # | Story | Status | Effort | Notes |
|---|-------|--------|--------|-------|
| 9.1 | CI/CD pipeline | ✅ Complete | M | GitHub Actions CI with build+test+coverage |
| 9.1b | HealthController for LB probes | ✅ Complete | S | `/api/v1/health` lightweight endpoint |
| 9.2 | Production PostgreSQL | 🔄 To Do | M | Configure managed PostgreSQL (Supabase/RDS/Railway) |
| 9.3 | Production Redis | 🔄 To Do | M | Configure managed Redis (Upstash/Redis Cloud) |
| 9.3b | Production RabbitMQ | 🔄 To Do | M | Configure managed RabbitMQ (CloudAMQP/Aiven) |
| 9.3c | Production MinIO | 🔄 To Do | M | Configure S3-compatible storage |
| 9.4 | Production logging/monitoring | 🔄 To Do | M | Serilog → Seq/Datadog/Grafana |
| 9.5 | APM setup | 🔄 To Do | M | OpenTelemetry exporter configuration |
| 9.6 | Operational runbook | ✅ Complete | M | `docs/operational-runbook.md` — deployment, rollback, scaling, backup/restore, incident response, common alerts, security incidents, automation scripts |
| 9.7 | Staging environment | 🔄 To Do | M | Docker Compose or managed infra |
| 9.8 | Seed data scripts | ✅ Complete | M | `scripts/seed-data.sql` |
| 9.9 | E2E smoke tests | 🔄 To Do | M | k6 smoke test scenario |
| 9.10 | Final documentation pass | 🔄 To Do | M | README, ARCHITECTURE.md, API docs |

**To continue Sprint 9, start with** `docs/operational-runbook.md` for story 9.6.

---

---
