# PayGuard Session Log — Completion & Follow-ups

> **Convention (standing):** Every session ends by appending a dated entry below with (a) completed tasks with commit refs, and (b) follow-ups carried forward. The most recent session is at the **top**. This file is the single reference for "what got done" and "what's next".

---

## Session 2026-08-02 — Design-review response + follow-ups

### Completed this session
- **`docs/ESCROW_MOBILE_DASHBOARD_DESIGN_REVIEW_RESPONSE.md` (v2)** — full expert assessment of the external dashboard design review. **Premise corrected by product owner:** PayGuard never holds funds — licensed BaaS/bank/fintech partners (Paystack, Flutterwave, VFD, Anchor) hold them in escrow-type ledgers, never in PayGuard's corporate account. The review's non-custodial premise is therefore CORRECT; v1's rejection of it was wrong and is retracted. Adopted: "Active Escrow Value" metric naming + partner-held copy language.
- **Non-custodial copy corrections (v2)** — removed misleading "held by PayGuard" / "Funds in Escrow" language across mobile + web: EscrowCreationScreen L184+L335 ("held securely with our licensed banking partners"), DashboardScreen hero ("Active Escrow Value"), TransactionDetail badge ("Escrow Protected"), web dashboard.js card ("Active Escrow Value").
- **Primary next-action CTA on dashboard rows** (mobile `8667db3`) — each active transaction row shows a role+status-aware CTA pill (Fund Escrow / Confirm Delivery / Start Delivery / Release Payment / View Dispute) that navigates to the detail screen and auto-opens the matching action form once (one-shot guard). Design-review follow-up #1 ✅ DONE.
- **Slim progress bar on dashboard active rows** (mobile `d1e6b6b`) — 2px bottom-anchored lifecycle progress bar per active transaction row, driven by a new shared `STATUS_PROGRESS`/`progressFor` in `utils/transaction.ts` (single source of truth consumed by both the dashboard rows and the detail-screen Progress card, so the surfaces can never drift). `accessibilityRole="progressbar"` + value/label. Design-review follow-up #3 ✅ DONE.
- **Detail-screen trust badge → "Active Escrow Value"** (mobile `adf9776`) — TransactionDetailScreen escrow badge renamed from "Escrow Protected" to "Active Escrow Value", making it consistent with the dashboard hero metric label. Docs synced (MOBILE_UI_IMPLEMENTATION.md snippet, design-review copy-corrections table).
- **Config-driven platform fees wired (parent, follow-up #6 ✅)** — `PaymentLinkService` now reads `BUYER_FEE_BPS` / `SELLER_FEE_BPS` from the config registry (`AdapterConfigurationProvider`, 100bps = 1% fallback) and **snapshots the rates onto the `PaymentLink` entity at link creation** (`BuyerFeeBps`/`SellerFeeBps` columns, EF migration `AddPaymentLinkFeeBps`). All fee computations (TotalPrice/BuyerFee/SellerFee/SellerPayout/TotalFee) derive from the snapshot, so later registry changes never retroactively alter existing links. Fee-preview endpoint now uses live registry rates via `GetFeePreviewAsync`. 5 new unit tests (fallback, configured rates, snapshot persistence, live preview).
- **Hero microcopy "Held securely with our licensed banking partners"** (mobile `14492b3`) — under the Active Escrow Value hero amount, the deferred design-review microcopy reinforcing the non-custodial model (consistent with EscrowCreationScreen wording). heroAmount margin 2px + microcopy Spacing.lg preserves the divider rhythm.
- **StatusBadge icon-dot pairing** (mobile `802e8d2`) — status chips now pair color with a semantic icon (Clock/Lock/Send/Check/AlertTriangle/XCircle/Info) colored with the chip text color, so statuses never rely on color alone (design-review accessibility/scan-speed follow-up #5 ✅). Delivered pairs Clock (amber awaiting-user-action) rather than a checkmark. Compact row layout preserves sm/md chip sizes.
- **Touch-target audit** (mobile `c303064`) — every interactive control now reaches the design-review 48dp spec: text buttons to minHeight 48 (txnCta, appealBtn ×2, viewBtn, timelineBtn, dispatchBtn, actionBadge, newBtn, retryBtn, ghostBtn, mockBtn, actionBtn, refreshBtn 48×48); pills/tabs to 44 + hitSlop 2 (rolePill, transactions/disputes tabs); ~19 backBtn usages 36×36 + hitSlop 6 = 48 effective; avatar + hitSlop 2. Decorative elements (StatusBadge, icon wraps, checkboxes) untouched as they're not touch targets. Design-review follow-up #6 ✅ DONE.
- **Mobile `StatusBadge` semantic overhaul** — status colors fixed per review: `Funded`/`InProgress` → **blue** (in progress, was gold), `Cancelled`/`Rejected`/`Dismissed` → **neutral gray** (archived, was red), humanized labels ("Awaiting Funding").
- **`docs/missing.md` stale rows fixed** — settlement velocity (rendered, admin.js L706–710), IVR recording retention (`IvrRecordingCleanupService` configurable), telephony cost monitoring (admin.js L715) all marked ✅ DONE.
- **`docs/KOBO_MONEY_MIGRATION_DECISION.md`** — money-column kobo migration decision doc with options, trade-offs, recommendation (Option A), and the ask.
- **`scripts/validate-production-readiness.sh`** — fail-closed cutover validator covering all SECURITY_AUDIT prerequisites (CORS `*`, mock on, OTP mock, JWT ≥ 32, bootstrap default, missing secrets, env guard).

### Follow-ups (open)
1. ~~Primary next-action CTA on dashboard rows~~ ✅ **DONE** (mobile `8667db3`).
2. ~~Rename "Funds in Escrow" → "Active Escrow Value"~~ ✅ **DONE v2** (premise confirmed non-custodial).
3. ~~Slim progress bar on dashboard active rows~~ ✅ **DONE** (mobile `d1e6b6b`, shared `STATUS_PROGRESS` in `utils/transaction.ts`).
4. ~~"Held with licensed partners" microcopy under the hero~~ ✅ **DONE** (mobile `14492b3`).
5. ~~StatusBadge icon-dot pairing~~ ✅ **DONE** (mobile `802e8d2`).
6. ~~Touch-target audit ≥48dp~~ ✅ **DONE** (mobile `c303064`).
6. ~~Wire `BUYER_FEE_BPS`/`SELLER_FEE_BPS` into the money path~~ ✅ **DONE** (snapshotted on `PaymentLink` at creation, 100bps fallback) **+ settlement path** ✅ **DONE** — the escrow release/settlement path (`EscrowService`/`ISettlementService`) now consumes the same config-driven rates: `SettlementService.InitiateSellerPayoutAsync` resolves the seller fee from the linked `PaymentLink.SellerFeeBps` snapshot (fallback: live `SELLER_FEE_BPS` registry rate, clamped 0–10000, 100bps default), deducts it at payout, and `ReleaseFundsAsync`/`AdminReleaseFundsAsync`/`TransactionAutoReleaseService` record the net `Release` ledger entry plus a separate `LedgerEntryType.Fee` entry so actual payout matches quoted `SellerPayout`.
7. **Kobo migration** — awaiting product decision (see `KOBO_MONEY_MIGRATION_DECISION.md`).
8. **Telephony credentials** — set `AfricaTalking__ApiKey` / `Twilio__AuthToken` in prod `.env`.
9. **Run `scripts/validate-production-readiness.sh`** on the real prod env before cutover.

### Commit refs
- mobile `6bc392a` — StatusBadge semantic colors + humanized labels
- mobile (v2) — non-custodial copy corrections (EscrowCreationScreen L184+L335, DashboardScreen hero, TransactionDetail badge)
- mobile `d1e6b6b` — slim lifecycle progress bar on dashboard rows + shared `STATUS_PROGRESS`/`progressFor` in `utils/transaction.ts`
- mobile `adf9776` — detail-screen trust badge → "Active Escrow Value"
- mobile `14492b3` — "Held securely with our licensed banking partners" microcopy under the hero metric
- mobile `802e8d2` — StatusBadge icon-dot pairing (semantic icons per status)
- parent `9c91a9a` — design-review response doc, kobo decision doc, cutover validator, missing.md fixes, SESSION_LOG
- parent `99e5730` — record parent SHA in session log refs
- parent (v2) — design-review response v2 (corrected premise), index.html + web dashboard.js non-custodial copy + metric alignment, MOBILE_UI_IMPLEMENTATION sync, submodule bump

---

## Template (use for future sessions)

### Session YYYY-MM-DD — <short title>
### Completed this session
- ...
### Follow-ups (open)
1. ...
### Commit refs
- parent: `...` · mobile: `...`
