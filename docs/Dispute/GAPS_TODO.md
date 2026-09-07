# Dispute Resolution — Implementation Gaps TODO

Chunked for stepwise implementation. Each chunk is self-contained and buildable.

**Revision 4 (2026-09-04).** The 2026-09-04 audit (`SPEC_VS_IMPLEMENTATION.md`) found
gaps G1–G12. Round 2 shipped **G1, G3, G4, G6, most of G2, G8 (triggers/REVOKEs) and
G9**. Round 3 shipped **G5 (web chat), G7 (ClamAV gate), G13 (evidence verify) and
R1–R5 (SignalR server events + rate limiting)**. Round 4 shipped **R6–R8 (live chat on
all three client surfaces), G11 (senior-tier escalate semantics + gating), G12 (evidence
UX parity) and the G8b role script** (all ✅ below). Round 5 shipped **A1–A11 of the
§13 React admin rewrite** (auth shell, layout, dashboard, disputes, mediation workspace,
evidence verify, ruling dual-control, escalate/dismiss/assign/audit/settle-bond modals,
SignalR live chat, payment ops + reconciliation — all smoke-tested live behind the flag),
the **G8b ops runbook** (`docs/Dispute/G8B_ROLE_SWAP_RUNBOOK.md`) + `scripts/admin-audit-append-only.sql`,
the **scheduled audit chain-integrity worker** (`AuditChainIntegrityWorker`), and the
**CI production credential gate** (validate-production-config.py in the deploy job).
Round 6 finished the **A12 parity port** (every vanilla SPA view now has a React
counterpart) and flipped `Admin:ReactUi` **on by default**, and fixed a real audit-trail bug:
records were persisted **without chaining onto the tail** (every hash computed as if first),
so chain verification flagged 3656/3657 records — now fixed in `AdminRepository` (advisory-
locked tail chaining) with a one-time `RechainAuditLogs` migration + regression test.
What remains: **executing the G8b role swap** in each environment (ops only — runbook + scripts
done).

---

## Completed Chunks ✅

### H-series (original build-out)

- **H1 — BondCalculator (§14)** ✅ — `src/PayGuard.Escrow/Infrastructure/BondCalculator.cs`, registered, 26 tests
- **H2 — AppealWindowExpiryService (§12)** ✅ — 7-day window, finalises expired appeals, 6 tests
- **H3 — LedgerSweepService (§10/§12)** ✅ — 5-min sweep of stale Submitted ops, 5 tests
- **H4 — DisputeChatHub (§8)** ✅ — `src/PayGuard.Web/Hubs/DisputeChatHub.cs`, JWT auth, 11 tests
- **H5 — ModerationService (§8)** ✅ — off-platform contact detection, wired into `AddMessageAsync`, 19 tests
- **H6 — PaymentOps Controller (§11)** ✅ — list/detail/retry/health, 9 tests
- **H7 — Security Hardening (§15)** ✅ — xmin tokens, content-addressed keys, SeniorAdminOnly policy
- **H8 — Rate Limit Partitions (§12)** ✅ — EvidenceUpload/ChatMessage/DisputeOpen
- **H9 — IWebhookSignatureVerifier (§15)** ✅ — HMAC-SHA256 abstraction
- **H10 — SlidingWindowRateLimiter (§2)** ✅ — Redis sorted-set sliding window

### G-series (implementation round 2)

- **G1 — Automate the Bond Lifecycle (§5/§9/§14)** ✅ — bond placed at dispute-open via
  `BondCalculator` + outbox `BondHold` op; `BondSettlementService` auto-lookup by dispute id;
  `AppealWindowExpiryService` auto-settles after the window lapses; `RulingsController` settles
  escalated rulings landing `Finalized`; manual settle-bond endpoint retained as escape hatch
- **G2 — Admin SPA toolkit (§18)** ✅ *(except evidence verify → G13)* — assign-admin modal,
  per-dispute audit timeline, bond-settlement modal, Payment Operations page, Reconciliation Anomalies page
- **G3 — Evidence Upload UI in Web App (§16)** ✅ — multipart upload + description, inline errors
- **G4 — Evidence Upload UI in Mobile App (§17)** ✅ — add-evidence action + refreshed list
- **G6 — Appeal UI in Web + Mobile (§16/§17)** ✅ — appeal action + `AppealDeadline` countdown
- **G8 — DB Append-Only Hardening (§3/§15)** ✅ *(triggers/REVOKEs shipped; the role swap is
  G8b below)* — `AddAppendOnlyApprovalTriggers` (approvals append-only + guarded `AppealDeadline`
  sync), `AddAppendOnlyLedgerTriggers` (`escrow.ledger_entries` fully append-only; DELETE revoked
  on `pending_payment_operations` + `ledger_reconciliation_anomalies`)
- **G9 — High-Value 3-Approval Tier (§8/§15)** ✅ — `QuorumFor`: escalated OR escrow ≥ ₦10M → 3
  approvals; `requiredApprovals` surfaced to the workspace banner + confirm button
- **G5 — Web App: Dispute Chat UI (§8/§16)** ✅ — REST conversation panel + composer + flagged
  notices (superseded by R8 for real-time)
- **G7 — ClamAV / File Scanning (§15)** ✅ — `IFileScanner` + `ClamAvFileScanner` (HTTP sidecar),
  invoked in `UploadEvidence` before hashing/storage; cap raised to 25MB; fail-closed when enabled
- **G13 — Admin Evidence Integrity Verify (§18)** ✅ — `GET .../evidence/{eid}/verify` (content
  re-hash + anchored merkle root, reported separately) + per-card "Verify hash" button

### Round 4 (SignalR adoption, escalate semantics, UX parity)

- **R6 — Admin SPA live conversation (§8)** ✅ — the mediation workspace joins
  `/hubs/dispute-chat` (JWT via `accessTokenFactory`; hub base auto-detects :5001 in local dev or
  `window.PG_WEB_ORIGIN`): live `NewMessage` append w/ dedupe + auto-scroll, `userTyping` line,
  `messageFlagged` notices, `chat:locked` disables the composer + banner; sends go through the hub
  (`SendMessage`) with the existing REST post + refresh as fallback; group left on workspace close
- **R7 — Mobile live chat (§8)** ✅ — `src/services/disputeChatService.ts` (LongPolling + token
  from SecureStorage, 60s server timeout, auto-reconnect, join on open / leave-stop on unmount) +
  `DisputeDetailScreen` streams live messages into the thread, shows "The other side is typing…",
  and disables the composer when locked; live sends via the hub with REST fallback
- **R8 — Web app live chat (§8)** ✅ — `disputes.js` connects when a dispute detail opens:
  live `NewMessage`/typing/flagged/`chat:locked` into the G5 panel; live send via the hub with REST
  fallback; client script added to `index.html` (jsdelivr `@microsoft/signalr@8`, same as admin)
- **G11 — Escalate reaches the senior tier (§11/§18)** ✅ —
  `DisputeService.EscalateDisputeAsync` now calls `MarkEscalated` (Open/UnderReview → `Escalated`,
  final rulings); the workspace button reads "Escalate · senior review" (visible while active +
  not escalated), modal copy explains the final ruling + senior quorum; non-senior admins on an
  escalated dispute see a gating banner and no Rule/confirm controls; the backend enforces it —
  `RulingsController.Propose`/`Confirm` return 403 unless the caller is `SuperAdmin`. Tests updated
  + new (already-escalated failure, status checks)
- **G12 — Evidence/Upload UX parity (§16/§17)** ✅ — evidence cards in web + mobile now show the
  uploader (You / other party) and a `sha256` short hash; web upload enforces the 25MB + MIME
  allowlist client-side; mobile evidence form shows the 25MB/type hint
- **G8b — `escrow_app_role` script artifact** ✅ — guarded, idempotent DDL shipped at
  `scripts/escrow-app-role.sql` (role + grants + default privileges + EXECUTE for trigger
  functions + verification queries). The *creation + connection-string swap* itself remains a
  production SQL/secrets task — see Remaining below

---

## Remaining Work

### G8b — `escrow_app_role` production swap (deploy-time ops) 🟠 MEDIUM

**Status 2026-09-04:** Runbook shipped (`docs/Dispute/G8B_ROLE_SWAP_RUNBOOK.md`) covering the
role creation, password rotation, `ConnectionStrings__Default` swap, rolling restart and
verification queries. Also new this round: `scripts/admin-audit-append-only.sql` (INSERT-only on
`admin.audit_logs` for the app role). What remains is executing it in each environment — no code
changes needed:

- [ ] Run `scripts/escrow-app-role.sql` against Production/Staging as the DB owner (creates the
      role, grants SELECT/INSERT/UPDATE + sequence/function usage, sets default privileges)
- [ ] Run `scripts/admin-audit-append-only.sql` (audit mirror append-only hardening)
- [ ] `ALTER ROLE escrow_app_role ... PASSWORD` with a rotated strong secret, then set
      `ConnectionStrings__Default` to the new role in the deployment secrets
- [ ] Rolling-restart the API containers; run the script's verification queries (DELETE must fail
      on `escrow.ledger_entries` / `pending_payment_operations` under the app role)
- [ ] Keep migrations/scaffolding on the owner role via an ops-only connection string

### A-series — §13 React/TS admin rewrite (stack migration only — no functional gap) 🟢 10-min chunks

The spec's §13 calls for a React/TS admin under `src/features/disputes/`; the shipped admin UI is
a vanilla JS SPA (`PayGuard.AdminApi/wwwroot/admin`) that is functionally ahead in several places
(risk flags, rubric, dual-control, live chat, verify hash). The rewrite is a straight port — each
chunk below is independently shippable behind `/admin` (the vanilla SPA stays the default until
the React build reaches parity, then a flag flips).

| # | Chunk | Depends on |
|---|---|---|
| A1 | Scaffold `src/PayGuard.AdminWeb` (Vite + React + TS), proxy `/api/v1/admin`, `/hubs/*` to the AdminApi/Web hosts; serve under `/admin` | — ✅ |
| A2 | Auth shell: login page, token storage, `AdminApi` auth client, route guard | A1 |
| A3 | Layout: sidebar nav + view router mirroring `renderSidebar()` groups | A1 |
| A4 | Dashboard view (stat cards + trend charts via existing `/dashboard` endpoints) | A2 |
| A5 | Disputes list view (filters, status chips, enrichment) | A2 |
| A6 | Mediation workspace: txn context + parties + deadlines + risk flags | A5 |
| A7 | Workspace evidence section (open file, verify hash) + conversation thread | A6 |
| A8 | Ruling flow: rule modal (full/split/fault/severity/rationale/rubric) + dual-control confirm/reject banner | A6 |
| A9 | Escalate (senior tier) + dismiss + assign + audit trail + settle-bond modals | A6 |
| A10 | SignalR live chat (port admin.js R6: NewMessage/typing/chat:locked) | A7 |
| A11 | Payment Ops + Reconciliation Anomalies pages | A5 |
| A12 | Parity pass: permission-gated nav, `SuperAdmin` senior gates, break-glass/error-events/config views, then flip the default | A1–A11 |

**A-series ✅ (2026-09-04, A1–A11 done, A12 partial)** — `src/PayGuard.AdminWeb` is now a
functional React/TS admin behind the `Admin:ReactUi` flag (default `false`):

- **A1** scaffold (Vite 8 + React 19 + TS strict, `base: '/admin/'`, dev proxies `/api` +
  `/hubs/admin` → `:5002` and `/hubs/dispute-chat` → `:5001`, build emits into
  `PayGuard.AdminApi/wwwroot/admin-react`) ✅
- **A2** auth shell — login page, shared `pg_admin_token` sessionStorage (same key as the vanilla
  SPA), route guard, change-password flow ✅
- **A3** layout — sidebar groups mirroring `renderSidebar()`, env banner
  (Production/Staging/Development), sign-out ✅
- **A4** dashboard — stat cards from `/dashboard` + `/error-events/trends`, degraded-dependencies
  section ✅
- **A5** disputes list — status filter, status chips, open workspace ✅
- **A6** mediation workspace — transaction context, party cards, deadlines, risk flags, senior
  gate ✅
- **A7** evidence section (open file + verify hash with inline result) + conversation thread ✅
- **A8** ruling flow — rule modal (full/split/fault/severity/rationale/rubric) + dual-control
  confirm/reject banner (senior-only on escalated) ✅
- **A9** escalate (senior tier) + dismiss + assign + audit trail + settle-bond modals ✅
- **A10** SignalR live chat — `useDisputeChat` hook (NewMessage/typing/chat:locked, REST
  fallback, shared hub like admin.js R6) ✅
- **A11** Payment Ops (health/operations/retry/detail) + Reconciliation Anomalies (resolve) ✅
- **A12** ✅ **complete — every vanilla SPA section now has a React view and the
  `Admin:ReactUi` flag defaults ON** (vanilla SPA remains at `/admin/index.html` sources;
  set `Admin:ReactUi=false` to fall back). This round ported: **Payments** (list +
  detail), **KYB Threshold**, **Approvals** (maker-checker review), **Escrow Rules**
  (transition overrides), **App Users** (list + full profile modal incl. trust/KYC/session
  actions), **Sessions** (active sessions + revoke), **Teams** (members + roles),
  **Mock Mode** (master switch + mock config entries), **Lockdown** (per-aspect
  freeze/restore), **Configurations** (category/search filters, tier counts, secret
  masking + reveal, T1 inline edit, T2/3 approval modal, version-history modal),
  **Adapters** (per-segment provider tables: health, enable/disable, active provider,
  routing mode, priority edit), and **Break-Glass** (request/revoke with expiry) — on top
  of the earlier Transactions/KYC/Audit/Error-Events ports. Browser QA 2026-09-04
  (headless Chrome against the rebuilt stack, flag default ON): login → all 19 nav views
  render real data with no errors → App Users profile modal → Config history modal +
  T1 inline edit → Audit Logs shows **✓ Verified (all records)** → Adapters 20 provider
  rows → Error Events trend cards. Same round: fixed a genuine audit-trail bug where
  `AddAuditLogAsync` never chained new records onto the tail (see “Audit chain fix”
  below), and the 401 session-expiry parity fix from the previous round.

### Audit chain fix (2026-09-04) — hash chaining now actually chains ✅

The scheduled `AuditChainIntegrityWorker` caught a real defect during QA: **3656 of 3657
records failed hash-chain verification**. Root cause was in code, not tampering: every
`AuditLog` was constructed without the previous record's hash, so each record was hashed as
if it were first in the chain while verification walks the real chain. All audit writers
(middleware, services, workers) funnel through `AdminRepository.AddAuditLogAsync`, so the fix
is central:

- `AuditLog.Rechain(previousHash)` stamps `PreviousHash` + recomputes `RecordHash`
- `AdminRepository.AddAuditLogAsync` now chains onto the actual tail (CreatedAt/Id order,
  matching `VerifyChainAsync`) inside a Postgres advisory-xact-lock transaction so concurrent
  writers (Web + AdminApi) can never fork the chain; non-Postgres providers (EF InMemory
  tests) take a no-lock path
- `Migrations/20260904221239_RechainAuditLogs` — one-time backfill recomputing the chain in
  order (content untouched; idempotent); applied automatically by the Web container's
  migration reconcile on next boot
- Regression test `VerifyChainAsync_WhenWrittenThroughRepository_IsValid`

**Verified live:** dev DB healed 3656 mismatches → **3676/3676 verified, 0 mismatches**, and
new audit records written during QA (login/verify calls) keep the chain valid.

---

## Execution Order (remaining)

| Order | Chunk | Depends On | Estimated Effort |
|---|---|---|---|
| 1 | G8b role swap execution (ops) | runbook + scripts (done) | Small |
| 2 | ~~A12 parity: port payments/KYB/approvals/rules + user views (app users, sessions)~~ ✅ | A5 | done |
| 3 | ~~A12 parity: port settings views (config governance, break-glass, adapters, lockdown, mock, teams)~~ ✅ | A1 | done |
| 4 | ~~A12 parity: flip Admin:ReactUi default~~ ✅ | A1–A12 | done — flag defaults ON |
