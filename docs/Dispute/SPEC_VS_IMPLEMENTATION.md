# Dispute Resolution System — Spec vs Implementation Audit

Date: 2026-09-04 (rev 6 — round 4 shipped **R6–R8 SignalR client adoption on all three surfaces, G11 senior-tier escalate semantics + UI gating, G12 evidence UX parity, and the G8b role script artifact**; §13 React admin rewrite is now complete in `src/PayGuard.AdminWeb` and the legacy vanilla admin SPA was removed 2026-11-07. Remaining work: the G8b ops swap)
Spec: `docs/Dispute/Dispute_Resolution_System_New.md`

This audit re-checks every spec section against the current codebase AND the three
client surfaces the system ships to: the **Web app** (vanilla JS SPA in
`PayGuard.Web/wwwroot/app`), the **Mobile app** (React Native in `PayGuard.Mobile`),
and the **Admin console** (React/TS in `PayGuard.AdminWeb`). "Implemented" now means
the feature exists end-to-end (backend + usable UI), not just an API endpoint.

---

## §1 — Architecture & Entities

| Spec Item | Status | Location |
|---|---|---|
| Dispute | ✅ Done | `src/PayGuard.Dispute/Domain/Dispute.cs` |
| DisputeEvidence | ✅ Done | `src/PayGuard.Dispute/Domain/DisputeEvidence.cs` |
| DisputeMessage | ✅ Done | `src/PayGuard.Dispute/Domain/DisputeMessage.cs` |
| DisputeResolutionProposal / Approval | ✅ Done | `src/PayGuard.Dispute/Domain/DisputeResolutionProposal.cs` |
| Transaction (≈ spec EscrowDeal) | ✅ Adapted | `src/PayGuard.Escrow/Domain/Transaction.cs` |
| LedgerEntry | ✅ Done | `src/PayGuard.Escrow/Domain/LedgerEntry.cs` |
| PendingPaymentOperation | ✅ Done | `src/PayGuard.Escrow/Domain/PendingPaymentOperation.cs` (6 op types incl. BondHold) |
| AdminAccount | ✅ Done | `src/PayGuard.Dispute/Domain/AdminAccount.cs` |
| UserAccount | ✅ Adapted | `ApplicationUser` (ASP.NET Identity) |
| LedgerReconciliationAnomaly | ✅ Adapted | Escrow module |
| DisputeFaultLink | ✅ Extra | Trust-score engine bridge |

## §2 — Domain Services

| Spec Item | Status | Location |
|---|---|---|
| DisputeService | ✅ Done | `src/PayGuard.Dispute/Infrastructure/DisputeService.cs` |
| DisputeResolutionService | ✅ Done | `src/PayGuard.Dispute/Infrastructure/DisputeResolutionService.cs` (2 approvals flat; 3 when escalated OR escrow ≥ ₦10M high-value tier via `QuorumFor`) |
| EscrowService | ✅ Done | `src/PayGuard.Escrow/Infrastructure/EscrowService.cs` |
| BondSettlementService | ✅ Done | `src/PayGuard.Escrow/Infrastructure/BondSettlementService.cs` |
| PaymentReconciliationService | ✅ Done | `src/PayGuard.Escrow/Infrastructure/PaymentReconciliationService.cs` |
| BondCalculator | ✅ Done | `src/PayGuard.Escrow/Infrastructure/BondCalculator.cs` — invoked by `EscrowService.PlaceDisputeBondAsync` at dispute-open (web `DisputeController.Open`), risk-scaled on opener reputation/completed deals/disputes-last-30d |
| ModerationService | ✅ Done | `src/PayGuard.Dispute/Infrastructure/ModerationService.cs` — wired into `AddMessageAsync` |
| SlidingWindowRateLimiter | ✅ Done | `src/PayGuard.Payments/Infrastructure/SlidingWindowRateLimiter.cs` |

## §3 — Migrations

| Spec Item | Status | Location |
|---|---|---|
| Dispute tables | ✅ Done | `src/PayGuard.Dispute/Migrations/` (incl. DisputeLifecycleHardening: deadlines, escalated/appealed, bps, merkle root, flagging, DisputeFaultLink) |
| Escrow tables | ✅ Done | `src/PayGuard.Escrow/Migrations/` |
| Append-only triggers | ✅ Done | `dispute_evidence` + `dispute_messages` (DisputeLifecycleHardening), `dispute_resolution_approvals` (AddAppendOnlyApprovalTriggers), `escrow.ledger_entries` full append-only + no-delete on `pending_payment_operations`/`ledger_reconciliation_anomalies` (AddAppendOnlyLedgerTriggers) — spec §3.3 complete |
| `escrow_app_role` DB role | ❌ Deploy-time | Triggers/REVOKEs in place against the current role; creating the least-privilege app role + connection-string swap is a production SQL/secrets task (G8b in `GAPS_TODO.md`) |

## §4 — Merkle / Evidence Hashing

| Spec Item | Status | Location |
|---|---|---|
| MerkleTreeHelper | ✅ Done | `src/PayGuard.Dispute/Domain/MerkleTreeHelper.cs` |
| SHA-256 evidence hashing | ✅ Done | Computed at upload (`DisputeController.UploadEvidence`) + FileHash column |
| EvidenceMerkleRootAtProposal | ✅ Done | `DisputeResolutionService.ProposeResolutionAsync` |
| EvidenceMerkleRoot on Dispute | ✅ Done | Anchored at resolve/execute (`Dispute.Resolve`) |

## §5 — Outbox Pattern

| Spec Item | Status | Location |
|---|---|---|
| PendingPaymentOperation | ✅ Done | Full outbox entity |
| PaymentOperationExecutorService | ✅ Done | Background service, 10s poll, max 6 attempts, permanent-failure → anomaly |
| Bond ops via outbox | ✅ Done | `PaymentOpType.BondHold/BondCapture/BondRelease` handled in executor |
| CaptureSplit for rulings | ✅ Done | `EscrowService.ResolveDisputeSplitAsync` enqueues two-leg split via outbox |

## §6 — Trust Score / Scoring

| Spec Item | Status | Location |
|---|---|---|
| TrustScoreEngine + calculation service | ✅ Done | Identity module + `PayGuard.Web/Infrastructure/TrustScoreCalculationService.cs` |
| DisputeFaultLink → TrustScore | ✅ Done | Severity/FaultParty set at resolve; scored via link |

## §7 — SLA / Evidence Windows

| Spec Item | Status | Location |
|---|---|---|
| EvidenceDeadline (72h) / SlaDeadline (7d) | ✅ Done | Set in `Dispute` ctor; enforced in `AddEvidenceAsync` |
| DisputeAutoEscalationService | ✅ Done | SLA watchdog: Open→UnderReview→Escalated (senior), 1h poll |
| AppealDeadline (7d) | ✅ Done | `Dispute.Resolve/Dismiss`; enforced by AppealWindowExpiryService |
| AppealWindowExpiryService | ✅ Done | Finalises expired appeals (1h poll) and **auto-enqueues bond settlement** (release for legitimate / capture for frivolous) via `BondSettlementService` |

## §8 — Chat / SignalR

| Spec Item | Status | Location |
|---|---|---|
| DisputeChatHub | ✅ Done | `src/PayGuard.Web/Hubs/DisputeChatHub.cs` — join/leave/send/status-change, JWT auth, moderation via DisputeService |
| Spec events (adminJoined, userTyping, messageFlagged, chat:locked) | ✅ Done | All four implemented in `DisputeChatHub` (+ `userTyping=false` cleanup on disconnect, `chat:locked` on terminal statuses, admin `LockChat`) |
| Hub rate limiting | ✅ Done | `SendMessage` applies the ChatMessage budget (20/min) via `SlidingWindowRateLimiter` |
| Client integration | ✅ Done | **R6 admin SPA** (workspace joins `/hubs/dispute-chat`, live messages + typing + chat:locked + flagged, hub send w/ REST fallback), **R7 mobile** (`disputeChatService` on `DisputeDetailScreen`, live join/send/typing/locked, REST fallback), **R8 web** (G5 panel wired to the hub, same events). All three degrade to REST when the hub is unreachable |

## §9 — Bond Settlement / Execution

| Spec Item | Status | Location |
|---|---|---|
| Bond hold placement at dispute-open | ✅ Done | Spec §4.1/§5: `EscrowService.PlaceDisputeBondAsync` computes via `BondCalculator` and enqueues a `BondHold` outbox op; called from web `DisputeController.Open` (executor places the provider hold when a hold-capable adapter is registered) |
| Bond capture (frivolous slash 30/70) | ✅ Done | `BondSettlementService.cs` |
| Bond release (legitimate dispute) | ✅ Done | `BondSettlementService.cs` |
| Bond settlement after appeal window | ✅ Done | Automatic: `AppealWindowExpiryService` settles once the window lapses; `RulingsController` settles when an escalated ruling lands `Finalized`; `BondSettlementService` looks up the recorded bond-hold op by dispute id — no hand-keyed provider ids |
| Bond settlement UI | ✅ Done | React admin `DisputeWorkspace.tsx` settle-bond modal — auto-lookup release/capture with manual override; manual endpoint retained as escape hatch |

## §10 — Reconciliation

| Spec Item | Status | Location |
|---|---|---|
| Webhook receiver | ✅ Done | `PaymentReconciliationController` (Web) |
| Amount mismatch → anomaly (never auto-correct) | ✅ Done | `PaymentReconciliationService.cs` |
| Anomaly admin API | ✅ Done | `LedgerReconciliationAdminController` (list/resolve) |
| Anomaly admin **UI** | ✅ Adapted | `loadReconAnomalies` SPA page — list open + resolve with note (G2) |
| LedgerSweepService | ✅ Done | 5-min sweep of stale Submitted ops |
| IWebhookSignatureVerifier | ✅ Done | HMAC verifier in Payments |

## §11 — REST API Endpoints

| Spec Item | Status | Location |
|---|---|---|
| Dispute open/list/detail/evidence/messages/appeal | ✅ Done | `PayGuard.Web/Controllers/DisputeController.cs` |
| Evidence upload (MinIO, content-addressed, hashed) | ✅ Done | `POST /api/v1/dispute/{id}/evidence/upload` |
| Admin proposals/approvals (dual control) | ✅ Done | `RulingsController` (propose/confirm/reject/pending) |
| Admin queue, assign, audit timeline | ✅ Done | `DisputesController` (AdminApi) |
| Bond settle endpoint | ✅ Done | `BondSettlementController` (manual hold id) |
| Payment ops endpoints | ✅ Done | `PaymentOpsController` (list/detail/retry/health) |
| Reconciliation anomalies | ✅ Done | `LedgerReconciliationAdminController` |

## §12 — DI Wiring / Background Services

| Spec Item | Status | Location |
|---|---|---|
| ExceptionHandlingMiddleware | ✅ Done | Web + AdminApi |
| PaymentOperationExecutorService | ✅ Done | Hosted |
| AppealWindowExpiryService | ✅ Done | Hosted |
| DisputeAutoEscalationService | ✅ Done | Hosted |
| LedgerSweepService | ✅ Done | Hosted |
| SeniorAdminOnly policy | ✅ Done | Web + AdminApi |
| Rate limit partitions (evidence 5/min, chat 20/min, open 5/hr) | ✅ Done | `Program.cs` (Web) |
| SignalR registration | ✅ Done | `/hubs/dispute-chat` |

## §13 — Admin Frontend (spec = React/TS)

| Spec Item | Status | Location |
|---|---|---|
| React/TS `src/features/disputes/` | ❌ Not used | Spec's React app was not built; the actual admin UI is a **vanilla JS SPA** |
| Dispute queue + filters | ✅ Adapted | `PayGuard.AdminWeb/src/views/Disputes.tsx` |
| Mediation workspace (txn context, parties, evidence, conversation, deadlines, risk flags) | ✅ Adapted | `renderDisputeWorkspace()` |
| Ruling form (full/split/fault/severity/rationale min-20/rubric) | ✅ Adapted | `openRuleDisputeModal()` |
| Dual-control confirm/reject | ✅ Adapted | `confirmRuling()` / `rejectRuling()` |
| Dismiss / Escalate | ✅ Adapted | `openDismissDisputeModal()` / `openEscalateDisputeModal()` — Escalate now raises to the senior tier (G11) with a non-senior gating banner and senior-only backend gate on escalated rulings |
| Payment ops dashboard (spec §13.5) | ✅ Adapted | `loadPaymentOps` SPA page — list/health/retry, status counts |

## §14 — Bond Formula

| Spec Item | Status | Location |
|---|---|---|
| BondCalculator (tiers, risk multiplier, clamps) | ✅ Done | `src/PayGuard.Escrow/Infrastructure/BondCalculator.cs` + 26 tests |
| Formula applied at dispute-open | ✅ Done | Called by `EscrowService.PlaceDisputeBondAsync` at dispute-open (see §2/§9) |
| Frivolous threshold 2000 bps / 30% treasury | ✅ Done | `BondSettlementService.cs` |

## §15 — Security Hardening

| Spec Item | Status | Location |
|---|---|---|
| `escrow_app_role` DB role | 🧾 Script ready — ops swap pending | Guarded idempotent DDL shipped at `scripts/escrow-app-role.sql` (role + grants + default privileges + verification queries); the actual creation + connection-string swap stays a production SQL/secrets task (G8b) |
| immudb audit trail | ✅ Done | `ImmuDbAuditService` (Admin module) + ImmutableAuditOutboxWorker |
| MinIO object storage | ✅ Done | Evidence bucket, presigned URLs |
| AV scanning (ClamAV) | ✅ Done | `IFileScanner` + `ClamAvFileScanner` (HTTP sidecar) in Dispute module; invoked before hashing/storage in `DisputeController.UploadEvidence`; evidence cap raised to 25MB (spec §11.7). Fail-closed once `ClamAv:Enabled=true`; disabled in dev/test |
| Content-addressed storage keys | ✅ Done | `disputes/{id}/{sha256}_{filename}` |
| xmin concurrency tokens | ✅ Done | Dispute + Transaction |
| Webhook signature verification | ✅ Done | HMAC verifier |
| Dual-control quorum (DB-unique approvals) | ✅ Done | unique (proposal, admin) |
| Rate limiting per user | ✅ Done | Global + dispute partitions |
| High-value 3-approval tier ($10k+) | ✅ Done | `QuorumFor` — escrowed ≥ ₦10M (`HighValueThresholdMinor`) or escalated → 3 approvals; `requiredApprovals` surfaced in the pending-ruling payload + admin workspace |

---

## §16 — Web App Coverage (vanilla JS SPA)

| Capability | Status | Location |
|---|---|---|
| Open dispute (reason + step-up password) | ✅ Done | `wwwroot/app/transactions.js` (`showDisputeForm`) |
| Disputes list + status filter | ✅ Done | `wwwroot/app/disputes.js` (`loadDisputes`) |
| Dispute detail (read-only: status, reason, resolution, evidence links) | ✅ Done | `disputes.js` (`showDisputeDetail`) |
| Evidence **upload** UI | ✅ Done | `disputes.js` detail view — multipart upload + description, inline size/type errors + client-side 25MB/MIME check (G12); cards show uploader (You/other party) + `sha256` short hash |
| Dispute chat / messages UI | ✅ Done | Conversation panel + composer in `disputes.js` detail (REST, flagged notices) |
| Appeal UI | ✅ Done | "Appeal" action on Resolved/Dismissed disputes with `appealDeadline` countdown (DTO exposes the deadline) |
| Real-time chat (SignalR) | ✅ Done | R8 — `disputes.js` connects to `/hubs/dispute-chat` when a dispute detail opens: live `NewMessage`, typing, flagged notices and `chat:locked` (composer removed); live send via the hub with REST fallback |

## §17 — Mobile App Coverage (React Native)

| Capability | Status | Location |
|---|---|---|
| Open dispute (reason + password) | ✅ Done | `src/screens/transactions/TransactionDetailScreen.tsx` |
| Disputes list + status tabs | ✅ Done | `src/screens/disputes/DisputesScreen.tsx` |
| Dispute detail modal + full conversation screen | ✅ Done | `DisputesScreen.tsx`, `DisputeDetailScreen.tsx` |
| Send + view messages | ✅ Done | `DisputeDetailScreen.tsx` (REST + live SignalR via R7) |
| Evidence **upload** UI | ✅ Done | `DisputeDetailScreen` add-evidence action wired to `disputeApi.uploadEvidence` + refreshed list; evidence cards now show uploader (You / other party) + `sha256` short hash; 25MB/MIME hint text (G12) |
| Appeal UI | ✅ Done | `DisputeDetailScreen` appeal button when Resolved/Dismissed & `!appealed`, with deadline hint; `disputeApi.appeal` |
| Real-time chat (SignalR) | ✅ Done | R7 — `src/services/disputeChatService.ts` + `DisputeDetailScreen` join the dispute group while open: live messages, typing line, locked state disables the composer; live send with REST fallback |

## §18 — Admin Capability Matrix ("can admin fully carry out a dispute?")

Backend endpoints are all present; the matrix flags **UI** coverage in the admin SPA.

| Capability | Backend | Admin UI | Notes |
|---|---|---|---|
| View dispute queue (all statuses) | ✅ | ✅ | `loadDisputes` |
| Mediation workspace (txn, parties, evidence, thread, deadlines, risk flags) | ✅ | ✅ | `renderDisputeWorkspace` |
| Reply in conversation | ✅ | ✅ | composer |
| Rule (full/split/fault/severity/rationale/rubric) | ✅ | ✅ | dual-control: propose → 2nd admin confirm |
| Reject / withdraw pending ruling | ✅ | ✅ | |
| Dismiss dispute | ✅ | ✅ | |
| Escalate dispute | ✅ | ✅ | G11 — "Escalate · senior review" moves Open/UnderReview → `Escalated` (senior tier). Non-senior admins see a gating banner and no Rule/confirm buttons on escalated disputes; the backend enforces it (`RulingsController` 403 unless SuperAdmin) |
| Live conversation (messages/typing/lock) | ✅ | ✅ | R6 — workspace joins the dispute-chat hub; new messages stream in, typing + chat:locked render live; sends go through the hub with REST fallback |
| Assign admin / self-assign | ✅ | ✅ | `openAssignDisputeModal` in workspace (assign/unassign, shows assignee) |
| Per-dispute audit timeline | ✅ | ✅ | `openDisputeAudit` renders the per-dispute event timeline in the workspace |
| Bond settlement | ✅ | ✅ | Settle-bond modal on the workspace — auto-lookup (post-G1) with manual override |
| Payment ops dashboard (retry failed ops, health) | ✅ | ✅ | `loadPaymentOps` page with status counts + retry |
| Reconciliation anomalies | ✅ | ✅ | `loadReconAnomalies` page — list open + resolve with note |
| Evidence integrity verify | ✅ | ✅ | `GET /disputes/{id}/evidence/{eid}/verify` — re-hashes the stored object AND recomputes the anchored merkle root; "Verify hash" button per evidence card |
| View resolved outcome + bps | ✅ | ✅ | |
| Evidence uploader role + file hash | ✅ | ✅ | admin evidence cards already show submitter + sha256 (G2/G13); clients now mirror role + hash (G12) |

---

## Score Summary

| Category | Count |
|---|---|
| ✅ Fully implemented (backend + usable UI) | ~87 |
| ✅ Adapted (functionally equivalent) | ~12 |
| ⚠️ Partial | 0 |
| ❌ Missing | 0 (spec §13 React app shipped as `PayGuard.AdminWeb`; legacy vanilla SPA removed 2026-11-07) |
| 🧾 Deploy-only (G8b role swap) | 1 |

## Remaining Items

1. **§13 React/TS admin rewrite — ✅ complete.** Shipped as `src/PayGuard.AdminWeb` (Vite + React 19 + TS, built to `PayGuard.AdminApi/wwwroot/admin-react`). The legacy vanilla SPA was functionally ahead at the start; that gap was closed by the A1–A12 port in `GAPS_TODO.md`, and `wwwroot/admin` was removed 2026-11-07.
2. **G8b ops swap** — run `scripts/escrow-app-role.sql`, rotate the password, point `ConnectionStrings__Default` at `escrow_app_role`, rolling-restart (§3/§15)