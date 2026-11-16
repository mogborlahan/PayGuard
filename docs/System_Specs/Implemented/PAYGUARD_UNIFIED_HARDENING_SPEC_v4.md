# PayGuard — Unified Hardening Specification (v4)

**Supersedes v3** (which itself superseded the original conceptual spec and the standalone hardening plan). Same rule as before: this is the one continuous document — don't treat earlier versions as separate sources of truth.

**What's new in this version:**
1. A comprehensive **SuperAdmin Configuration System** (§13) — every operationally meaningful setting in the app, gated behind a role that is now actually distinct from `Admin` (the as-built audit found `Admin` currently has identical permissions to `SuperAdmin` — that's fixed here as a precondition for this whole section meaning anything).
2. A **multi-BaaS provider architecture** (§6) — Paystack becomes the reference implementation of a pluggable adapter, not a hardcoded dependency, with configurable failover and optional user choice of payment provider.

---

## 0. Non-Negotiables

1. No PayGuard-controlled balance ever represents money owed to a user (no wallet — see §17).
2. Money is `bigint` kobo wherever newly introduced; existing `decimal` columns get an explicit, tested rounding policy until migrated.
3. The ledger is append-only and is a record of instructions/outcomes, never a spendable balance.
4. Every mutating operation is idempotent, keyed by a stored idempotency key.
5. All timestamps are server-generated, UTC.
6. State transitions are enforced by an explicit FSM with guards at every layer that can trigger one.
7. No account transacts until identity verification (§2) has passed — no exceptions, no "verify later."
8. No single admin moves money above a configured threshold without a second, distinct approver.
9. **No configuration value that affects money movement, fraud tolerance, provider routing, or identity verification is editable by anyone other than SuperAdmin — and every such change is versioned, reasoned, and audited (§13).**

---

## 1. Core Principle: Orchestration, Not Custody

Unchanged from v3: PayGuard facilitates, Paystack (or whichever active provider) holds and moves the money. No wallet, no internal spendable balance. An audit ledger recording what was instructed and what happened is not custody; a balance a user can transact against without money having actually moved is.

---

## 2. Identity Verification & Onboarding

Unchanged in substance from v3 (NIN + BVN + face-match via Prembly, only phone/email manually entered, cross-match logic, data handling, rate limiting, migration plan — see prior version for full detail). Two additions given this version's new systems:

- **Identity vendor selection now goes through the same provider-abstraction pattern as BaaS (§6.2).** Prembly is primary; a secondary vendor can be configured for resilience.
- **Fail-closed is a hard rule, not a configurable toggle:** if the active identity vendor is unreachable, new registrations pause and queue — they do not fall back to "verification skipped." This cannot be turned off via the configuration system in §13, by design; it is not one of the exposed settings.

---

## 3. Transaction State Machine

Unchanged from v3. One addition: every transaction now carries a `provider_id` recording which BaaS adapter processed it (§6.2) — this is set once at creation and is immutable for the life of the transaction, even if the platform's active/default provider changes afterward.

```
CREATED -> AWAITING_FUNDING -> FUNDED -> IN_PROGRESS -> DELIVERED
DELIVERED -> DISPUTED -> UNDER_REVIEW -> RESOLVED_RELEASE / RESOLVED_REFUND
DELIVERED -> RELEASE_APPROVED
RESOLVED_RELEASE / RELEASE_APPROVED -> PAYOUT_INITIATED -> PAYOUT_SETTLED / PAYOUT_FAILED
RESOLVED_REFUND / cancellation-with-funds -> REFUND_INITIATED -> REFUND_SETTLED / REFUND_FAILED
AWAITING_FUNDING -> CANCELLED
```

---

## 4. Money Flow & Settlement

Unchanged from v3 in mechanics (Transfer Recipient → resolve account → transfer → webhook-confirmed settlement; no wallet; over/underpayment handled explicitly; virtual-account wallet-funding removed). One addition: the settlement call in §4.3 now goes through `IPaymentProviderAdapter.InitiateTransferAsync()` (§6.2) against whichever provider the transaction's `provider_id` points to — never a hardcoded Paystack call.

---

## 5. Ledger

Unchanged from v3 — append-only, double-entry, never read back as a spendable balance. Reconciliation now runs **per provider**, then aggregates, since money may be sitting across more than one BaaS account if multi-provider is active.

---

## 6. Payment Provider Integration — Multi-Provider Architecture

### 6.1 Reference Adapter: Paystack

The existing integration (signature verification, Redis-based webhook idempotency, Resolve Account Number → Transfer Recipient → Transfer → webhook-confirmed settlement) is correct and stays exactly as built — it just becomes the first implementation of the interface in §6.2 rather than a hardcoded dependency scattered across `EscrowService`, `PaymentService`, and the webhook controller.

### 6.2 Provider Abstraction

**Why this matters beyond redundancy:** a single-provider platform has a single point of failure for every payment on the platform — an outage, a policy change, a rate hike, or a dispute with one BaaS provider becomes an outage of your entire business. An abstraction layer turns "Paystack is down" into "route around it," not "nothing works."

```csharp
public interface IPaymentProviderAdapter
{
    string ProviderName { get; }
    ProviderCapabilities Capabilities { get; }  // SupportsTransfer, SupportsRefundApi, SupportsVirtualAccounts, etc.

    Task<InitializeResult> InitializePaymentAsync(PaymentRequest request);
    Task<VerifyResult> VerifyPaymentAsync(string reference);
    Task<ResolveAccountResult> ResolveAccountAsync(string accountNumber, string bankCode);
    Task<RecipientResult> CreateTransferRecipientAsync(PayoutAccount account);
    Task<TransferResult> InitiateTransferAsync(TransferRequest request);   // idempotency key required
    Task<TransferStatusResult> VerifyTransferAsync(string transferReference);
    Task<WebhookResult> HandleWebhookAsync(string rawBody, string signatureHeader);
}
```

- Each concrete provider (`PaystackAdapter`, and later e.g. `FlutterwaveAdapter`) implements this once; `EscrowService`/`PaymentService` call the interface, never a specific provider's SDK directly.
- **Per-provider webhook endpoints** (`/payments/webhook/paystack`, `/payments/webhook/flutterwave`, etc.) — never a shared generic handler, since signature schemes differ between providers.
- **Per-provider secrets**, each independently stored/encrypted (§13), independently rotatable.
- **Per-provider idempotency namespace** — prefix keys with the provider name so two providers can't collide on the same reference.
- **A transaction's `provider_id` is immutable once set.** Failover and routing changes affect only new transactions; an in-flight transaction never silently moves to a different provider mid-lifecycle.

### 6.3 Routing Modes (configurable, see §13.4)

| Mode | Behavior |
|---|---|
| **Single-Active** | One provider processes all new transactions. Simplest, default. |
| **Manual Failover** | SuperAdmin manually flips the active provider (e.g. during a known outage); no automatic behavior. |
| **Automatic Failover** | Health checks (consecutive failures, error rate over a rolling window, timeout rate) trigger automatic route-around to the next-priority enabled provider for **new** transactions only. |
| **User Choice** | Buyer selects a provider at checkout from the enabled list. |

- Health status per provider is computed, read-only, and feeds both the automatic-failover decision and a SuperAdmin dashboard — it is not itself a configuration value someone sets by hand.
- A capability check must precede routing: never route a transfer/payout to a provider whose `Capabilities.SupportsTransfer` is false just because it happens to be highest-priority for payments-in.

### 6.4 Reconciliation

Runs independently per provider (each has its own account/balance to reconcile against), then rolls up into the aggregate view used in §5.

---

## 7. Dispute Handling

Unchanged from v3 — evidence-window sub-state machine, distributed lock + optimistic concurrency needed on `Resolve()`/`Dismiss()`/`Escalate()` (still an open gap from the as-built audit).

---

## 8. Concurrency & Locking

Unchanged table from v3, plus one addition:

| Scenario | Fix |
|---|---|
| **Two SuperAdmins editing the same config key simultaneously** | Optimistic concurrency (version column) on `system_configurations`, same pattern as disputes — reject the second write with an explicit conflict rather than last-write-wins on something that might control fee rates or provider routing |

---

## 9. Authorization, Maker-Checker & Role Separation

### 9.1 Fix Required Before §13 Means Anything

The as-built audit found `Admin` currently holds identical permissions to `SuperAdmin`. That has to change specifically for configuration: introduce `Permissions.SystemConfig.*` (per category/tier, §13.2) granted **only** to `SuperAdmin`. No other role — including `Admin` — inherits it under any circumstance. This is a prerequisite ticket, not a nice-to-have; building §13 on top of the current permission model would mean "SuperAdmin-only" is fiction.

### 9.2 Maker-Checker (unchanged principle, now also covers configuration)

- Fund release/refund above threshold: unchanged from v3.
- **Tier 2/3 configuration changes (§13.2) require a second, distinct SuperAdmin approval before taking effect** — same "different admin" DB-level enforcement as fund release.
- **Circular-risk guard:** changing the maker-checker threshold itself is always Tier 3. A single SuperAdmin must never be able to lower the threshold to zero and then immediately act alone.

---

## 10. Fraud & Risk Engine

Unchanged from v3 (existing signal weights, the hardcoded-new-user-flag bug fix, new NIN/BVN cross-match-borderline and repeated-failed-verification signals). All weights and thresholds are now Tier 2 configuration items (§13.3) rather than compiled constants.

---

## 11. Security Hardening

Unchanged from v3 (PII field-level encryption, KYC/identity server-side enforcement, rate limiting, anti-enumeration on verification failures, admin host restriction, VPN detection). Rate-limit policies are now Tier 1/2 configuration items (§13.3) instead of values baked into `Program.cs`.

> **Implementation note (2026-11-12):** NIN is no longer field-level encrypted or stored. `AspNetUsers.NinHash` holds a deterministic HMAC-SHA256 of the normalized NIN, keyed by `NIN_HMAC_SECRET` and unique for duplicate checks. BVN is retained only as a verification result/reference; bank account data remains field-level encrypted via `PiiEncryptionService`.

---

## 12. Regulatory Notes

Unchanged from v3 — informational, confirm with counsel: no-custody positioning strengthens the CBN argument; NIN/BVN handling needs NIMC/NDPA-specific confirmation with Prembly's data processing agreement.

---

## 13. SuperAdmin Configuration System

This is the control surface for the entire platform's operational behavior. Treat it with the same rigor as fund movement — because much of what it controls, directly or indirectly, is fund movement.

### 13.1 Access Control

- New permission namespace `Permissions.SystemConfig.View` / `Permissions.SystemConfig.Edit`, per category (see tiers below), granted exclusively to `SuperAdmin`.
- Enforced at both API and UI layer — the configuration menu/routes should not exist for any other role, and the API must independently reject with 403 even if a UI bug somehow exposed a link.
- Every configuration endpoint requires a fresh step-up authentication (reuse the existing `[RequireStepUp]` OTP pattern) — the same friction as releasing funds, because misconfiguration here can move funds indirectly (changing the active BaaS provider, changing a fee, disabling fraud checks).
- Consider a shorter session timeout specifically while inside the configuration area (e.g. re-authenticate every 15 minutes of active editing).

### 13.2 Governance Model

- **Versioned, append-only history** for every key: old value (masked if secret), new value (masked if secret), changed_by, changed_at, mandatory reason text, approval status/approver.
- **Tiers, all SuperAdmin-only, differing only in change friction:**

| Tier | Friction | Examples |
|---|---|---|
| **1 — Standard** | Single SuperAdmin, immediate | Notification channel toggles, dispute category list, cosmetic/UX settings |
| **2 — Sensitive** | Maker-checker: second distinct SuperAdmin must approve | Fee %, inspection/dispute windows, fraud engine weights, identity confidence thresholds, rate-limit policies, maker-checker threshold value itself (always Tier 3, see below) |
| **3 — Critical** | Maker-checker + separate WORM audit log | BaaS provider credentials, enabled/disabled state, active routing mode; identity-vendor credentials/switching; global kill switches; the maker-checker threshold itself |

- **Validation layer:** every key has a declared type, allowed range/enum, and cross-field dependency rules (e.g. `INSPECTION_WINDOW_MIN_HOURS ≤ INSPECTION_WINDOW_MAX_HOURS`; fee percentages bounded to a sane range; a threshold can't be set to a value that makes another rule unsatisfiable). Reject invalid input with a specific error at the API layer.
- **Secrets never round-trip in plaintext.** Read endpoints return a masked value (e.g. last 4 characters) only; changing a secret means overwriting, never viewing-then-editing.
- **Propagation:** config changes publish an invalidation event (Redis pub/sub) so every running instance picks up the new value without a restart. Tier 3 changes (especially provider switch or a kill switch) should propagate near-instantly; Tier 1 can tolerate a short cache TTL.
- **Rollback:** any prior version can be reactivated in one action, itself subject to that key's tier approval flow — reverting a mistake shouldn't be harder than making it.
- **Kill switches are the deliberate exception to maker-checker friction** (§13.6) — incident response speed matters more than pre-approval there; the control is satisfied by mandatory reasoning, immediate broadcast to all SuperAdmins, and easy rollback rather than a blocking second approval.

### 13.3 Full Configuration Registry

**Money & Fees**
| Key | Tier | Notes |
|---|---|---|
| `BUYER_FEE_BPS` | 2 | Basis points, currently hardcoded at 100 |
| `SELLER_FEE_BPS` | 2 | Same |
| `MIN_TRANSACTION_AMOUNT_KOBO` | 2 | |
| `MAX_TRANSACTION_AMOUNT_KOBO` | 2 | |
| `REFUND_POLICY_MATRIX` | 2 | Fault-based refund rules (seller-fault/buyer-remorse/fraud) as structured config, not scattered code |

**Timing Windows**
| Key | Tier | Notes |
|---|---|---|
| `PAYMENT_WINDOW_MINUTES` | 1 | |
| `INSPECTION_WINDOW_MIN_HOURS` / `_MAX_HOURS` | 2 | Global bounds |
| `INSPECTION_WINDOW_BY_CATEGORY` | 1 | Per-category override map (electronics/fashion/vehicles/machinery, etc.) |
| `AUTO_RELEASE_DAYS` | 2 | Currently hardcoded at 14 |
| `DISPUTE_EVIDENCE_WINDOW_HOURS` | 2 | Per side |
| `DISPUTE_AUTO_ESCALATION_DAYS` | 2 | Currently hardcoded at 7 |
| `APPEAL_WINDOW_HOURS` / `APPEAL_ELIGIBLE_MIN_KOBO` | 2 | |
| `PAYMENT_LINK_DEFAULT_EXPIRY_DAYS` | 1 | |
| `PENDING_PAYMENT_REMINDER_INTERVAL_HOURS` | 1 | |

**BaaS / Payment Providers**
| Key | Tier | Notes |
|---|---|---|
| Per-provider: enabled, priority, credentials (masked), environment | 3 | See §13.4 |
| Routing mode (single/manual/auto/user-choice) | 3 | |
| Auto-failover error-rate/timeout thresholds | 3 | |
| Webhook idempotency TTL | 1 | Currently hardcoded at 24h |
| Outbound retry/backoff policy | 2 | |

**Identity Verification**
| Key | Tier | Notes |
|---|---|---|
| Active/secondary identity vendor selection | 3 | |
| Face-match confidence threshold | 2 | |
| Name cross-match similarity threshold | 2 | |
| DOB-mismatch handling (auto-review vs. block) | 2 | |
| `NIN_BVN_MAX_ATTEMPTS_PER_24H` | 2 | Rate limit |
| `REGISTRATION_EXPIRY_DAYS` | 1 | |
| **Fail-closed-on-vendor-outage** | — | **Not configurable — hard rule, §2 and §13.5** |

**Fraud & Risk**
| Key | Tier | Notes |
|---|---|---|
| All scoring weights (amount thresholds, new-user points, velocity, deviation-from-average) | 2 | |
| Classification band cutoffs (Low/Medium/High/Critical) | 2 | |
| Trust-score formula weights | 2 | |
| VPN detection: enabled, severity mode, fail-open/fail-closed on quota exhaustion | 2 | Currently unspecified in as-built system — must be decided explicitly, not left implicit |

**Security & Access**
| Key | Tier | Notes |
|---|---|---|
| JWT expiry, refresh token lifetime | 2 | |
| Step-up-required action list | 2 | Which actions trigger step-up |
| Failed-login lockout threshold/window | 2 | Currently hardcoded (5/15min) |
| Device-binding requirement | 2 | Currently hardcoded "required" |
| Admin network allowlist (CIDR ranges) | 3 | |
| Rate-limit policies (per endpoint) | 2 | Currently hardcoded in `Program.cs` for both APIs |
| `MAKER_CHECKER_THRESHOLD_KOBO` | **3, always** | Circular-risk guard, §9.2 |
| Password policy (length/complexity/expiry) | 2 | |

**Notifications**
| Key | Tier | Notes |
|---|---|---|
| Per-channel enable/disable (SMS/email/push/in-app), global and per-event-type | 1 | |
| Digest frequency | 1 | |

**Feature Flags / Kill Switches** — see §13.6, all Tier 3 but with the stated friction exception.

### 13.4 Multi-BaaS Provider Configuration

- Per-provider record: name, adapter type, environment (see note below), enabled, priority, capabilities, health status (computed/read-only), secrets (masked).
- Routing mode selector (§6.3), Tier 3.
- If **User Choice**: which providers are surfaced to buyers at checkout, and display order/labeling — Tier 2 (cosmetic/ordering doesn't carry the same weight as enabling a provider in the first place).
- If **Automatic Failover**: failure-rate/timeout thresholds and rolling-window size — Tier 3, since this changes where real money flows without a human in the loop at the moment it happens.
- **Explicit exclusion:** test/live environment is **not** exposed here as a runtime toggle. It's an infrastructure/deployment-level setting — a separate deployment with separate secrets. A flippable "environment" switch in a production SuperAdmin panel is a landmine (a fat-fingered switch could silently break live payments or process something inconsistently); keep environment selection out of this system entirely and handle it at the deploy/infra layer.

### 13.5 Identity Vendor Configuration

Same abstraction pattern as §6.2, applied to identity vendors (Prembly primary, optional secondary). Confidence/similarity thresholds are Tier 2. **Fail-closed on vendor outage is not a configuration option** — see §2 and the registry note above. This is the one place in the entire configuration system where SuperAdmin deliberately does not get a toggle, because the toggle that would exist ("verification not required") directly undoes the platform's core trust proposition.

### 13.6 Kill Switches

- Halt new registrations
- Halt new transaction creation
- Halt all payouts/refunds (freezes settlement initiation; does not affect transfers already in flight awaiting webhook confirmation — those resolve naturally rather than being left in an ambiguous state)
- Disable a specific BaaS provider
- Disable a specific identity vendor
- Global maintenance mode

As noted in §13.2: a single SuperAdmin can flip a kill switch alone, with a mandatory reason and an immediate broadcast alert to every other SuperAdmin and to compliance — incident response speed outweighs pre-approval friction here, but visibility and rollback ease make up for skipping the second-approver step.

---

## 14. Data Model (updated)

```
-- Configuration governance — NEW
system_configurations (
  key PK, value_encrypted_if_secret, value_type, tier enum(1,2,3),
  version, is_secret bool
)
system_configuration_history (
  id, key, old_value_masked, new_value_masked, changed_by,
  changed_at, reason, approval_status, approved_by, approved_at
)

-- Multi-provider — NEW
payment_providers (
  id, name, adapter_type, environment, enabled, priority,
  capabilities jsonb, health_status, secrets_encrypted, updated_at
)
identity_verification_vendors (
  id, name, enabled, priority, secrets_encrypted, updated_at
)

-- Transactions — add provider linkage
transactions (..., provider_id FK -> payment_providers, ...)

-- Identity/onboarding, payout accounts, transfers, ledger — unchanged from v3
```

## 15. API Surface (updated)

**New, all SuperAdmin-only + step-up required:**
| Method | Path | Purpose |
|---|---|---|
| GET | /admin/config | List all keys (secrets masked), filterable by tier/category |
| GET | /admin/config/{key}/history | Version history for a key |
| PUT | /admin/config/{key} | Propose a change (Tier 1: applies immediately; Tier 2/3: creates a pending approval) |
| POST | /admin/config/{key}/approve | Second-SuperAdmin approval for a pending Tier 2/3 change |
| POST | /admin/config/{key}/rollback | Revert to a prior version (same tier flow) |
| GET | /admin/providers | List BaaS providers + health status |
| PUT | /admin/providers/{id} | Update a provider record (Tier 3) |
| PUT | /admin/providers/routing-mode | Change routing mode (Tier 3) |
| POST | /admin/kill-switch/{name} | Activate/deactivate a kill switch (Tier 3, single-approver, mandatory reason) |

All other API surface unchanged from v3.

## 16. Background Jobs

Unchanged from v3, plus: a **config-cache-invalidation watchdog** that alerts if any instance fails to acknowledge a propagated Tier 2/3 config change within an expected window (catching the specific failure mode of one node silently running on stale, more-permissive settings).

## 17. Migration Plan (Wallet Removal)

Unchanged from v3 — freeze new wallet credits, build real Transfer-based settlement first, sweep existing balances to verified payout accounts, confirm zero, only then remove wallet code. Do not skip this sequencing.

## 18. Test Matrix (updated)

Carried forward from v3, plus:
- Non-SuperAdmin role hitting any `/admin/config/*` or `/admin/providers/*` endpoint gets 403 — test every other role explicitly, not just a sample.
- A Tier 2/3 config change is not applied until a second, distinct SuperAdmin approves.
- Setting `MAKER_CHECKER_THRESHOLD_KOBO` is itself Tier 3 and requires dual approval.
- Config read endpoints never return a secret in plaintext, under any role or query parameter.
- A config change published via invalidation event is observably in effect on a second app instance within the expected propagation window.
- Automatic-failover: simulate the primary provider failing health checks; new transactions route to the secondary; an existing in-flight transaction's `provider_id` does not change.
- Kill switch "halt all payouts" blocks new transfer initiation immediately but does not orphan an already-initiated transfer awaiting webhook confirmation.
- Identity vendor outage simulation results in registrations pausing, never silently bypassing verification.

## 19. Prioritized Execution Plan (updated)

1. **P0 — Wallet decommission sequencing (§17).**
2. **P0 — Identity verification build (§2).**
3. **P0 — Settlement mechanism (§4).**
4. **P0 — Fix the `Admin` = `SuperAdmin` permission equivalence** before building any part of §13 — otherwise "SuperAdmin-only" is fiction from day one.
5. **P1 — Maker-checker (§9)**, now covering both fund release and Tier 2/3 configuration changes.
6. **P1 — Payout account + name cross-match (§4.1 equivalent from v3).**
7. **P1 — SuperAdmin Configuration System core (§13.1–13.2):** governance model, versioning, validation layer, propagation — build this before wiring the multi-BaaS routing logic to it.
8. **P1 — Multi-BaaS provider abstraction (§6.2):** adapter interface, refactor the existing Paystack integration into the first adapter, provider registry, routing modes.
9. **P1 — Ledger, dispute concurrency fix, fraud engine new-user-signal fix, PII field-level encryption** (unchanged from v3; NIN now uses keyed HMAC-SHA256 per the 2026-11-12 implementation note above).
10. **P2 — Everything else:** full config registry UI, kill-switch dashboard, pagination/scale fixes, raw-SQL-to-migration cleanup, ImmuDB verification, VPN fail-open/closed decision, complete test coverage per §18.

Once P0 and the wallet migration are complete, regenerate the as-built documentation and run this review again to confirm the fixes landed as intended.
