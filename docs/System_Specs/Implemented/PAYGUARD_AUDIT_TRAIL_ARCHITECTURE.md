# PayGuard — Hardened Immutable Audit Trail Architecture

> **IMPLEMENTATION STATUS (2026-09-04):** Implemented. Hash chaining
> (`audit_logs.PreviousHash`/`RecordHash`, SHA-256), the immudb write path
> (`ImmuDbAuditService` + `ImmutableAuditOutboxWorker` — verified real, not a stub),
> PII masking, retention + verifiable export (`AuditExportService`), the
> `VerifyAuditChain` endpoint, and the scheduled `AuditChainIntegrityWorker` are all
> in place. Remaining minor deltas: the unified `audit_events` JSONB envelope was
> deliberately not adopted (hash-chained `audit_logs` + immudb is functionally
> equivalent) and role-level INSERT-only for `admin.audit_logs` ships as
> `scripts/admin-audit-append-only.sql` (run at deploy time).

Addendum to `PAYGUARD_UNIFIED_HARDENING_SPEC_v4.md`. This unifies and formalizes something that's been designed piecemeal across earlier sections — the ledger (§5), config change history (§13.2), dispute resolution, buyer-lock reassignment log, and link-access attempts each already needed their own audit record. This document makes that consistent, genuinely immutable, and resolves the one open question from the original system audit: whether the existing ImmuDB integration is real or a stub.

## 1. Principle

An audit trail is only worth anything if it's harder to alter than the thing it's recording. If a database superuser (or a compromised app credential) can quietly `UPDATE` an audit row, you don't have an audit trail — you have a log that looks like one until the day it matters. Every design decision below exists to make tampering either impossible or immediately detectable, including by someone with raw database access.

## 2. What Counts as a Sensitive Action

| Domain | Actions requiring audit |
|---|---|
| Fund movement | Escrow hold, release, refund, settlement success/failure |
| Disputes | Open, evidence submission, resolve, dismiss, escalate, appeal |
| Identity | NIN/BVN verification result, cross-match outcome, manual override of a `CROSS_MATCH_BLOCKED` account |
| Configuration | Every Tier 1/2/3 change (unified spec §13.2), every approval/rejection |
| Access & permissions | Role changes, the Admin/SuperAdmin permission-split rollout itself, break-glass production access (environment-separation addendum §5) |
| Kill switches | Every activation/deactivation, with the mandatory reason text |
| Buyer-lock | Creation, reassignment (buyer-lock addendum §2.3) |
| Payout accounts | Addition, verification result, name cross-match outcome |
| Provider routing | BaaS/identity-vendor enable/disable, routing mode change, automatic-failover trigger |
| Privileged access | Every SuperAdmin/Admin login, every read of a NIN/BVN/biometric record |

If it's in this list, it does not go through a normal mutable table — it goes through the pipeline in §3.

## 3. Unified Audit Event Pipeline

Rather than each domain maintaining its own bespoke audit table with a different shape (which is what's accumulated so far — ledger entries, config history, dispute logs, reassignment logs, link-access attempts, each slightly different), consolidate into one audit pipeline with a common envelope and a domain-specific payload:

```
audit_events (
  id,
  sequence_number      -- monotonic, gapless, per-partition
  event_type           -- e.g. FUND_RELEASE, DISPUTE_RESOLVED, CONFIG_CHANGED, KILL_SWITCH_ACTIVATED
  actor_type           -- USER | ADMIN | SYSTEM | SCHEDULED_JOB
  actor_id,
  target_type,
  target_id,
  payload              -- JSONB, domain-specific detail (masked where sensitive per §5)
  reason               -- free text, required for admin-initiated sensitive actions
  correlation_id,      -- ties back to the request/error-handling trail
  prev_hash,           -- hash of the previous record in this partition
  record_hash,         -- hash of (this record's content + prev_hash)
  created_at           -- server-generated, UTC
)
```

- **Hash chaining**: each record's `record_hash` is computed over its own content plus the previous record's hash. Altering or deleting any historical record breaks every subsequent hash in the chain — detectable by a verification job (§6), even by someone who successfully modified the raw row, because they'd also have to recompute every hash after it, which requires the signing/hash key.
- **Append-only enforcement at the database role level**, not just application logic: the database role the application uses to write audit events has `INSERT` only — no `UPDATE`, no `DELETE` grants, full stop. This is the check that matters even against a compromised application layer, not just a well-behaved one.
- **Domain-specific detail lives in `payload` (JSONB)**, so ledger entries, dispute resolutions, and config changes all still capture their particular fields, but through one pipeline with one immutability guarantee — rather than trusting each of six different tables to have independently gotten append-only enforcement right.

## 4. Storage & the ImmuDB Question

The original system audit flagged that `ImmuDbAuditService` might be a stub — unverified whether it actually writes to immudb or just exists as a placeholder. Resolve this explicitly as part of building this architecture, not separately:

- If immudb is genuinely wired up: it's a reasonable fit here, since it's purpose-built for exactly this (cryptographically verifiable, tamper-evident storage) — confirm the write path is real, confirm reads can produce a verifiable proof, and confirm it's actually in the write path for every event type in §2, not just some.
- If it's a stub: either finish the integration properly, or fall back to the Postgres hash-chain design in §3 with the database-role-level append-only enforcement — either is acceptable, but don't leave a partial, unverified integration in place while describing the system as having a "tamper-proof audit trail" anywhere in documentation or to users/regulators. That gap is exactly the kind of thing that looks fine until the day it's tested.

## 5. Data Sensitivity Within Audit Records

Audit records themselves can't leak what they're protecting:
- Secrets (API keys, tokens) are never stored in a `payload` field — reference by masked value only (last 4 characters), consistent with the config-history masking rule already established.
- NIN/BVN/biometric detail in an identity-verification audit event is protected within the payload: NIN only as the same deterministic HMAC-SHA256 (`NinHash`), BVN/biometric detail field-level encrypted — an audit trail of "we verified this person's NIN" shouldn't itself become a second, less-guarded copy of the NIN.
- Full payment-link tokens are never stored in plaintext in an audit payload — hashed reference only, consistent with the buyer-lock addendum's logging rule.

## 6. Integrity Verification

- A scheduled job walks the hash chain (per partition, since a single global chain across a high-volume table doesn't scale well — partition by day or by event-type) and confirms every `record_hash` still validates against its content and `prev_hash`. Any break triggers an immediate, high-priority security alert — this is not a "check it during the next audit cycle" finding, it's an active-tampering signal.
- This verification job itself writes a result event into the audit trail (or a closely related, equally immutable log) — the verification process needs its own integrity story too, not just the thing it's verifying.

## 7. Access Control

- **Read access** to audit events: SuperAdmin and a dedicated Compliance/Fraud role. Reading a batch of identity-related audit events is itself worth a lighter-weight audit note (who looked at what, when) given how sensitive the underlying content can be.
- **Write access**: exclusively through the application's audit-event pipeline (§3) — no human, including a SuperAdmin, has a UI path to directly edit or delete an audit record. If a correction is genuinely needed (an event was logged with wrong detail), the correction is itself a new event referencing the original, never an edit to the original.

## 8. Retention & Export

- Retention period is a genuine open question for legal/compliance (same flag as biometric data retention in the unified spec §2.6/§12) — don't assume a number, get it confirmed, but build the retention/archival mechanism to be configurable once it is.
- Support exporting a verifiable audit extract for a specific transaction or dispute — every event related to that ID, plus a proof that the hash chain around those events is intact — for regulator requests or dispute resolution documentation. This should be a defined, tested export path, not an ad hoc SQL query someone writes under pressure during an actual dispute or regulatory inquiry.

## 9. Testing

- Attempt a direct `UPDATE`/`DELETE` against an audit record using the application's own database role and assert it's rejected at the database permission level — not just "the ORM doesn't expose a method for this," which proves nothing about a raw SQL path.
- Corrupt a single historical record directly (test environment only, obviously) and confirm the integrity-verification job (§6) detects the break and alerts.
- Confirm every action listed in §2 actually produces an audit event in an integration test — walk the list explicitly rather than spot-checking a sample.
- Confirm no audit payload in the test suite ever contains an unmasked secret, raw NIN/BVN, or a full payment-link token — grep for this in CI the same way the buyer-lock addendum greps logs for tokens.

## 10. Priority

1. **P0** — Append-only enforcement at the database role level (§3) and resolving the ImmuDB stub-or-real question (§4) — these are the two things that determine whether "immutable audit trail" is true or aspirational.
2. **P1** — Consolidation of the existing scattered audit tables into the unified pipeline (§3); data sensitivity masking within payloads (§5); access control (§7).
3. **P2** — Integrity-verification scheduled job (§6); export tooling (§8); full test suite (§9).
