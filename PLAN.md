# PayGuard — Project Plan

## Vision
To become Nigeria's most trusted transaction protection platform, enabling individuals and businesses to buy and sell online with confidence, transparency, and security.

## Mission
To provide affordable, accessible, and transparent transaction protection services that empower Nigerians to engage in e-commerce without fear of fraud or financial loss.

**Value Proposition:** *"Pay First Without Risk"*

---

## Technology Stack

| Layer | Technology | Purpose |
|-------|-----------|---------|
| Runtime | .NET 10 (ASP.NET Core) | HTTP API host, middleware |
| Domain Logic | F# 10 | Escrow state machine, fraud rules, financial calcs |
| Database | PostgreSQL 16 (via Docker) | Primary data store |
| Object Storage | MinIO (S3-compatible) | KYC documents, dispute evidence, receipts |
| Message Broker | RabbitMQ (via Docker) | Async event processing, notification delivery |
| Caching | Redis 7 | Sessions, rate limits, distributed locks, OTP |
| ORM | EF Core 10 + Npgsql | Data access (C# modules) |
| Real-time | SignalR | Live transaction updates |
| Auth | ASP.NET Core Identity + JWT | Authentication & authorization |
| Payments | Paystack | Payment processing, virtual accounts |
| Container | Docker / docker-compose | Local dev environment |
| Validation | System.ComponentModel.DataAnnotations (.NET 10 built-in) | Request DTO validation via DataAnnotations |
| Package Mgmt | Central Package Management (CPM) | Version-controlled NuGet packages via Directory.Packages.props |

---

## Architecture — Modular Monolith (Hybrid)

```
PayGuard.slnx
├── src/
│   ├── PayGuard.Web/              # ASP.NET Core host (controllers, middleware, hubs)
│   ├── PayGuard.Shared/           # Shared primitives, enums, value objects, Result type
│   ├── PayGuard.Identity/         # Module: Auth & user management
│   ├── PayGuard.Escrow/           # Module: Escrow orchestration (C#)
│   ├── PayGuard.Wallet/           # Module: Wallet & balances
│   ├── PayGuard.KYC/              # Module: Identity verification
│   ├── PayGuard.Payments/         # Module: Paystack integration
│   ├── PayGuard.Notifications/    # Module: Email, SMS, push
│   ├── PayGuard.Dispute/          # Module: Dispute resolution
│   ├── PayGuard.Admin/            # Module: Admin portal API
│   └── FSharp/
│       ├── PayGuard.EscrowEngine/ # Module: F# escrow state machine
│       └── PayGuard.Fraud/        # Module: Fraud detection (F#, not yet integrated)
├── tests/
│   ├── PayGuard.Shared.Tests/     # Value object and enum tests
│   └── PayGuard.EscrowEngine.Tests/ # Escrow state machine tests
├── database/migrations/           # SQL migrations & seeds
├── docker-compose.yml             # PostgreSQL + Redis + RabbitMQ + MinIO
├── Directory.Build.props          # Shared build properties (net10.0, Nullable, ImplicitUsings)
├── Directory.Packages.props       # Central Package Management (18 packages)
├── .env.example
├── PLAN.md
├── PROJECT_DOCUMENTATION.md
├── SPRINT_PLAN.md
└── PAYGUARD_REPORT.html
```

Each module follows Clean Architecture internally: **Domain → Application → Infrastructure**.

---

## MVP Features (14 items)

1. User Registration & Login
2. KYC Verification
3. Escrow Transaction Creation
4. Payment Funding (Paystack)
5. Escrow Wallet
6. Transaction Tracking (real-time via SignalR)
7. Buyer/Seller Notifications
8. Fund Release Workflow
9. Refund Workflow
10. Dispute Management
11. Admin Dashboard
12. Audit Logging
13. Reputation System
14. Virtual Account Funding

---

## Core Database Tables

```
users, transactions, transaction_events, wallets, wallet_transactions,
transaction_funding, kyc_documents, disputes, dispute_evidence,
notifications, audit_logs
```

---

## Escrow State Machine (F#)

```
Created → Funded → InProgress → Delivered → Released
    │         │         │           │
    └→ Cancelled  └→ Refunded  └→ Disputed → Released/Refunded
```

F# discriminated unions make invalid states (e.g. Released while not Funded) impossible at compile time.

---

## API Endpoints

- **Auth:** register, login, refresh, verify-email, verify-phone
- **Transactions:** CRUD, fund, confirm-delivery, request-release, cancel, dispute
- **Wallet:** balance, history, withdraw
- **KYC:** upload, status
- **Disputes:** list, detail, evidence, respond
- **Notifications:** list, mark-read
- **Admin:** users, transactions, KYC review, dispute resolution, audit logs

**SignalR Hubs:** `/hubs/transaction`, `/hubs/notification`, `/hubs/admin`

---

## Development Phases

| Phase | Duration | Deliverables |
|-------|----------|-------------|
| 1 — Foundation | Week 1-2 | Solution scaffold, Docker (PG + Redis + RabbitMQ + MinIO), shared kernel, FluentValidation, CPM, BaseController, CORS hardening, ADR |
| 2 — Identity | Week 1 | OTP delivery (email/SMS/voice), password reset, account lockout, integration tests |
| 3 — Escrow Engine | Week 1 | Authorization hardening, distributed locks (done), background services, event bus |
| 4 — Payments & Wallet | Week 2 | Paystack webhook, virtual accounts, wallet withdrawal, receipts |
| 5 — KYC & Trust | Week 2 | MinIO file upload, trust score, fraud integration, auto-KYC-status |
| 6 — Disputes & Notifications | Week 2 | Real email/SMS/push, SignalR hubs, event bus consumers, auto-escalation |
| 7 — Admin Portal | Week 1 | Audit logging middleware, wallet management, dashboard trends, admin portal (localhost-restricted) |
| 8 — Testing & Security | Week 2 | Full integration tests, property-based tests, load tests, security headers, API versioning, OpenTelemetry |
| 9 — Production Readiness | Week 2 | CI/CD, managed infra, monitoring, runbook, smoke tests |

---

## Key Architectural Decisions

- **F# for escrow engine:** State machines are safer with discriminated unions
- **Paystack direct API:** Simplest path for Nigerian payments + virtual accounts
- **RabbitMQ for event bus:** Decouples payment confirmations from notification delivery; prevents transaction failures when downstream services are offline
- **MinIO for object storage:** S3-compatible storage for KYC documents, dispute evidence, and receipts; prevents PostgreSQL bloat
- **Redis distributed locks:** Prevents double-release bugs
- **Modular monolith:** Fast iteration now; extract to microservices later
- **SignalR:** Real-time without polling
- **DataAnnotations:** Built-in request validation via `System.ComponentModel.DataAnnotations` with `IValidatableObject` for complex rules
- **Central Package Management (CPM):** Single source of truth for NuGet package versions across 14 projects
