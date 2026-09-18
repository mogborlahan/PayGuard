# Prompt for your coding agent

Paste everything below the line into your agent (Freebuff/OpenCode) against the actual codebase. The goal is a single **as-built** document — not a design doc, not aspirational architecture — that another AI (Claude) will use to audit and harden the real system. Accuracy matters more than polish: if something is stubbed, hardcoded, or half-done, that must show up in the document, not be smoothed over.

---

## PROMPT START

You are documenting a real, already-implemented system (user backend, admin backend, and web app) for an external security/architecture review. Your job is to describe **what actually exists in the code right now** — not what was intended, not what's in old design docs, not what "should" be there. Where something is incomplete, mocked, hardcoded, or a TODO, say so explicitly. A reviewer who cannot tell your description from an aspiration cannot do their job — so flag every gap you find rather than presenting the system as more finished than it is.

Produce a single Markdown document at `docs/architecture/SYSTEM_AS_BUILT.md` with the following sections, in this order. For every section, cite actual file paths (and line numbers or function names where relevant) so the reviewer can jump straight to the code. Include short real code snippets for anything load-bearing (state transitions, money math, webhook handling, auth checks) — don't just describe them in prose.

### 1. Repo & Service Map
- Full repository/folder structure (top 3 levels), one line per major folder explaining what lives there.
- Every deployable service/app (user backend, admin backend, web app, workers/jobs) with its entry point, port, and how it's run (Docker, process manager, etc).
- Actual tech stack and versions in use (framework, ORM, DB, queue, cache) — read from the lockfiles/csproj/package.json, don't guess.

### 2. Data Model — Actual Schema
- Dump the real schema: every table, column, type, nullability, default, and constraint, taken directly from migrations or a schema introspection, not from memory of what was planned.
- Foreign keys and indexes as they actually exist.
- Explicitly flag: any money/amount column that is NOT an integer/bigint type (float, decimal without a documented rounding rule, etc.).
- Explicitly flag: any table that looks like it's meant to be a ledger — is it actually append-only (no UPDATE/DELETE code paths touch it), or can rows be mutated?

### 3. Transaction & Dispute State — As Implemented
- Every distinct state value actually used for a transaction and a dispute (grep enums/constants, don't infer from the DB alone — string statuses scattered in code count too).
- For each state, where in the code a transition into/out of it happens (file + function).
- Is there a single central place that enforces "state X can only go to state Y", or are transitions scattered across multiple endpoints/handlers with their own separate checks? Say which, explicitly.
- Any state or transition that exists in code but was never in the original design — call it out as a discovered behavior, not a planned one.

### 4. Money Flow & Fee Logic
- Where fee calculations happen (file/function), with the actual formula as coded.
- Trace one full payment → escrow → settlement path end to end with real function names, showing every point money-related state changes.
- Is there anywhere multiple services or code paths independently calculate or move money for the same event? (This is the pattern that causes double-charges/double-payouts.)

### 5. Ledger / Audit Trail — As Implemented
- Is there an actual ledger table? Show its schema and a sample of what a real transaction's entries look like (redact real user data, keep structure/amounts).
- Is it single-entry (one row per event) or double-entry (debit+credit pairs that must balance)? If single-entry, say so plainly — this is a known gap category, not a minor detail.
- Is there any code that enforces "debits = credits" or any reconciliation job comparing ledger totals to the payment provider's balance? If none exists, state that clearly rather than omitting the section.

### 6. Payment Provider (BaaS) Integration
- List every outbound call to the BaaS/payment provider (endpoint, purpose, file).
- List every inbound webhook the system handles, and for each: is the signature/HMAC actually verified in code (show the check), or is the payload trusted as-is?
- Is there replay protection (dedup on event ID) or can the same webhook be processed twice?
- Are outbound payout/refund calls sent with an idempotency key? If yes, what generates it — is it stable across retries or regenerated each time (this second case is a bug)?
- What happens today if the BaaS is unreachable — is there a queue/retry, or does the request just fail?

### 7. Concurrency & Locking
- Search for and list every place that could plausibly race: automatic release jobs vs. manual actions on the same transaction, two admins acting on the same dispute, repeated webhook delivery, etc.
- For each, state what concurrency control (if any) exists today — row locks, optimistic version columns, DB unique constraints, or **none**. Be blunt if there's no protection; this is exactly what the review needs to find.

### 8. Auth, Roles & Approval Flows
- Every role/permission level that actually exists in code (not just in a design doc) and what each can do.
- For any "manual review" or "admin approval" action: can a single admin unilaterally approve/release funds regardless of amount, or is there any two-person/maker-checker control? State which, plainly.
- How is a user's identity established on each request (session, JWT, API key) and where is that verified — show the middleware/filter.

### 9. Fraud & Risk Logic
- What fraud/risk checks are actually implemented in code today (not planned) — list each rule, its real thresholds as coded, and what action it triggers.
- If risk scoring exists only as an unused column or stub function, say so.

### 10. Security Posture
- Where are secrets (API keys, HMAC secrets, DB credentials) stored/read from — env vars, a secrets manager, or (flag this explicitly) hardcoded/committed anywhere in the repo?
- Is any PII (BVN/NIN, bank account numbers) encrypted at the field level, or only relying on disk-level DB encryption? Show the actual encryption code if it exists.
- What rate limiting exists, on which endpoints, and what are the actual configured limits?
- Is KYC verification enforced server-side on every relevant write path, or only checked in the UI?
- Any logging that could leak PII or secrets (check log statements around payment/KYC code paths)?

### 11. API Surface
- Full endpoint inventory for both user backend and admin backend: method, path, auth requirement, and one-line purpose. A table is fine.
- Flag any endpoint that mutates money/state without an idempotency key.

### 12. Background Jobs & Schedulers
- Every cron job/queue worker that exists: what it does, how often it runs, and what it touches.
- Specifically confirm whether the auto-release job re-checks transaction state immediately before acting (vs. acting on a stale read).

### 13. Configuration
- List all environment variables/config values currently used, and which of the values from the reference spec (inspection windows, fee basis points, thresholds) are actually configurable vs. hardcoded in the source.

### 14. Known Gaps, Shortcuts & TODOs
- A direct, unflattering list: anything mocked, stubbed, hardcoded "temporarily," missing error handling, missing tests, or left as a TODO/FIXME comment in the code. Grep for TODO/FIXME/HACK and include them all here with file references.
- Anything you (the agent) are aware you built as a placeholder pending a later pass.

### 15. Test Coverage
- What's actually covered by automated tests (unit/integration) vs. untested, especially around money movement, state transitions, and webhook handling.

---

**Formatting rules:**
- Use real file paths and function/class names throughout — a reviewer should be able to open the exact file from your description.
- Where you're not fully sure of current behavior, say "unverified — needs confirmation" rather than guessing confidently.
- Do not add a "recommendations" or "next steps" section — this document is a factual snapshot for someone else to review and recommend against. Keep it descriptive, not evaluative.

## PROMPT END

---

**Why it's structured this way:** the sections map directly onto the hardened spec categories (state machine, ledger, BaaS/webhooks, concurrency, auth, fraud, security) so that when you hand both documents to Claude, it's a clean diff — spec says X, system does Y — rather than Claude having to reverse-engineer your architecture from scratch. Section 14 (gaps/TODOs) is the one most agents skip unless explicitly told to include it, and it's usually the most useful section for a hardening pass.

Once you have `SYSTEM_AS_BUILT.md`, upload it alongside the hardened spec and ask Claude to produce a gap analysis against each numbered section — that'll be a much sharper review than reading the codebase cold.
