# Nigerian Escrow Orchestration Platform — Hardened Implementation Spec

**Purpose of this document:** the original design is directionally correct (escrow *orchestration*, not custody — BaaS holds funds, your platform holds workflow). This version closes the gaps that matter when an AI coding agent is the one writing the code: every state machine is exhaustive, every money field has a type, every race condition has a named lock, and every "maybe X days" has a hard default.

Treat every numbered rule below as something the agent should implement literally, not interpret.

---

## 0. Non-Negotiables (apply everywhere, no exceptions)

1. **Money is `bigint` kobo, never float/decimal-with-rounding-ambiguity.** ₦100,000 = `10000000` kobo. No arithmetic on money happens in floating point anywhere in the codebase, including the frontend display layer (format at the edge only).
2. **The ledger is append-only.** No `UPDATE` or `DELETE` on ledger rows, ever. Corrections are new offsetting entries, never edits.
3. **Every mutating operation is idempotent**, keyed by a client- or agent-supplied idempotency key stored with a unique constraint. Retried requests return the original result, not a second effect.
4. **All timestamps are server-generated, stored in UTC.** Client-submitted timestamps are never trusted for anything that affects money or deadlines (inspection windows, dispute clocks). Convert to WAT only for display.
5. **State transitions are enforced by an explicit finite state machine with a guard function**, not by scattered `if` checks across services. An illegal transition throws, it does not silently no-op.
6. **No single role can both approve and execute a fund movement above a threshold.** See §6.

---

## 1. Transaction State Machine

Original doc implied a flow; it didn't define it as a machine, which means an agent will invent transition rules per-endpoint and they'll drift apart. Define it once, centrally, and have every service consult it.

```
States:
  CREATED
  AWAITING_PAYMENT
  ESCROW_HELD
  SHIPPED
  IN_INSPECTION
  DISPUTED
  RESOLVED_RELEASE
  RESOLVED_REFUND
  RESOLVED_PARTIAL
  SETTLED
  CANCELLED
  EXPIRED

Allowed transitions (from -> to : trigger : guard):
  CREATED -> AWAITING_PAYMENT        : buyer_initiates_payment
  AWAITING_PAYMENT -> ESCROW_HELD     : baas_webhook_payment_confirmed : signature_valid AND amount_matches_expected
  AWAITING_PAYMENT -> EXPIRED         : payment_window_elapsed (default 30 min)
  ESCROW_HELD -> SHIPPED              : seller_marks_shipped : tracking_reference_provided
  ESCROW_HELD -> CANCELLED            : mutual_agreement_before_shipment
  SHIPPED -> IN_INSPECTION            : delivery_confirmed (courier webhook OR buyer_confirms_receipt)
  IN_INSPECTION -> RESOLVED_RELEASE   : inspection_window_elapsed_no_dispute
  IN_INSPECTION -> RESOLVED_RELEASE   : buyer_approves_early
  IN_INSPECTION -> DISPUTED           : buyer_opens_dispute : within_inspection_window
  DISPUTED -> RESOLVED_RELEASE        : dispute_resolved_seller_favor
  DISPUTED -> RESOLVED_REFUND         : dispute_resolved_buyer_favor
  DISPUTED -> RESOLVED_PARTIAL        : dispute_resolved_split
  RESOLVED_* -> SETTLED               : ledger_entries_posted AND baas_payout_confirmed
```

**Hardening rules the agent must implement:**
- `DISPUTED` is a terminal-blocking state for the automatic release job — the cron/scheduler that fires `IN_INSPECTION -> RESOLVED_RELEASE` on timeout **must** re-check current state inside the same transaction/lock immediately before acting, not rely on a state read from minutes earlier (see §5, race #1).
- Once a transaction reaches `SETTLED`, it is immutable. Any further correction is a **new** transaction (a clawback/adjustment record), never a reopen.
- `EXPIRED` and `CANCELLED` must both trigger a ledger check confirming zero net fund movement occurred — if the BaaS shows a payment landed after expiry, that's an exception case routed to manual reconciliation, not silently absorbed.

---

## 2. Dispute Sub-State Machine

The original doc treats disputes as a single blob ("buyer submits evidence, seller responds, platform decides"). That's three unstated states. Make them explicit:

```
DISPUTE_OPENED -> EVIDENCE_WINDOW_BUYER (48h default)
EVIDENCE_WINDOW_BUYER -> EVIDENCE_WINDOW_SELLER (48h default, starts on buyer submit OR buyer window expiry)
EVIDENCE_WINDOW_SELLER -> UNDER_REVIEW (starts on seller submit OR seller window expiry)
UNDER_REVIEW -> DECIDED (manual reviewer action, or auto-decision if one party fails to respond at all)
DECIDED -> APPEAL_WINDOW (24h default, high-value only e.g. > ₦500,000)
APPEAL_WINDOW -> CLOSED
```

**Rules:**
- If buyer fails to submit evidence within their window, the dispute auto-resolves in the seller's favor (`RESOLVED_RELEASE`) — this must be an explicit rule, not a default that falls through.
- If seller fails to respond, do **not** auto-resolve in buyer's favor by default for high-value transactions — route to manual review instead, since a non-responsive seller could also mean a compromised account. Threshold configurable.
- Every evidence submission is stored as an immutable file reference (hash + storage URL) with uploader ID and timestamp — never allow evidence replacement, only additional submissions.

---

## 3. Ledger — Double-Entry, Not Just "Records"

The original doc's ledger example is single-entry (one row per event). That won't reconcile. Every money movement must be double-entry: debits equal credits, always, enforced at the database or application-transaction level.

```
ledger_entries
  id                 uuid PK
  transaction_id     uuid FK
  entry_group_id     uuid        -- groups the debit+credit pair from one event
  account            enum(BUYER_CLEARING, ESCROW_HOLD, SELLER_PAYABLE, PLATFORM_REVENUE, PLATFORM_FEE_WAIVED)
  direction          enum(DEBIT, CREDIT)
  amount_kobo        bigint      -- always positive; direction carries sign meaning
  created_at         timestamptz -- server time, immutable
  idempotency_key    text UNIQUE
```

**Invariant the agent must assert in code, not just assume:** for every `entry_group_id`, `SUM(amount_kobo WHERE direction=DEBIT) = SUM(amount_kobo WHERE direction=CREDIT)`. Reject the write transaction if this fails — do not post partial entry groups.

**Reconciliation job (daily minimum):** sum platform-side ESCROW_HOLD balance vs. the BaaS's actual account balance for the same period. Any mismatch above a small tolerance (e.g. ₦1) pages a human. This is what catches silently-lost webhooks — don't skip it because "webhooks are reliable enough."

---

## 4. BaaS Integration Hardening

This section is almost entirely missing from the original doc, and it's where real money gets lost or duplicated.

- **Webhook signature verification is mandatory** on every inbound BaaS callback (HMAC or provider-specific scheme). Reject unsigned or badly-signed payloads with a 401, log, and alert — do not process "just this once."
- **Replay protection:** every webhook carries a timestamp + nonce/event ID; store processed event IDs and reject duplicates idempotently (return 200, do nothing) rather than erroring — providers retry on non-2xx.
- **Out-of-order delivery:** a "payment confirmed" webhook can arrive after a "payment failed" one for the same reference if the provider retries. Guard state transitions by event timestamp, not arrival order, and make the FSM reject impossible transitions (§1) rather than trusting whatever arrives last.
- **Every outbound instruction to the BaaS (release, refund) carries an idempotency key** = your internal `transaction_id` + `entry_group_id`. If the BaaS call times out, retry with the *same* key — never generate a new one on retry, or you risk a duplicate payout.
- **Outage handling:** if the BaaS is unreachable, queue the instruction (durable queue, not in-memory), exponential backoff, and surface a manual-intervention flag after N failed attempts. Never mark a transaction `SETTLED` before the BaaS confirms — "we submitted the payout" and "the payout happened" are different states; add `PAYOUT_SUBMITTED` as an intermediate if your BaaS confirms asynchronously.

---

## 5. Concurrency & Race Conditions (unaddressed in the original doc)

Enumerate the actual races and name the fix — an agent will not discover these on its own.

| Race | Scenario | Fix |
|---|---|---|
| #1 | Auto-release cron fires at the exact moment buyer opens a dispute | Row-level lock (`SELECT ... FOR UPDATE`) on the transaction row inside both the cron job and the dispute-open endpoint; whichever acquires the lock first wins, the other re-reads state and aborts if no longer eligible |
| #2 | Buyer double-clicks "pay" / two payment webhooks for the same transaction | Idempotency key = transaction_id on the payment-confirm handler; second call is a no-op returning the original result |
| #3 | Two admins simultaneously resolve the same dispute differently | Optimistic concurrency: `disputes.version` column, `UPDATE ... WHERE version = X`, reject with conflict error on mismatch, force reviewer to reload |
| #4 | Seller changes payout bank account after dispute is already `UNDER_REVIEW` but before settlement | Freeze bank-account changes for any user with a transaction in a non-terminal state; require re-verification (micro-deposit or BaaS re-KYC) before unfreezing |
| #5 | Refund and release both triggered for the same transaction due to a bug or manual error | Unique constraint on `(transaction_id)` in a `settlements` table — only one settlement row can ever exist per transaction, DB-enforced, not just application-checked |

---

## 6. Authorization & Separation of Duties

Original doc doesn't assign roles at all — "the platform decides" is not an access-control model.

- **Roles:** `BUYER`, `SELLER`, `SUPPORT_REVIEWER`, `SENIOR_REVIEWER`, `SYSTEM`.
- A dispute cannot be decided by the buyer, the seller, or anyone flagged as related to either account (shared device/IP history, per §7).
- **Maker-checker above a threshold:** any manual release/refund above a configurable amount (e.g. ₦2,000,000) requires a `SUPPORT_REVIEWER` to propose and a different `SENIOR_REVIEWER` to approve before the BaaS instruction fires. The proposer and approver must be different `user_id`s — enforce this in code, not policy.
- All admin actions on a transaction are themselves ledger-adjacent audit events: who, what, when, from what IP, with what justification note — stored append-only, same as §3.

---

## 7. Fraud & Risk Engine — Concrete Rules, Not "Assign Risk Scores"

Give the agent thresholds to implement, marked configurable:

| Signal | Rule | Default threshold |
|---|---|---|
| BVN reuse | Same BVN linked to > N distinct user accounts | N = 2 (2nd triggers manual KYC review, not auto-block) |
| Device fingerprint reuse | Same device hash creates > N buyer accounts in 24h | N = 3 |
| IP-based dispute clustering | Same IP subnet /24 opens > N disputes in 7 days | N = 5 |
| New seller, high-value first listing | Seller account age < 14 days AND listing price > ₦500,000 | require manual approval before listing goes live |
| Refund rate | Buyer's disputes-resolved-in-their-favor / total transactions > threshold | > 40% over last 10 transactions → flag for review |
| Bank account churn | Payout account changed > N times in 30 days | N = 2 → freeze payouts pending re-verification |

Each rule produces a numeric weight; sum crosses a low/medium/high band that maps to: `auto-approve`, `flag-for-review`, `hold-for-manual-release`. Store the score and the contributing signals with every transaction for audit — "black box risk score" is not acceptable for a financial dispute record.

---

## 8. Security Hardening

- **Sensitive identity data is protected at rest.** NIN is never stored: PayGuard persists only a deterministic HMAC-SHA256 (`AspNetUsers.NinHash`, unique, keyed by `NIN_HMAC_SECRET`). Bank account numbers are field-level encrypted at rest using envelope encryption with a KMS-managed key; BVN is retained only as a verification result/reference. Rotate keys and never log these fields (including in error traces/APM).
- **Secrets (BaaS API keys, HMAC secrets) live in a secrets manager**, never in source, config files committed to git, or environment files checked into the repo.
- **Rate limiting** on all public endpoints, especially KYC submission, login, and dispute-evidence upload (abuse vector for spam/DoS).
- **KYC gate is a hard block**, not a soft warning — no listing can go live and no buyer can pay until BVN/NIN verification returns a pass from the BaaS, enforced server-side on every relevant write, not just at UI level.
- **Audit log is WORM** (write-once) — use an append-only table with no `UPDATE`/`DELETE` grants at the DB-user level for the audit schema, not just application discipline.

---

## 9. Regulatory Notes (informational, not legal advice — confirm with counsel/compliance before launch)

- Since your platform never takes custody of funds, CBN licensing exposure sits primarily with the BaaS partner — but confirm this explicitly in your BaaS agreement; regulators look at economic substance, not just labels, so if your platform can independently move funds without BaaS sign-off at any point, that assumption breaks.
- BVN/NIN and financial data handling falls under the Nigeria Data Protection Act — you'll need a documented data protection policy, breach notification process, and likely a registered Data Protection Officer above certain processing volumes. This is worth a direct conversation with a compliance advisor before go-live, not something to infer from this spec.

---

## 10. Configurable Constants (defaults — all must be config, not hardcoded literals)

```
PAYMENT_WINDOW_MINUTES        = 30
INSPECTION_WINDOW_MIN_HOURS   = 48   -- category override table still applies
INSPECTION_WINDOW_MAX_HOURS   = 168  -- 7 days
DISPUTE_EVIDENCE_WINDOW_HOURS = 48   -- per side
APPEAL_WINDOW_HOURS           = 24
APPEAL_ELIGIBLE_MIN_KOBO      = 50000000   -- ₦500,000
MAKER_CHECKER_THRESHOLD_KOBO  = 200000000  -- ₦2,000,000
BUYER_FEE_BPS                 = 100  -- 1%
SELLER_FEE_BPS                = 100  -- 1%
```

---

## 11. Minimum Data Model

```
users (id, role, kyc_status, bvn_encrypted, device_fingerprint, created_at)
listings (id, seller_id, category, price_kobo, inspection_hours, status)
transactions (id, buyer_id, seller_id, listing_id, state, amount_kobo, buyer_fee_kobo, created_at, version)
ledger_entries (id, transaction_id, entry_group_id, account, direction, amount_kobo, idempotency_key, created_at)
settlements (transaction_id UNIQUE, settled_at, baas_reference)
disputes (id, transaction_id, state, opened_by, opened_at, decided_by, decided_at, version)
dispute_evidence (id, dispute_id, submitted_by, file_hash, file_url, submitted_at)
webhook_events (id, provider_event_id UNIQUE, received_at, processed_at, payload_hash)
risk_scores (id, transaction_id, signals jsonb, score, band, computed_at)
audit_log (id, actor_id, action, target_type, target_id, ip, metadata, created_at)  -- append-only, WORM
```

---

## 12. Edge-Case Test Matrix (give this to the agent as acceptance criteria)

- Payment webhook arrives twice → exactly one `ESCROW_HELD` transition, no duplicate ledger entries.
- Dispute opened at T-1 second before auto-release cron fires → dispute wins, release does not fire.
- Seller changes bank account while transaction is `IN_INSPECTION` → change is rejected/queued until transaction reaches terminal state.
- BaaS payout call times out but actually succeeded on their end → reconciliation job catches it, does not trigger a second payout.
- Buyer opens dispute, submits no evidence within window → auto-resolves to seller, verified against §2 rule, not a silent timeout.
- Two reviewers try to decide the same dispute within the same second → one succeeds, one gets a version conflict and must reload.
- High-value transaction (> maker-checker threshold) manual release attempted by a single reviewer → rejected, requires second approver.

---

### Summary of what changed vs. the original

The original document is a good product/business-logic narrative. What it lacked for AI-agent implementation: exhaustive state machines (vs. implied flow), double-entry ledger invariants (vs. single-entry log), named concurrency fixes (vs. no race conditions mentioned at all), concrete fraud thresholds (vs. "assign risk scores"), webhook/idempotency hardening (vs. unaddressed), and a maker-checker authorization model (vs. no roles). Those six gaps are exactly where financial systems built by an under-specified agent tend to fail — usually silently, until reconciliation reveals it.
