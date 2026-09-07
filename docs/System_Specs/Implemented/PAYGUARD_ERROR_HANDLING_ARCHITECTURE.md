# PayGuard — Hardened Error Handling Architecture

> **IMPLEMENTATION STATUS (2026-09-04):** Implemented. The `{errorCode, message,
> retryable, correlationId, nextAction}` response contract is produced by
> `ExceptionHandlingMiddleware` on both APIs from the central `ErrorCatalog` (17+
> codes); `CorrelationIdMiddleware` runs on both; `error_events` persists every
> Error/Fatal (Serilog `ErrorEventSink` + `ErrorEventPersistWorker`, mirrored to
> immudb) with an admin UI; message-writing rules are enforced by
> `scripts/lint-error-messages.py` + `ErrorCatalogMessageWritingTests`; the
> degraded-dependencies dashboard (`/dashboard/degraded-dependencies`) + failure-
> injection tests (`DependencyHealthMonitorTests`) exist. No remaining code gaps.

Addendum to `PAYGUARD_UNIFIED_HARDENING_SPEC_v4.md`. Covers one goal end to end: when something goes wrong anywhere in the system, the user (or admin) sees a clear, honest, actionable message, the system lands in a defined and recoverable state, and nothing sensitive leaks in the process.

## 1. Principles

1. **Never show a raw exception, stack trace, SQL error, or third-party provider error code to an end user.** These leak implementation detail (a security concern) and mean nothing to the person reading them (a UX failure) — two separate reasons to always translate.
2. **Every user-facing error pairs a plain description of what happened with a concrete next step.** "Something went wrong" alone is not an acceptable terminal message anywhere in the product — it's acceptable only as a fallback *category*, never the actual text shown.
3. **A failure in one subsystem degrades gracefully, it doesn't cascade.** If the identity vendor is down, registration pauses — it doesn't 500 the whole app. If the IVR call fails, delivery confirmation falls back to a manual path — it doesn't strand the transaction.
4. **Every error surfaced to a user carries a correlation ID** they can hand to support, so "it's broken" becomes "here's exactly which request failed and when."
5. **Retryable and non-retryable failures are visibly different to the user.** Telling someone to "try again" when retrying will just fail identically (or worse, double-process something) is worse than not saying it.

## 2. Error Taxonomy & Response Contract

| Category | Example | Retryable? | User sees |
|---|---|---|---|
| Validation | Malformed input, checksum-invalid public ID | No (fix input) | Specific field-level message |
| Business rule / state violation | Trying to release an already-`FUNDED` transaction twice | No | Plain explanation of current state + what's needed |
| External dependency down | Paystack, Prembly, IVR telephony, courier API unreachable | Sometimes | Explicit "temporarily unavailable" + what happens next, per §3 |
| Infrastructure/transient | DB timeout, Redis unavailable | Usually | Generic transient message, safe-to-retry guidance |
| Auth/security | Session mismatch (buyer-lock), permission denied | No | Explicit, non-revealing rejection (§ per buyer-lock spec: no enumeration hints) |
| Unexpected/unclassified | Anything not caught by the above | Unknown | Generic fallback message + correlation ID + "contact support" |

**Standard error response shape** (API-level, consumed identically by web, mobile, and admin):

```
{
  "errorCode": "PAYOUT_PROVIDER_UNAVAILABLE",
  "message": "We couldn't reach our payment partner just now. Your release request has been saved and will complete automatically — you don't need to do anything.",
  "retryable": true,
  "correlationId": "a1b2c3d4-...",
  "nextAction": "NONE" | "RETRY" | "CONTACT_SUPPORT" | "REVIEW_INPUT"
}
```

Internal diagnostic detail (stack trace, provider's raw error payload, SQL state) goes to structured logs keyed by the same `correlationId` — never into this response body. This is the single seam that keeps "helpful to an engineer" and "safe to show a user" from ever being the same string.

## 3. Per-Subsystem Fallback States

This is the part that actually matters — the response contract above is just the envelope; the real design work is deciding what state each subsystem lands in when its dependency fails.

| Subsystem | Failure | Fallback state | User message |
|---|---|---|---|
| Payment initialize (BaaS) | Provider unreachable | Transaction stays `AWAITING_FUNDING`; retry queued | "Payment couldn't be started — please try again in a moment." (retryable) |
| Settlement/transfer (BaaS) | Provider unreachable or `transfer.failed` | `PAYOUT_FAILED` — not silently retried forever, surfaced to manual queue per unified spec §4.3 | "Your release is being processed and may take longer than usual — we'll notify you the moment it completes." (not retryable by user; internal alert fires) |
| Identity verification (Prembly) | Vendor unreachable | Registration pauses at current onboarding step (fail-closed, per unified spec §2, §13.5) — never silently bypassed | "Identity verification is temporarily unavailable. We'll email you the moment it's back — no need to restart." |
| IVR delivery/return confirmation | Call fails to connect or drops | Falls back to a manual support-mediated confirmation path; dispatch/delivery state doesn't silently auto-confirm or auto-fail | "We couldn't complete the automated check-in call. Contact support with your transaction reference and we'll confirm manually." |
| Dispute evidence upload | Storage unavailable | Evidence window clock does **not** advance while upload is failing platform-side (distinguish from the buyer simply not submitting) | "Your upload didn't go through — please try again. Your evidence window has not been affected." |
| Config change (SuperAdmin) | Validation failure | Change rejected outright, nothing partially applied | Specific validation error (e.g. "Inspection window minimum cannot exceed the maximum") |
| Buyer-lock mismatch | Wrong account opens a payment link | Explicit rejection, no partial detail disclosure (per buyer-lock spec §4) | "This transaction is reserved for a different account." |
| Webhook processing failure | Signature invalid, malformed payload, DB write fails | Return failure status to the provider so *their* retry mechanism re-delivers; never silently drop | (No user-facing message — this is an internal/provider-facing failure; see §5 for alerting) |

## 4. Message-Writing Guidelines

- Plain language, no internal terminology ("escrow hold," "webhook," "reconciliation") in anything a non-technical user reads.
- State what happened in one short sentence, then what happens next (automatically) or what the user should do — never one without the other.
- Don't imply blame ("You entered an invalid amount" reads better as "That amount doesn't look right — please check and try again").
- Keep a single central message catalog (error code → user-facing string), not messages composed inline scattered across controllers — this is what makes tone consistent and makes future translation possible without a rewrite.
- Every catalog entry gets a `retryable` flag and a `nextAction` enum (§2) reviewed at the same time the message text is written — the two should never drift out of sync.

## 5. Logging & Observability

- Every error logs: `correlationId`, category (§2), subsystem, sanitized technical detail, and outcome (fallback state entered).
- **PII/secret scrubbing is enforced at the logging layer itself**, not left to individual call sites to remember — reuse the same discipline already established for NIN/BVN and payment-link tokens elsewhere in this spec set. A logging middleware/formatter that redacts known-sensitive field names by default is safer than trusting every developer (or every agent-generated commit) to remember to scrub manually.
- A dashboard (SuperAdmin-visible, per unified spec §13) showing current degraded-subsystem status — which external dependencies are currently in a fallback state — so admins aren't finding out about an outage from a spike in support tickets.

## 6. Data Model

```
error_events (
  id, correlation_id, category, subsystem, error_code,
  sanitized_detail, fallback_state_entered, user_id, created_at
)
```
This is distinct from — and much lighter-weight than — the immutable audit trail (separate addendum). Error events are operational/diagnostic; audit events are compliance/security records of sensitive actions. Don't merge the two tables even though they'll sometimes correlate to the same incident.

## 7. Testing (Failure Injection)

- Simulate each external dependency (BaaS, identity vendor, IVR telephony) being unreachable and assert the system lands in the documented fallback state, not an unhandled exception.
- Simulate a webhook handler throwing mid-processing and assert the provider receives a failure status (triggering their retry), rather than the event being silently marked processed.
- Assert no test in the suite ever asserts against a raw exception message reaching an API response body — grep the response contract in CI, not just review by eye.
- Load-test the error-message catalog for completeness: every `errorCode` your business logic can emit has a corresponding catalog entry — no code path should be able to fall through to "unclassified" for a known, anticipated failure.

## 8. Priority

1. **P0** — Response contract (§2) and fallback states for payment/settlement and identity verification (§3, top two rows) — these are the two subsystems where an unhandled failure has real financial or trust consequences.
2. **P1** — IVR and dispute-evidence fallback states; central message catalog (§4).
3. **P2** — SuperAdmin degraded-status dashboard; full failure-injection test suite.
