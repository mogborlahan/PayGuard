# ADR-000: PayGuard Architecture Decision Records (Index & Overview)

**Status:** Accepted

**Date:** 2026-06-30

**Deciders:** Platform Engineering Team

---

## Table of Contents

1. [Scope](#1-scope)
2. [Overall Architecture](#2-overall-architecture)
3. [ADR Index](#3-adr-index)
4. [Decision 1: Modular Monolith over Microservices](#4-decision-1-modular-monolith-over-microservices)
5. [Decision 2: F# for Escrow State Machine](#5-decision-2-f-for-escrow-state-machine)
6. [Decision 3: Paystack as Payment Gateway](#6-decision-3-paystack-as-payment-gateway)
7. [Decision 4: ASP.NET Core Identity + JWT Bearer](#7-decision-4-aspnet-core-identity--jwt-bearer)
8. [Decision 5: Clean Architecture per Module](#8-decision-5-clean-architecture-per-module)
9. [Decision 6: Central Package Management](#9-decision-6-central-package-management)
10. [Decision 7: FluentValidation over Data Annotations](#10-decision-7-fluentvalidation-over-data-annotations)
11. [Decision 8: SignalR for Real-time Communication](#11-decision-8-signalr-for-real-time-communication)
12. [Decision 9: Result Monad over Exceptions for Domain Errors](#12-decision-9-result-monad-over-exceptions-for-domain-errors)
13. [Decision 10: Entity Framework Core with PostgreSQL](#13-decision-10-entity-framework-core-with-postgresql)
14. [Consequences](#14-consequences)
15. [References](#15-references)

---

## 1. Scope

This document serves as the **index and authoritative record** of all significant architectural decisions made for the PayGuard platform. Each decision records the context, options considered, rationale, and consequences.

**Related ADRs:**

| ADR | Title | Status | Location |
|-----|-------|--------|----------|
| ADR-000 | Architecture Decision Records (this document) | ✅ Accepted | `docs/adr/000-architecture-decision-records.md` |
| ADR-001 | Event Broker & Object Storage Architecture | ✅ Accepted | `docs/adr/001-data-architecture-event-broker-and-object-storage.md` |

---

## 2. Overall Architecture

```
┌──────────────────────────────────────────────────────────────┐
│                   PayGuard Modular Monolith                   │
├────────────┬──────────┬──────────┬──────────┬────────────────┤
│   Web      │ Identity │ Escrow   │ Wallet   │  Payments      │
│  (Host)    │ (Module) │ (Module) │ (Module) │  (Module)      │
├────────────┼──────────┼──────────┼──────────┼────────────────┤
│   KYC      │ Dispute  │ Notif.   │ Admin    │  Shared        │
│  (Module)  │ (Module) │ (Module) │ (Module) │  (Kernel)      │
├────────────┴──────────┴──────────┴──────────┴────────────────┤
│                  F# EscrowEngine + Fraud                       │
├──────────────────────────────────────────────────────────────┤
│         PostgreSQL │ Redis │ RabbitMQ │ MinIO                 │
└──────────────────────────────────────────────────────────────┘
```

---

## 3. ADR Index

| # | Decision | Status | Section |
|---|----------|--------|---------|
| 1 | Modular Monolith over Microservices | ✅ Accepted | 4 |
| 2 | F# for Escrow State Machine | ✅ Accepted | 5 |
| 3 | Paystack as Payment Gateway | ✅ Accepted | 6 |
| 4 | ASP.NET Core Identity + JWT Bearer | ✅ Accepted | 7 |
| 5 | Clean Architecture per Module | ✅ Accepted | 8 |
| 6 | Central Package Management | ✅ Accepted | 9 |
| 7 | FluentValidation over Data Annotations | ✅ Accepted | 10 |
| 8 | SignalR for Real-time Communication | ✅ Accepted | 11 |
| 9 | Result Monad over Exceptions for Domain Errors | ✅ Accepted | 12 |
| 10 | Entity Framework Core with PostgreSQL | ✅ Accepted | 13 |

---

## 4. Decision 1: Modular Monolith over Microservices

### Status

✅ Accepted

### Context

PayGuard is an early-stage fintech startup. The team is small (2-4 engineers) and needs to deliver a production-ready escrow platform quickly. The platform handles sensitive financial transactions where data consistency across modules (e.g., escrow → wallet → payments) is critical.

### Decision

**Use a modular monolith architecture** — a single deployable unit with clearly separated modules, each following Clean Architecture.

### Options Considered

| Option | Description |
|--------|-------------|
| **Modular Monolith** | Single deployment, module boundaries enforced at the code level via separate projects and dependency rules |
| **Microservices** | Independently deployable services communicating over HTTP/messaging |
| **Traditional Monolith** | Single project without module boundaries |

### Rationale

1. **Strong consistency** — Escrow transactions require ACID guarantees across tables (escrow, wallet, payment). A monolith with a single database provides this without distributed transaction complexity.

2. **Development velocity** — The team can build, test, and deploy all modules simultaneously without managing inter-service versioning, API contracts, or service discovery.

3. **Operational simplicity** — One deployment, one set of health checks, one monitoring dashboard. RabbitMQ and MinIO are the only auxiliary services.

4. **Migration path** — Module boundaries (separate projects, separate DbContexts, separate schemas) make future extraction into microservices straightforward when team scale demands it.

5. **SignalR integration** — Real-time updates (transaction status changes) are trivial within a single process; cross-service real-time would require a backplane.

### Consequences

**Positive:**
- Simpler development, testing, and debugging
- ACID transactions across all modules
- Single deployment artifact
- Fast inter-module communication (in-process)
- Clear module boundaries ready for future extraction

**Negative:**
- Single deployment means coordinated releases for all changes
- Cannot scale modules independently
- Build and test times increase with codebase size
- Stronger discipline needed to prevent module boundary violations

---

## 5. Decision 2: F# for Escrow State Machine

### Status

✅ Accepted

### Context

The escrow transaction lifecycle involves 10 distinct states (Created → AwaitingFunding → Funded → InProgress → Delivered → Disputed → UnderReview → Released / Refunded / Cancelled) with 8 possible transitions. Invalid state transitions (e.g., releasing funds from Created state) would cause financial loss. This is a domain where correctness is paramount.

### Decision

**Implement the escrow state machine in F# using discriminated unions.**

### Options Considered

| Option | Description |
|--------|-------------|
| **F# Discriminated Unions** | Compile-time enforcement of valid states and transitions |
| **C# Enum-based state machine** | Runtime validation with if/switch statements |
| **C# State Machine libraries** | e.g., Stateless, Mealy |

### Rationale

1. **Compile-time safety** — F# discriminated unions make invalid states (e.g., Released while not Funded) impossible at compile time. An enum-based approach requires runtime validation that is easy to miss in code reviews.

2. **Exhaustive pattern matching** — The F# compiler warns when a match expression doesn't handle all cases, ensuring every transition is explicitly accounted for.

3. **Domain modeling fit** — F# excels at algebraic data types. The escrow domain (states, transitions, errors) maps naturally to discriminated unions.

4. **C# interop** — The `applyTransitionByCode` function exposes an int-based API for C# callers, keeping the F# surface area minimal.

### Consequences

**Positive:**
- Zero invalid state transitions possible at compile time
- Self-documenting state machine — the types tell the story
- Pattern matching forces exhaustive handling of all cases

**Negative:**
- Team needs F# literacy (mitigated by small F# surface area)
- Build requires F# compiler (included in .NET SDK)
- Debugging across C#/F# boundary is slightly harder

---

## 6. Decision 3: Paystack as Payment Gateway

### Status

✅ Accepted

### Context

PayGuard serves the Nigerian market. Users need to fund escrow transactions using local payment methods (bank transfer, USSD, card) and businesses need settlement in NGN.

### Decision

**Use Paystack as the primary payment gateway.**

### Options Considered

| Option | Description |
|--------|-------------|
| **Paystack** | Nigerian payment gateway with the best developer experience, virtual accounts, and Transfer API |
| **Flutterwave** | Strong alternative, supports multiple African currencies |
| **Interswitch** | Established Nigerian processor, heavier integration |
| **Stripe** | Limited Nigeria support at time of decision |

### Rationale

1. **Nigerian market focus** — Paystack is Nigeria's leading payment gateway, supporting cards, bank transfers, USSD, and mobile money.

2. **Dedicated virtual accounts** — Paystack's dedicated virtual account API (Plan MVP #14) allows automatic funding without webhook polling, critical for escrow deposits.

3. **Transfer API** — Paystack Transfers support wallet withdrawals and seller settlements.

4. **Developer experience** — Excellent API documentation, test mode, webhook verification, and .NET SDK.

5. **No SSRCC requirement** — Paystack operates under a payment facilitation model, reducing regulatory overhead for PayGuard.

### Consequences

**Positive:**
- Fast integration with Nigerian payment methods
- Virtual accounts enable automatic escrow funding
- Transfer API enables wallet withdrawals
- Webhook for async payment confirmation

**Negative:**
- Vendor lock-in for payment processing
- Transaction fees (1.5% + ₦100 on local cards)
- Requires Paystack merchant account
- NGN-only settlement (multi-currency is future work)

---

## 7. Decision 4: ASP.NET Core Identity + JWT Bearer

### Status

✅ Accepted

### Context

PayGuard needs secure user authentication with registration, login, email/phone verification, role-based authorization (Buyer, Seller, Admin), and token management.

### Decision

**Use ASP.NET Core Identity with JWT Bearer authentication.**

### Options Considered

| Option | Description |
|--------|-------------|
| **ASP.NET Core Identity + JWT** | Built-in, mature, extensible with Entity Framework |
| **Auth0 / Firebase Auth** | Third-party identity, managed service |
| **Duende IdentityServer** | OpenID Connect provider |
| **Custom auth** | Hand-rolled password hashing and session management |

### Rationale

1. **Zero external dependency** — ASP.NET Core Identity is included in the framework. No third-party service or additional cost.

2. **Full control** — User data stays in our PostgreSQL database. No reliance on external uptime for authentication.

3. **Extensibility** — IdentityUser<Guid> can be extended with KYC status, trust score, and other PayGuard-specific fields.

4. **JWT statelessness** — Access tokens enable stateless API authorization, critical for future mobile app integration.

5. **Role management** — Built-in RoleManager works perfectly for Buyer / Seller / Admin roles.

### Consequences

**Positive:**
- No recurring cost for auth
- Full data ownership
- Extensible user model
- JWT works with mobile/SPA clients

**Negative:**
- Self-managed token rotation and security
- Need to implement password reset, email confirmation ourselves
- No social login out of the box (future enhancement)

---

## 8. Decision 5: Clean Architecture per Module

### Status

✅ Accepted

### Context

Each module (Identity, Escrow, Wallet, Payments, KYC, Dispute, Notifications, Admin) needs clear separation of concerns to maintain testability and prevent architectural erosion as the codebase grows.

### Decision

**Each module follows Clean Architecture with three layers: Domain → Application (Interfaces) → Infrastructure (Implementations).**

### Architecture Per Module

```
PayGuard.Xxx/
├── Domain/           # Entities, aggregates, repository interfaces, value objects
│   ├── XxxEntity.cs
│   └── IXxxRepository.cs
├── Application/      # Service interfaces, DTOs, command records
│   ├── IXxxService.cs
│   └── DependencyInjection.cs (static extension method)
└── Infrastructure/   # DbContext, repository implementations, service implementations
    ├── XxxDbContext.cs
    ├── XxxRepository.cs
    └── XxxService.cs
```

### Rationale

1. **Testability** — Domain logic depends only on interfaces; infrastructure can be mocked in unit tests.

2. **Separation of concerns** — Database, HTTP, and external service concerns don't leak into domain logic.

3. **Module independence** — Each module can be extracted to a microservice by moving its project and re-exposing its DI registration.

4. **Consistency** — All modules follow the same pattern, reducing cognitive load.

### Consequences

**Positive:**
- High testability with interface-based mocking
- Clear boundaries prevent architectural erosion
- Extraction-ready for microservices

**Negative:**
- More files per module (3+ projects × modules)
- Interface indirection adds some complexity

---

## 9. Decision 6: Central Package Management

### Status

✅ Accepted

### Context

With 14 projects (12 C# + 2 F#), managing NuGet package versions across all `.csproj` files creates maintenance burden and version drift risk.

### Decision

**Use .NET Central Package Management (CPM) via `Directory.Packages.props`.**

### Implementation

```xml
<!-- Directory.Packages.props -->
<Project>
  <PropertyGroup>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
  </PropertyGroup>
  <ItemGroup>
    <PackageVersion Include="Microsoft.EntityFrameworkCore" Version="10.0.8" />
    <!-- 17 more packages -->
  </ItemGroup>
</Project>
```

All `.csproj` files reference packages without explicit versions:
```xml
<PackageReference Include="Microsoft.EntityFrameworkCore" />
```

### Rationale

1. **Single source of truth** — All package versions in one file, easy to review and update.

2. **Version consistency** — Eliminates the risk of different modules using different versions of the same package.

3. **Simpler upgrades** — Update one version number instead of 14.

### Consequences

**Positive:**
- Zero version conflicts between modules
- Simplified project files
- Automated dependency updates (Dependabot/Renovate handle one file)

**Negative:**
- All modules must use the same version of shared packages
- Transitive dependency conflicts can be harder to diagnose

---

## 10. Decision 7: FluentValidation over Data Annotations

### Status

✅ Accepted

### Context

PayGuard has 20+ request DTOs across 7 controllers that require validation (e.g., email format, amount > 0, password complexity, required fields).

### Decision

**Use FluentValidation with automatic validation instead of Data Annotations.**

### Options Considered

| Option | Description |
|--------|-------------|
| **FluentValidation** | External validation library with composable rules, conditional validation, and automatic integration |
| **Data Annotations** | Built-in `[Required]`, `[EmailAddress]`, etc. on DTO properties |
| **FluentValidation + Auto-Validation** | FluentValidation with `AddFluentValidationAutoValidation()` replacing `[ApiController]` model validation |

### Rationale

1. **Separation of concerns** — Validation rules are separate from DTOs, keeping DTOs as plain records.

2. **Composable rules** — Complex validators (e.g., "amount must be > 0 and currency must match wallet currency") are trivial with FluentValidation's `RuleFor().Must()`.

3. **Automatic integration** — `AddFluentValidationAutoValidation()` + `SuppressModelStateInvalidFilter` replaces ASP.NET's built-in validation, returning consistent error responses.

4. **Conditional validation** — Different validation rules based on state (e.g., different rules for creating vs. funding a transaction).

### Consequences

**Positive:**
- Clean DTOs without validation attributes
- Powerful, composable validation rules
- Consistent error response format
- Testable validators in isolation

**Negative:**
- Additional NuGet dependency
- Developers must remember to create validators for new DTOs

---

## 11. Decision 8: SignalR for Real-time Communication

### Status

✅ Accepted

### Context

Escrow transactions are time-sensitive. Users need immediate updates when transactions change status (funded, delivered, released, disputed) without polling the API.

### Decision

**Use SignalR for real-time communication.**

### Implementation

```
/hubs/transaction    → Transaction status updates (join by transactionId or userId)
/hubs/notification   → Real-time notification delivery (planned for Sprint 6)
/hubs/admin          → Admin alerts (planned for Sprint 6)
```

### Options Considered

| Option | Description |
|--------|-------------|
| **SignalR** | Built-in WebSocket abstraction with automatic fallback to SSE/long-polling |
| **Polling** | Client polls API every N seconds |
| **Server-Sent Events** | One-directional, no browser support in some environments |
| **Third-party** | Pusher, Ably, Firebase |

### Rationale

1. **Built into ASP.NET Core** — No additional dependencies or licensing costs.

2. **Automatic fallback** — WebSocket → Server-Sent Events → Long Polling, works in all environments.

3. **Group-based routing** — Users join groups by userId and transactionId, receiving only relevant updates.

4. **Mobile-ready** — SignalR client available for React Native, supporting the mobile app.

### Consequences

**Positive:**
- Instant updates without polling
- Server-side push reduces API load
- Works with React Native mobile app
- No third-party cost

**Negative:**
- WebSocket connections consume server resources
- Requires sticky sessions or Redis backplane for horizontal scaling
- Connection management adds client complexity

---

## 12. Decision 9: Result Monad over Exceptions for Domain Errors

### Status

✅ Accepted

### Context

Domain operations (fund transaction, release funds, transfer money) have expected failure modes (insufficient balance, invalid state, unauthorized). Using exceptions for flow control violates Clean Architecture principles.

### Decision

**Use a Result monad (`Result<T>` / `Result`) to represent operation outcomes.**

```csharp
public class Result
{
    public bool IsSuccess { get; }
    public bool IsFailure => !IsSuccess;
    public string Error { get; }
    public static Result Success() => new(true, null);
    public static Result Failure(string error) => new(false, error);
}

public class Result<T> : Result
{
    public T Value { get; }
    public static Result<T> Success(T value) => new(value, true, null);
    public static Result<T> Failure(string error) => new(default, false, error);
}
```

### Options Considered

| Option | Description |
|--------|-------------|
| **Result monad** | Custom `Result<T>` type in PayGuard.Shared |
| **Exceptions** | `throw new InvalidOperationException(...)` for domain errors |
| **FluentValidation pattern** | Validation-style result with errors collection |
| **OneOf / Union types** | Third-party discriminated unions for C# |

### Rationale

1. **Explicit error handling** — Callers must check `IsSuccess` / `IsFailure` — errors can't be silently ignored.

2. **No exception overhead** — Expected failures don't incur the performance cost of stack trace construction.

3. **Clean domain code** — Service methods return `Result<T>` instead of throwing, keeping the domain logic pure.

4. **Controller integration** — Controllers can pattern-match on the result to return appropriate HTTP status codes.

### Consequences

**Positive:**
- Explicit error handling at every boundary
- No exceptions for expected failures
- Clean controller -> service flow
- Self-documenting failure modes

**Negative:**
- No built-in monad comprehension (no `Select`/`Bind` helpers yet)
- Every caller must handle `Result<T>` explicitly
- Not compatible with `async`/`await` exception propagation in middleware

---

## 13. Decision 10: Entity Framework Core with PostgreSQL

### Status

✅ Accepted

### Context

PayGuard has 8 database schemas (identity, escrow, wallet, payments, kyc, dispute, notifications, admin) with relational data requiring ACID transactions and complex queries.

### Decision

**Use Entity Framework Core 10 with Npgsql (PostgreSQL provider).**

### Schema Architecture

Each module has its own DbContext and PostgreSQL schema:

| Module | Schema | DbContext | Tables |
|--------|--------|-----------|--------|
| Identity | `identity` | `IdentityDbContext` | AspNetUsers, AspNetRoles, etc. |
| Escrow | `escrow` | `EscrowDbContext` | transactions, transaction_events |
| Wallet | `wallet` | `WalletDbContext` | wallets, wallet_transactions |
| Payments | `payments` | `PaymentDbContext` | payments |
| KYC | `kyc` | `KYCDbContext` | kyc_documents |
| Dispute | `dispute` | `DisputeDbContext` | disputes, dispute_evidence |
| Notifications | `notifications` | `NotificationDbContext` | notifications |
| Admin | `admin` | `AdminDbContext` | audit_logs, system_configurations |

### Options Considered

| Option | Description |
|--------|-------------|
| **EF Core + Npgsql** | Full ORM with PostgreSQL provider, migrations, LINQ |
| **Dapper** | Micro-ORM, raw SQL, high performance |
| **ADO.NET** | Raw database access, full control |
| **Raw SQL + DbUp** | Versioned SQL migrations, no ORM |

### Rationale

1. **Productivity** — EF Core provides migrations, change tracking, LINQ queries, and relationship management out of the box.

2. **PostgreSQL support** — Npgsql is a mature, well-maintained provider with full PostgreSQL feature support.

3. **Modular schemas** — Separate DbContexts per module with separate PostgreSQL schemas provide clean separation while sharing the same database.

4. **Migration management** — EF migrations provide version-controlled schema changes.

### Consequences

**Positive:**
- Rapid development with LINQ and change tracking
- Type-safe queries
- Automated migration generation
- 8 separate schemas for module isolation

**Negative:**
- ORM overhead for complex queries (can use raw SQL via `FromSqlRaw`)
- N+1 query risk requires developer awareness
- Migration management across 8 DbContexts adds complexity

---

## 14. Consequences

### 14.1 Overall Positive

- **Rapid development** — Modular monolith + EF Core + CPM enables fast feature delivery
- **Correctness** — F# state machine + Result monad + FluentValidation prevent entire classes of bugs
- **Production readiness** — Paystack, PostgreSQL, Redis, RabbitMQ, MinIO form a production-grade stack
- **Mobile-ready** — JWT + SignalR + clean REST API enable the React Native frontend
- **Migratable** — Module boundaries and S3-compatible storage support future extraction

### 14.2 Overall Negative

- **Team capability** — Requires proficiency in C#, F#, PostgreSQL, Redis, RabbitMQ, MinIO, and Paystack
- **Infrastructure** — Docker Compose runs 4 services (soon 5 with WiFicall.ng stubs)
- **Testing investment** — 8 DbContexts, 8 modules, and F# interop require comprehensive test strategy
- **Vendor lock-in** — Paystack dependency for payment processing (mitigated by interface abstraction)

### 14.3 Risks & Mitigations

| Risk | Mitigation |
|------|------------|
| F# knowledge gap | Small F# surface area; team can learn incrementally |
| Module boundary erosion | Code review enforcement; Clean Architecture per module |
| EF Core performance | Raw SQL for complex queries; selective includes; projection |
| Paystack dependency | Interface abstraction (`IPaystackClient`) enables swap |
| Monolith scalability | Module boundaries enable extraction when needed |

---

## 15. References

| Resource | Link |
|----------|------|
| .NET Modular Monoliths | [learn.microsoft.com/en-us/dotnet/architecture/modern-web-apps-azure/](https://learn.microsoft.com/en-us/dotnet/architecture/modern-web-apps-azure/) |
| F# Discriminated Unions | [learn.microsoft.com/en-us/dotnet/fsharp/language-reference/discriminated-unions](https://learn.microsoft.com/en-us/dotnet/fsharp/language-reference/discriminated-unions) |
| Paystack API | [paystack.com/docs](https://paystack.com/docs) |
| ASP.NET Core Identity | [learn.microsoft.com/en-us/aspnet/core/security/authentication/identity](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/identity) |
| FluentValidation | [docs.fluentvalidation.net](https://docs.fluentvalidation.net) |
| SignalR | [learn.microsoft.com/en-us/aspnet/core/signalr](https://learn.microsoft.com/en-us/aspnet/core/signalr) |
| EF Core with PostgreSQL | [npgsql.org/efcore](https://www.npgsql.org/efcore) |
| Central Package Management | [learn.microsoft.com/en-us/nuget/consume-packages/central-package-management](https://learn.microsoft.com/en-us/nuget/consume-packages/central-package-management) |
| Clean Architecture | [learn.microsoft.com/en-us/dotnet/architecture/modern-web-apps-azure/](https://learn.microsoft.com/en-us/dotnet/architecture/modern-web-apps-azure/) |
