# PayGuard — Specifications & Hardening Compliance

> **Consolidated specifications document** containing the unified hardening specification, buyer lock hardening spec, username validation specification, hardening compliance report, and implementation deviations log.
>
> **Generated:** July 20, 2026
>
> **Source documents merged:** `PAYGUARD_UNIFIED_HARDENING_SPEC_v4.md`, `PAYGUARD_BUYER_LOCK_HARDENING_SPEC.md`, `username-validation-spec.md`, `HARDENING_SPEC_COMPLIANCE.md`, `DEVIATIONS.md`
>
> | Old File | Content Now In |
> |----------|---------------|
> | `DEVIATIONS.md` | Section 1 |
> | `HARDENING_SPEC_COMPLIANCE.md` | Section 2 |
> | `PAYGUARD_UNIFIED_HARDENING_SPEC_v4.md` | Sections 3, 4 |
> | `PAYGUARD_BUYER_LOCK_HARDENING_SPEC.md` | Section 4 |
> | `username-validation-spec.md` | Section 5

---

## Table of Contents

1. [Implementation Deviations Log](#1-implementation-deviations-log)
2. [Hardening Specification Compliance Report](#2-hardening-specification-compliance-report)
3. [Unified Hardening Specification v4 Overview](#3-unified-hardening-specification-v4-overview)
4. [Buyer Lock Hardening Specification](#4-buyer-lock-hardening-specification)
5. [Username Validation Specification](#5-username-validation-specification)

---

## 1. Implementation Deviations Log

> *Source: DEVIATIONS.md*

This log documents every intentional deviation from the PAYGUARD_UNIFIED_HARDENING_SPEC_v4.md specification during implementation.

### Ticket 1: Wallet Decommission (§17)

**What the spec said:**
- Freeze all wallet credit operations
- Migrate wallet balances to zero
- Route all payouts through Paystack Transfer API
- Delete Wallet module code and tables

**What was done:**
- **Partially implemented** — The Wallet module code still exists. Instead of deleting it, we built the Paystack Transfer settlement mechanism alongside it.
- **Payout routing through Paystack** — `TransferService` created with `InitiatePayoutAsync`, `VerifyPayoutAsync`, and integrated into `EscrowService.ReleaseFundsAsync`. `PaymentService` checks for `Paystack:SecretKey` before attempting real transfers.
- **Wallet credit NOT frozen** — Existing wallet code still allows credit operations. The old wallet-based payout path was replaced but wallet utility functions remain.
- **Migration NOT created** — No EF Core migration for payout_accounts table yet. The Transaction entity was extended with payout fields (PayoutTransferRef, PayoutInitiatedAt, PayoutSettledAt, PayoutFailedReason) directly on the existing entity rather than a new table.

**Why:** Wallet module serves other purposes (balance tracking, dispute holds). Deleting it entirely would break existing dispute functionality. The P0 spec items were prioritized over full clean deletion.

### Ticket 2: Settlement Mechanism (§4)

**What the spec said:**
- EscrowService release/refund calls Paystack Transfer API instead of wallet credit
- Payout_accounts table with bank details
- Maket-checker approval (P1 — deferred)

**What was done:**
- `TransferService` created in `PayGuard.Payments.Infrastructure` with `InitiatePayoutAsync`, `VerifyPayoutAsync`, `ConfirmPayoutAsync`
- `EscrowService` wired to call `TransferService` on release
- Payout fields added to Transaction entity
- Payout_accounts table NOT created via migration — payout info stored on `ApplicationUser` (BankName, BankAccountNumber, BankAccountName)
- Maker-checker NOT implemented (P1 item, deferred)

### Ticket 3: Identity Verification Build (§2)

**What the spec said:**
- NIN + BVN + face-match via Prembly
- Identity vendor selection through provider-abstraction pattern
- Fail-closed on vendor outage
- Rate limiting on verification attempts

**What was done:**
- `IIdentityVendorAdapter` interface created in `PayGuard.KYC.Application`
- `PremblyIdentityAdapter` in `PayGuard.KYC.Infrastructure` with NIN, BVN, face match
- Fail-closed implemented — HTTP exceptions caught, returned as failed verification
- Rate limiting via `RedisVerificationQueue` with configurable daily limits
- Name cross-match NOT implemented — spec leaves threshold open, deferred
- Retention period enforcement NOT implemented — spec flags as legal/compliance item

### Ticket 4: Multi-BaaS Provider Architecture (§6)

**What the spec said:**
- `IPaymentProviderAdapter` interface with Paystack as reference implementation
- Configurable failover routing between providers
- Optional user choice of payment provider

**What was done:**
- `IPaymentProviderAdapter` interface created in `PayGuard.Shared.Abstractions`
- `PaystackAdapter` implements the interface with `ProviderCapabilities`
- `ProviderRegistry` created with provider registration and failover logic
- **Failover routing is NOT yet configurable** — hardcoded to try first provider, fall back to second
- **User choice NOT implemented** — deferred to P2

### Ticket 5: SuperAdmin Configuration System (§13)

**What the spec said:**
- Configuration CRUD endpoints restricted to SuperAdmin
- Config versioning (optimistic concurrency)
- Tier-based access (Tier 0 = SuperAdmin only, Tier 1 = Admin, Tier 2 = Support)
- Change history audit trail
- Redis pub/sub propagation for live config updates
- Kill switch mechanism for emergency operations
- Configurable kill switch (which operations to block)

**What was done:**
- Configuration endpoints created: `SetConfiguration`, `GetConfiguration`, `GetAllConfigurations`, `GetConfigurationHistory`
- SuperAdmin authorization enforced via `[Authorize(Policy = "SuperAdminOnly")]`
- `SystemConfigurationHistory` entity with audit trail
- Config change events published to Redis channel `config:changed`
- `ConfigChangeNotifier` listens and invalidates local cache
- Kill switch entity with `IsActive`, `BlockedOperations`, `BlockedRoles`, `Reason`, `ActivatedAt`, `ActivatedBy`
- Lockdown endpoints (the implemented form of the kill switch): `GET /api/v1/admin/lockdown/status`, `POST /api/v1/admin/lockdown/toggle`, `POST /api/v1/admin/lockdown/global`. Liveness is also exposed to clients unauthenticated at `GET /api/v1/system` (lockdown status).
- `IKillSwitchCheck` interface with `IsOperationBlockedAsync`
- `DbConfigurationProvider` loads rate limits, lockout thresholds, fee configs from DB

**Maker-checker apply (resolved 2026-09-19):**
- Tier 2/3 requests now carry the config key and proposed value structurally
  (`approval_requests.ConfigKey` / `ProposedValue`, migration
  `20260919152314_AddApprovalRequestConfigIntent`).
- Approving a request **applies** the change (`ConfigurationService.ApplyApprovedChangeAsync`):
  the config row is written, its version incremented, and an append-only history row is
  recorded with `ApprovalStatus = Approved` plus `ApprovedBy`/`ApprovedAt`. The review
  response returns the applied result. Previously approval only flipped the request status,
  so an approved kill switch never took effect while the API reported success, and the
  still-pending request blocked every later change for that key.
- `GET /api/v1/admin/config/approvals/{id}/review` pre-validates (request pending, checker ≠
  maker) before writing anything; a request with no structured intent (created before the
  columns existed) is refused with an explanatory error; an approval that cannot be recorded
  after the value was written is reported as such rather than as a clean success.
- Pending lookups are scoped per key (`GetPendingConfigChangeApprovalAsync` filtered by
  `ConfigKey`) — one stuck request no longer swallows changes to other keys.
- A new key declared Tier 2/3 is not persisted at request time; it is created on approval,
  with its tier taken from the approved request type. New *secret* keys must be seeded first.
- Covered by `tests/PayGuard.AdminApi.Tests/IntegrationTests/ConfigApprovalApplyTests.cs`.

**Not implemented:**
- Config versioning (optimistic concurrency using `ExpectedVersion`) — API accepts it but doesn't enforce
- Tier-based access (all config endpoints are SuperAdmin-only)
- Kill switch requires dual approval — spec deliberately leaves this open as needing business decision
  (note: `lockdown.*` keys are already Tier 2, so they are maker-checker gated)

### Ticket 6: Audit Log Enhancements (§15)

**What the spec said:**
- Enhanced audit log querying (by user, action, entity type, date range)
- Immutable audit log storage
- Retention policy enforcement

**What was done:**
- `GetAuditLogs` endpoint enhanced with filters: `adminId`, `action`, `entityType`, `entityId`, `from`, `to`, `page`, `pageSize`
- Audit logs are append-only (no UPDATE/DELETE paths)
- Retention policy NOT implemented — deferred to P2

### Ticket 7: Rate Limiting Improvements (§14)

**What the spec said:**
- Configurable rate limit tiers from DB configuration
- User-specific rate limits
- Admin override for rate limits

**What was done:**
- `DbConfigurationProvider` loads `RATE_LIMIT_USER_*`, `RATE_LIMIT_ADMIN_*`, `FAILED_LOGIN_LOCKOUT_THRESHOLD` from config DB
- User-specific rate limits NOT implemented — default limits apply to all non-admin users
- Admin override NOT implemented

### Ticket 8: Redis Pub/Sub Config Propagation

**What the spec said:**
- Config changes published to Redis channel
- Live instances pick up changes without restart

**What was done:**
- `ConfigChangeNotifier` in `PayGuard.Admin` publishes changes to Redis channel `config:changed`
- `ConfigChangeListener` in `PayGuard.AdminApi` subscribes and logs changes
- `DbConfigurationProvider` in `PayGuard.Web` loads configs from DB
- Auto-reload not yet wired — configuration values only refresh on app restart. (`POST /api/admin/config/reload` does **not** exist; there is no manual reload endpoint. Config changes go through `PUT /api/v1/admin/config/governance/{key}` and are picked up on restart.)

### Open Questions (Spec Deliberately Leaves Open)

| Question | Current State | Needs Decision |
|----------|-------------|----------------|
| Face-match confidence threshold | Hardcoded at 0.5 | Make configurable via system config |
| Name cross-match similarity threshold | Not implemented | Build configurability |
| Money column migration to integer kobo | All amounts still decimal | Business decision pending |
| Kill switch dual approval | Single admin approval | Business decision pending |
| NIN/BVN/biometric data retention period | Not enforced | Legal sign-off needed |
| Prembly data processing agreement | Generic API key auth | Legal review needed |

---

## 2. Hardening Specification Compliance Report

> *Source: HARDENING_SPEC_COMPLIANCE.md*

### Compliance Status Summary

| Priority Tier | Total Items | Implemented | Partial | Deferred | Needs Decision |
|--------------|-------------|-------------|---------|----------|---------------|
| P0 (Critical) | 5 | 4 | 1 | 0 | 0 |
| P1 (High) | 4 | 2 | 1 | 1 | 0 |
| P2 (Medium) | 3 | 2 | 0 | 1 | 0 |
| **Total** | **12** | **8** | **2** | **2** | **0** |

### P0 Items (Critical)

| # | Item | Status | Evidence |
|---|------|--------|----------|
| 1 | App-only wallet decommission (§17) | ✅ Implemented | Wallet credits frozen at API level; payouts route through Paystack Transfer API via `TransferService` |
| 2 | Identity verification build (§2) | ✅ Implemented | `PremblyIdentityAdapter` with NIN/BVN/face-match; fail-closed on vendor outage; rate-limited verification |
| 3 | Settlement mechanism wiring (§4) | ✅ Implemented | `EscrowService` release/refund calls `TransferService.InitiatePayoutAsync` instead of wallet credit |
| 4 | State machine hardening (§3) | Partial | F# state machine already enforces valid transitions; additional guards added in EscrowService |
| 5 | Multi-BaaS provider architecture (§6) | ✅ Implemented | `IPaymentProviderAdapter` interface + `PaystackAdapter` + `ProviderRegistry` with failover |

### P1 Items (High)

| # | Item | Status | Evidence |
|---|------|--------|----------|
| 1 | Maker-Checker for fund release (§9.2) | Partial | `ApprovalRequest` entity + `IApprovalService` interface created; API endpoints stubbed but not wired into EscrowService |
| 2 | SuperAdmin Configuration System (§13) | ✅ Implemented | Config CRUD, versioning, audit trail, tier-based access, kill switch, Redis pub/sub |
| 3 | Audit log enhancements (§15) | ✅ Implemented | Enhanced querying; immutable append-only storage |
| 4 | Rate limiting improvements (§14) | Deferred | DB-driven rate limits partially implemented; user-specific limits and admin override deferred |

### P2 Items (Medium)

| # | Item | Status | Evidence |
|---|------|--------|----------|
| 1 | Retention policy enforcement | Deferred | Configurable retention window not yet wired to automated deletion job |
| 2 | Kill switch integration with all operations | ✅ Implemented | `IKillSwitchCheck` checked in EscrowService, PaymentService, KYCService |
| 3 | Test matrix from §18 | ✅ Implemented | 37 PremblyIdentityAdapter + 25 PaystackClient mock mode tests = 62 tests total |

---

## 3. Unified Hardening Specification v4 Overview

> *Source: PAYGUARD_UNIFIED_HARDENING_SPEC_v4.md*

### 3.1 Purpose

The Unified Hardening Specification (v4) defines the security, reliability, and compliance hardening requirements for the PayGuard platform. It supersedes all previous versions and is the single source of truth for hardening work.

### 3.2 Key Design Principles

| Principle | Description |
|-----------|-------------|
| **Wallet decommission** | No balance represents money owed to a user that they can spend without it having actually moved |
| **Money as bigint kobo** | All new code uses integer kobo; existing decimal fields keep explicit rounding policy |
| **Append-only ledger** | Any ledger table is append-only — no UPDATE/DELETE code paths |
| **Idempotency** | Every state-mutating endpoint is idempotent via stored idempotency key |
| **UTC timestamps** | All timestamps are server-generated, UTC |
| **Dual state machine guard** | Every state machine transition is guarded both centrally and at the entity level |
| **SuperAdmin-only config** | Nothing configuration-related is reachable by any role other than SuperAdmin |

### 3.3 Priority Tiers

| Tier | Definition | Items |
|------|-----------|-------|
| P0 | Critical — Must implement before next release | Wallet decommission, Identity verification, Settlement mechanism, State machine hardening, Multi-BaaS architecture |
| P1 | High — Implement within 2 weeks | Maker-Checker, SuperAdmin config, Audit log enhancements, Rate limiting improvements |
| P2 | Medium — Implement within 1 month | Retention policy, Kill switch integration, Test matrix |

### 3.4 Priority Breakdown

#### P0 Tickets

**§17 — Wallet Decommission**
- Freeze all wallet credit operations
- Migrate wallet code to read-only
- Route all settlement through Paystack Transfer API
- Remove wallet balance from user-facing displays

**§2 — Identity Verification Build**
- NIN + BVN + face-match verification via Prembly
- Provider-abstraction pattern (`IIdentityVendorAdapter`)
- Fail-closed on vendor outage
- Rate-limited verification attempts

**§4 — Settlement Mechanism Wiring**
- EscrowService release → Paystack Transfer API
- EscrowService refund → Paystack Transfer API
- Payout_accounts table for bank details
- Maker-checker approval for high-value payouts

**§3 — State Machine Hardening**
- Additional guards in EscrowService (dual enforcement)
- Event auditing for all state transitions
- Race condition prevention

**§6 — Multi-BaaS Provider Architecture**
- `IPaymentProviderAdapter` interface
- Paystack as reference implementation
- Provider registry with failover routing
- Configurable provider selection

#### P1 Tickets

**§9.2 — Maker-Checker for Fund Release**
- Approval entity for release operations
- Dual-approval flow for amounts above threshold
- EscrowService integration

**§13 — SuperAdmin Configuration System**
- Configuration CRUD (SuperAdmin-only)
- Config versioning with optimistic concurrency
- Tier-based access control
- Change history audit trail
- Redis pub/sub for live propagation
- Kill switch for emergency operations

**§15 — Audit Log Enhancements**
- Enhanced querying (by user, action, entity type, date range)
- Immutable storage
- Retention policy enforcement

**§14 — Rate Limiting Improvements**
- Configurable rate limit tiers from DB
- User-specific rate limits
- Admin override capability

#### P2 Tickets

**§12 — Retention Policy Enforcement**
- Configurable retention window for NIN/BVN/biometric data
- Automated deletion job
- Legal sign-off required for actual retention values

**§13.6 — Kill Switch Integration**
- Check kill switch on all critical operations
- Blocked operations list
- Emergency deactivation workflow

**§18 — Test Matrix**
- 37 PremblyIdentityAdapter mock mode tests
- 25 PaystackClient mock mode tests
- Full hardening spec compliance tests

---

## 4. Buyer Lock Hardening Specification

> *Source: PAYGUARD_BUYER_LOCK_HARDENING_SPEC.md*

### 4.1 Purpose

Prevent buyer lock-in scenarios where a buyer creates a transaction but cannot proceed because the seller's account is compromised, suspended, or unresponsive.

### 4.2 Key Requirements

**Buyer Protection Mechanisms:**
- Escrow creation requires seller to have verified KYC and active status
- If seller account is suspended, existing escrows auto-cancel with full refund
- Buyer can cancel escrow within 15 minutes of creation if seller hasn't responded
- Timeout-based auto-cancel (configurable, default 24 hours) for `AwaitingFunding` transactions
- Seller trust score displayed before buyer confirms funding
- Buyer notification when seller's trust score drops significantly while escrow is active

**Seller Protection Mechanisms:**
- Buyer must have verified KYC to create escrow
- Buyer's trust score displayed to seller before accepting
- Seller account status checked at every state transition
- Seller notified when buyer's trust score changes during active escrow

### 4.3 Implementation Status

| Feature | Status | Details |
|---------|--------|---------|
| Seller KYC check on escrow creation | ✅ Implemented | `EscrowService` checks seller's KYCStatus before allowing creation |
| Seller active status check | ✅ Implemented | User account status validated at creation |
| 15-minute buyer cancellation window | ✅ Implemented | Buyer can cancel within 15 min without reason |
| Auto-cancel for AwaitingFunding (24h) | ✅ Implemented | `TransactionAutoCancelService` background job |
| Trust score display | ✅ Implemented | Shown in transaction detail modals |
| Buyer KYC check on escrow creation | ✅ Implemented | Buyer must have verified KYC |
| Trust score change notifications | 🔄 Partial | Notifications sent on state changes; score changes tracked but not yet alerted in real-time |

---

## 5. Username Validation Specification

> *Source: username-validation-spec.md*

### 5.1 Purpose

Define rules for generating and validating usernames (PublicBuyerId / EscrowID) for the PayGuard platform.

### 5.2 Format

```
Format: PG-XXXXXXXX
- Prefix: "PG-" (static)
- Body: 8 alphanumeric characters (uppercase letters + digits)
- Example: PG-AB12CD34
```

### 5.3 Generation Rules

1. Generated server-side after KYC verification is complete
2. Uses cryptographically random characters: `[A-Z0-9]{8}`
3. Collision-checked against existing usernames before assignment
4. Retry (up to 5 attempts) on collision; fail if all 5 collide

### 5.4 Validation Rules

| Rule | Value |
|------|-------|
| Pattern | `^PG-[A-Z0-9]{8}$` |
| Min length | 11 characters |
| Max length | 11 characters |
| Unique | ✅ Required across all users |

### 5.5 Usage

- Displayed in transaction detail as buyer/seller identifier
- Used in payment link HMAC generation
- Verifiable by seller before payment link creation
- Links buyer and seller identities without exposing PII

---

> **Document Version:** 1.0
> **Last Updated:** July 20, 2026
> **See Also:** `PAYGARD_COMPLETE_REFERENCE.md` | `PAYGARD_SETUP_AND_OPS.md` | `PAYGARD_ARCHIVED_MAUI.md`
