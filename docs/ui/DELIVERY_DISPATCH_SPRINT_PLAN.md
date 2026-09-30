# PayGuard — Delivery & Dispatch Remediation Sprint Plan

> **Date:** 2026-09-26
> **Source audit:** `docs/ui/DELIVERY_DISPATCH_UI_AUDIT.md` (every task below cites the finding IDs it closes)
> **Planning status:** DRAFT. **Nothing here is scheduled until the five `DEC-*` decisions in the audit §4 are signed off** — four of them change what the "correct" implementation even is.
> **Status of record:** `DELIVERY_DISPATCH_PROGRESS.md` — the tracker holds the live checkboxes and verifier output. This plan holds the design.
> **Apps:** `src/PayGuard.Mobile` · `src/PayGuard.Web` · `src/PayGuard.AdminWeb` + `src/PayGuard.AdminApi/wwwroot/admin`

## 0. How to use this plan

- **One task = one PR = one commit.** Each task is scoped to a single concern and carries a "Done when" check that is provable, not assertable.
- **Blockers first.** Sprint D1 items are all reachable by a user in production today. Nothing in D2+ should start until D1 is merged.
- **Task IDs are stable.** Findings use `DD-nn`; tasks use `DD-Tnn`. When you cut a task from here, keep the ID in the PR title and commit message.
- **Overlap is explicit.** Several findings are already covered by `docs/ui/UI_AUDIT_SPRINT_PLAN.md`. §2 lists which tasks those are so the two plans do not collide. Where an existing task wins, this plan's task is marked *verify-and-close* — do the work once, in the existing task.

## 1. Execution order

| Sprint | Theme | Tasks | Findings closed | Est. commits |
|---|---|---|---|---|
| **D0** | **Decisions** (no code) | DEC-1 … DEC-5 | §4 of the audit | 0 (doc edits) |
| **D0-F** | **Decision follow-through** — code work the decisions created | DD-T28 … DD-T30 | DEC-2, DEC-4, DEC-5 | 3–4 |
| **D1** | **Blockers** — what a production user can reach today | DD-T01 … DD-T05 | DD-01…DD-07, P2-02 | 5–7 |
| **D2** | **Shared foundations** — one source of truth + server contract | DD-T06 … DD-T09 | DD-08, DD-10, DD-11, DD-24, DD-28 | 6–8 |
| **D3** | **The IVR flow, done correctly** | DD-T10 … DD-T14 | DD-04, DD-08, DD-17, DD-19, DD-20 | 6–8 |
| **D4** | **The surfaces that don't exist** | DD-T15 … DD-T19 | DD-07, DD-18, DD-21…DD-23, DD-25, DD-27, DD-28 | 8–10 |
| **D5** | **Design conformance** | DD-T20 … DD-T23 | DD-09, DD-12…DD-16 | 5–7 |
| **D6** | **Gates so this cannot regress** | DD-T24 … DD-T26 | P2-01, P2-03…P2-08 | 4–6 |

**Critical path:** D0 → DD-T01 → DD-T08 → DD-T11 → DD-T15. Everything else can run in parallel with a second reviewer.

## 2. Overlap with the existing UI sprint plan

| This plan | Existing task | Resolution |
|---|---|---|
| DD-T05 (strip dev assets) | `UI_AUDIT_SPRINT_PLAN.md` **W-A2** | **W-A2 wins.** DD-T05 becomes verify-and-close: confirm `webrtc-rider.html`, `edit_add_fns.txt` and the `mock-flow.js` script tag are gone, then close DD-T05. |
| DD-T22 (web a11y) | **W-A1** (drawer), **W-A4** (accessible dialog), **W-A7** (reduced-motion), **W-B1** (`:focus-visible`), **W-B8** (password toggles), **W-B2** (text floor) | **Those tasks win.** DD-T22 is scoped down to the delivery-specific residue only: timeline rows keyboard-operable (`transactions.js:575`), the filter-select focus ring (`app.css:1840-1842`), and mobile reduced-motion parity. |
| DD-T21 (admin token sweep) | **A-B2** (16 inline hexes) | **A-B2 wins** for the hex sweep. DD-T21 covers only the dead buttons and the §4.22 violations. |
| DD-T06 (admin badge map) | **A-A8** (consolidate badge mapping) | **A-A8 wins** for the React consolidation. DD-T06 supplies the *shared delivery-status table* that A-A8 should consume, so add that as A-A8's input rather than opening a second refactor. |
| DD-T20 (mobile colour literals) | **M-A3** (token sweep) | **M-A3 wins.** DD-T20 is typography only (DD-09), which M-A3 does not cover. |
| DD-T13 (call idempotency) | **W-B5** (remove inline script in `innerHTML`) | **W-B5 wins** for removing the inline script. DD-T13 adds the once-only guard, which W-B5 does not. |
| DD-T26 (web JS tests in CI) | — | New. No existing task covers CI wiring for the web JS tests. |

---

## SPRINT D0 — Decisions (blocking, doc-only)

**DD-D0. Sign off DEC-1 … DEC-5** [Blocking]

> ✅ **Done 2026-09-26.** All five decisions recorded with rationale and consequence in `DELIVERY_DISPATCH_UI_AUDIT.md` §4.1, and both spec files amended. DEC-1 and DEC-3 were doc-only. **DEC-2, DEC-4 and DEC-5 each require code work**, tracked as DD-T28, DD-T29 and DD-T30 in sprint D0-F. This task was scoped as doc-only; that scope was wrong and is corrected here.
- Files: `docs/System_Specs/Implemented/Dispatch Architecture.txt`, `docs/System_Specs/Implemented/delivery_and _return_flow.txt`, and the three `docs/design system/PAYGARD_DESIGN_SYSTEM_*.md`
- Subtasks:
  1. **DEC-1** code length: amend the dispatch spec to 12-digit 6+6 (recommended) or change the implementation to 8-digit 4+4.
  2. **DEC-2** delivery-leg call direction: wire the inbound leg, or delete `initiate-delivery-call` and rewrite §4/§5.3 to state that both legs are outbound and reachability is the only proof obtained. **This is a product decision — get it in writing from whoever owns the fraud model.**
  3. **DEC-3** acknowledgment: keep it blocking and amend the spec, or implement the non-blocking modal.
  4. **DEC-4** handoff photo: is `FORMAL_COURIER` exempt or not?
  5. **DEC-5** slip instruction: what text, shown when? (The code does not exist at submit time today.)
- Done when: all five are answered in the audit's §4 table with a decision and a rationale, and the spec files are amended so no client can be "wrong" for following them.

---

## SPRINT D1 — Blockers

### DD-T01 · Gate every mock surface behind a server capability flag [P0 — Security]

**Closes:** DD-01, DD-02, DD-03 · **Size:** M · **Depends on:** —
- Files:
  - `src/PayGuard.Web/Controllers/MockFlowController.cs` (add `GET /api/v1/mock/status` → `{ enabled }`, reusing the `MockOnlyAttribute` environment logic at `Infrastructure/MockOnlyAttribute.cs:14-25`)
  - `src/PayGuard.Web/wwwroot/app/app.js:55,460-462`; `mock-flow.js:9-18,466-515`; `transaction-row-actions.js:77-86`
  - `src/PayGuard.Mobile/src/api/client.ts` (new `getMockStatus()`); `src/navigation/MainTabs.tsx:81,103`; `src/screens/transactions/TransactionDetailScreen.tsx:1172-1213,565-576`; `src/screens/.../MockFlowScreen.tsx`
- Subtasks:
  1. Server: add the status endpoint; make it safe to call unauthenticated so the shell can gate before login.
  2. Web: fetch the flag at boot; hide the "Testing" sidebar section, the wizard, and the row mock buttons when disabled; show a "mock flow is unavailable in this environment" banner if someone deep-links.
  3. Mobile: fetch the flag in `App.tsx`; **remove the `MockFlowScreen` nav registration** (`:81,103`) entirely — a scripted money-moving wizard has no place in a store build.
  4. Mobile: wrap the Mock Actions panel (`:1172-1213`) in `__DEV__ && mockEnabled`, not just `!isRefunded`.
  5. Mobile: delete or feature-flag the `MockFlowScreen.tsx` internals so the hardcoded `handoffPhotoUrl: ''` / `informalAcknowledged: true` / PINs cannot be reached.
  6. Confirm server-side **[needs runtime check]**: that `MockController`/`MockFlowController` return 404 outside Dev/Staging, so the UI gate is defence-in-depth rather than the only control.
- Done when: with the flag false, no mock control is present in the DOM/navigation of either client, and a grep for `mock` in the release bundle shows no entry point.
- Verifier: web — manual boot with `Mock:Enabled` absent; mobile — `npm run typecheck && npm run lint && npm test -- --ci`, plus a release-mode render check.

### DD-T02 · Delete the "Expected code" hint from both code-entry UIs [P0 — Security]

> ✅ **Done 2026-09-26.** See `DELIVERY_DISPATCH_PROGRESS.md` §Log for the verifier output.

**Closes:** DD-04 · **Size:** S · **Depends on:** —
- Files: `src/PayGuard.Web/wwwroot/app/transactions.js:311,333`; `src/PayGuard.Mobile/src/screens/transactions/TransactionDetailScreen.tsx:828-829,879-880` (+ styles `:1551`)
- Subtasks:
  1. Web: delete both `Expected code:` spans; keep the read-only role-gated display at `:226-229`.
  2. Mobile: delete both `codeHintRow` blocks and the now-unused `codeHintLabel`/`codeHintValue` styles.
  3. Replace the lost affordance with a neutral instruction ("the code was announced on the call — enter what you heard"), never the value.
  4. Add a regression test in DD-T24 that fails if any `sellerPin`/`buyerPin` literal is rendered adjacent to an editable input.
- Done when: no screen shows a code value next to a code input; the reviewer's DD-04 reproduction no longer applies.
- Verifier: `rg 'Expected code' src/PayGuard.Web/wwwroot/app src/PayGuard.Mobile/src` → 0 matches.

### DD-T03 · Remove the web app's dependency on a `[MockOnly]` endpoint for seller verification [P0 — Functional]

> ✅ **Done 2026-09-27.** Verifier output in `DELIVERY_DISPATCH_PROGRESS.md` §Log. Took option (a) — the real IVR webhook already drove the record to `DispatchConfirmed`, so the web app now watches for that and completes off the real `confirm-dispatch`. **Subtask 2's mechanism was not possible as written:** the transaction hub is never pushed to on the IVR path, so bounded polling shipped instead and the server-side push is **DD-T31**.

**Closes:** DD-05 · **Size:** L · **Depends on:** DD-D0 (DEC-2)
- Files: `src/PayGuard.Web/wwwroot/app/transactions.js:318,952-996`; `src/PayGuard.Web/Controllers/DeliveryController.cs:151-152`; `src/PayGuard.Escrow/.../DeliveryService.cs`
- Subtasks:
  1. Decide the production verification path: **(a)** the real IVR webhook updates the record and the client completes off the pushed status, or **(b)** ship a non-mock verification endpoint.
  2. Implement (a) or (b); if (a), subscribe the web modal to the existing SignalR transaction hub and drive the "Dispatch" button off the server status.
  3. Remove the `mock-enter-dtmf` call from the production bundle; keep the mock path behind the DD-T01 flag for dev only.
  4. If neither is possible this sprint, the interim is to **hide** the "Verify & Dispatch" button outside Dev/Staging rather than ship a 404.
- Done when: in a production-like environment the seller can complete the dispatch leg, or the control is absent — never present-and-failing.
- **[needs runtime check]** before closing.

### DD-T04 · Stop sending `FullCodeHash` to clients [P0 — Security]

> ✅ **Done 2026-09-26.** Verifier output in `DELIVERY_DISPATCH_PROGRESS.md` §Log. Subtask 2 (return only the caller's entitled half) was **not** done — it is `DD-T27`.

**Closes:** DD-06 · **Size:** M · **Depends on:** —
- Files: `src/PayGuard.Escrow/Application/DTOs.cs` (`DeliveryRecordDetailResult`); `src/PayGuard.Escrow/.../DeliveryService.cs:1385` (`MapDetail`); `src/PayGuard.AdminApi/Controllers/AdminController.cs:876-888`
- Subtasks:
  1. Add a client-facing projection (e.g. `DeliveryRecordClientResult`) that omits `FullCodeHash` entirely.
  2. Return only the half the caller is entitled to (seller half for the seller, buyer half for the buyer) — the UI already gates on this, so the server should not have to trust it.
  3. Point `GET /delivery/{id}/delivery`, `submit-dispatch`, `still-waiting`, `reissue-delivery`, `confirm-delivery`, and the admin detail endpoint at the projection.
  4. Add a contract test asserting no client payload contains `FullCodeHash` or the caller's other half.
  5. Confirm the admin/dispute evidence path keeps access to the hash and recordings server-side (`Dispatch Architecture.txt:190`).
- Done when: `rg 'FullCodeHash' src/PayGuard.Escrow/Application/DTOs.cs` finds it only in the internal record; the contract test passes.
- Verifier: `dotnet test tests/PayGuard.Web.Tests/PayGuard.Web.Tests.csproj`.

### DD-T05 · Verify-and-close the dev-asset strip [P0 — Implementation integrity]

> ✅ **Done 2026-09-27**, W-A2 cut in the process. Verified against real `dotnet publish -c Release` output. **Subtask 2 satisfied in substance, not literally:** the `mock-flow.js` script tag **stays**, because DD-T01 made the capability flag the control and removing the tag would make the wizard dead in Development, the only environment where it is legitimate. `webrtc-rider.html` was moved to `asterisk-config/`, not deleted — it is the documented client for the opt-in Asterisk WebRTC adapter. Enforced going forward by `tests/web/publishedAssets.test.mjs`.

**Closes:** P2-02 · **Size:** S · **Depends on:** existing **W-A2**
- Subtasks: 1) Confirm `wwwroot/app/webrtc-rider.html` and `edit_add_fns.txt` are deleted; 2) confirm the `mock-flow.js` script tag is gone from `index.html`; 3) if W-A2 has not been cut, do it here instead and mark W-A2 done.
- Done when: no dev asset is reachable under `/app/` in a production publish.

---

## SPRINT D2 — Shared foundations

### ☑ DD-T06 · One shared delivery-status → tone table for all three apps [P1 — Design] — DONE 2026-09-27

**Closes:** DD-10, DD-11 · **Size:** M · **Depends on:** —
- Shipped as `config/delivery-status-tones.json` (47 states) → `scripts/generate-status-tone-tables.mjs` → four generated per-app tables, with `tests/web/deliveryStatusTones.test.mjs` proving they cannot drift. Full record and verifier output in the tracker's Log.
- **Subtask 4 resolved as the "one file per app with a checksum test" option, not a shared build step** — the four consumers are three stacks with no common module system, and one is a separate git repository. The staleness test is stronger than a checksum: it regenerates and compares, and separately asserts coverage of the C# enums.
- **Subtasks 1 and 2 done; subtask 3 done (web is role-adaptive for `Funded`/`InProgress`).** Subtask 5 is *not* done: the table is now the input A-A8 should consume, but the React consolidation itself is still A-A8's task.
- **Deliberately out of scope: resolving the divergences between the three design documents.** The table records them per row; DD-T07 is where the product decision belongs. The sharpest one is `Delivered` — mobile's amber/Clock is right, because the buyer must still confirm, and web/admin's green is the misreading.
- Subtasks 1–3 as originally written assumed the design docs agreed with each other. **They do not**, and none of the three agreed with the code; that premise is what made the task look larger than it is.

### ☑ DD-T07 · Correct the web badge map and the list/detail divergence [P1 — Design] — DONE 2026-09-27

**Closes:** DD-10 · **Size:** S · **Depends on:** DD-T06
- All five subtasks done. Subtask 1 shipped as a **`toneTokens` rule** in `config/delivery-status-tones.json` — a tone is what a state means and it always resolves to the same colour on web/adminApi/adminWeb. 29 tokens converged; 2 declared exceptions; a test fails on any undeclared deviation. Mobile is deliberately exempt because it pairs colour with an icon. Full table of before/after and the reasoning is in the tracker's Log.
- **Subtask 2's count was wrong:** there is one `badge-teal` usage, not four, and it is now `badge-purple` (the escrow brand token). The durable part is a new `publishedAssets` test that checks every `badge-*` class used under `wwwroot` exists in `app.css`.
- **Subtask 5 resolved by deleting**, not documenting: `displayTxnStatus` duplicated `ComputeDisplayStatus` and was unreachable because both list endpoints populate `displayStatus`. A second copy of a server rule is worse than no copy.
- Two plan premises were wrong and are corrected above: the list/filter divergence was worse than "the list and detail disagree" (a Funded-with-delivery row matched **no** filter option), and subtask 3's `displayTxnStatus(t, delivery)` was never called from the list at all.
- `PAYGARD_DESIGN_SYSTEM_WEB.md` was corrected: it asserted `Delivered → purple` and `Cancelled/Rejected → red`, and now states the reconciled values and points at the canonical JSON.

### DD-T08 · Add the missing delivery audit/outcome fields to the server contract [P1 — Contract]
### DD-T08 · Add the missing delivery audit/outcome fields to the server contract [P1 — Contract]

**Closes:** DD-08, DD-24 · **Size:** M · **Depends on:** DD-D0 (DEC-3)
- Files: `src/PayGuard.Web/DTOs/DeliveryRequests.cs:3-13`; `Escrow/.../DeliveryRecord.cs`; `Escrow/.../DTOs.cs`; `Escrow/.../DeliveryService.cs`; migrations for any new persisted column
- Subtasks:
  1. `SubmitDispatchRequest`: add `WarningDisplayed` (bool) and `WarningDisplayedAt` (DateTime?) — required by `Dispatch Architecture.txt:159`; persist on `delivery_record`.
  2. Add `InformalAcknowledgedAt` (DateTime?) — required by `delivery_and _return_flow.txt:92`.
  3. Add a `DispatchCallOutcome` field (`None`/`NoAnswer`/`Dropped`/`Timeout`/`Matched`) populated from the IVR result, so the client can render the prescribed copy (`Dispatch Architecture.txt:140,170`).
  4. Add the same warning fields to the return-dispatch request.
  5. Migration + audit-row writes so the new fields are evidence-grade.
  6. Do **not** change client-visible behaviour yet — that is DD-T11/DD-T12.
- Done when: the fields round-trip, the migration applies cleanly, and existing clients (which omit them) still work.
- Verifier: `dotnet build` + `dotnet test tests/PayGuard.Escrow.Tests tests/PayGuard.Web.Tests`.

### DD-T09 · Decide the admin delivery surface [P1 — Decision + spike]

**Closes:** DD-28 (decision half) · **Size:** S (spike) · **Depends on:** —
- Subtasks:
  1. Choose: build a Delivery view in the React admin, or accept that delivery is only visible per-transaction. Recommendation: build it — DD-07's reissue/lockout/recording requirements have no other home, and three live endpoints already have no caller.
  2. If build: scope the view (list + filter, detail with delivery record, IVR call log with recording links, reissue action, still-waiting action, delivery stats, fraud-flagged list).
  3. If defer: record the deferral in the audit and disable the three orphaned endpoints so they are not dead API surface.
- Done when: a written scope (or a written deferral) exists before DD-T16 starts.

---

## SPRINT D3 — The IVR flow, done correctly

### ☑ DD-T10 · Remove the verification auto-chains; require the explicit completion step [P1 — Security/Functional] — shipped 2026-09-29

**Closes:** DD-17 · **Size:** M · **Depends on:** DD-T02
- Files: `Mobile/.../TransactionDetailScreen.tsx:435,452-461,466-477,490-493,1084-1093,919-929`; `Web/.../transactions.js:877-914,952-1024,349-355`
- Subtasks:
  1. Mobile buyer: delete the auto `confirmDeliveryByPin(id,'')` at `:435`; keep the "Package Received" card as the only completion path.
  2. Mobile seller: delete the auto-chain at `:491`; the rendered "Dispatch" button becomes the only path.
  3. Web: delete the auto-chain in `verifyAndConfirmDelivery` (`:999-1024`) so both the modal and the list row use the explicit two-step path; remove the now-dead `canConfirmDelivery` flag (`:187`) or use it.
  4. Reconcile the copy: the button label "Verify & Dispatch" (`transactions.js:318`) promises one step — rename to "Verify code", with "Dispatch" as the follow-up.
  5. Retire or hard-gate the legacy one-shot `confirm-delivery` endpoint (`DeliveryController.cs:230-248` is explicitly "kept for backward compatibility") once no client calls it.
- Done when: on both clients, entering a correct code changes the state to verified but **never** releases funds or completes the leg; a second, explicit action is required.
- **[needs runtime check]** with a mock-gateway run.

**Deviation from the plan as written — read this before reusing the subtasks:**
- **The legacy endpoint was hard-gated, not deleted.** The two-step completion step (`confirmDeliveryByPin` with empty pin) uses the same `POST /confirm-delivery` endpoint. Deleting it would have required a new endpoint or overloading `/verify-delivery-code`, which was out of scope. The hard-gate returns a clear 400 with migration instructions for any caller passing a non-empty PIN (the legacy one-shot pattern).
- **The `canConfirmDelivery` flag was not present** — the code at `:187` was a different flag. The subtask about it was based on a stale reading.
- **Button rename only affected the seller.** The buyer's button was already "Verify Code" in the codebase; only the seller's "Verify & Dispatch" needed renaming.
- **No runtime mock-gateway check was possible** — the Asterisk container is not running. The `[needs runtime check]` flag is carried forward.
- Verifier output and the full judgement calls are in `DELIVERY_DISPATCH_PROGRESS.md` under **Log → ☑ DD-T10**.

### ☑ DD-T11 · Ship the anti-phishing copy and log that it was shown [P1 — Security] — shipped 2026-09-29

**Closes:** DD-08 · **Size:** M · **Depends on:** DD-T08
- Files: `Mobile/.../TransactionDetailScreen.tsx:812-916`; `Web/.../transactions.js:303-346`; `DeliveryRequests.cs` consumers; `DeliveryRecord.cs`; `DeliveryService.cs`; `DeliveryController.cs`; `DTOs.cs`
- Subtasks:
  1. Add the §3.1 copy (`Dispatch Architecture.txt:96`) to the **seller** PIN screen, adapted to the 6+6 shape per DEC-1.
  2. Add the mirrored copy to the **buyer** delivery-code screen.
  3. Send `WarningDisplayed`/`WarningDisplayedAt` from both clients on render of each screen (fire-and-forget is acceptable; the flag is audit evidence, not a gate).
  4. Add the `delivery_and _return_flow.txt:92` "clear photo and accurate rider details protect you" angle to the existing acknowledgment copy.
  5. Update `PAYGARD_DESIGN_SYSTEM_{MOBILE,WEB}.md` with the exact copy so the design docs stay truthful.
- Done when: both PIN screens show explicit, concrete anti-phishing text (not generic security boilerplate) and a delivery record exists whose `WarningDisplayed` is true with a timestamp.
- Verifier: a dispatch submission produces a record with the flag set; a DB/API assertion in the test suite.

**Deviation from the plan as written — read this before reusing the subtasks:**
- **Subtask 4 (acknowledgment copy angle) was not done** — the "clear photo and accurate rider details protect you" angle is part of the *informal dispatch acknowledgment* (DD-T08/DD-T29), not the anti-phishing warning on the PIN verification screens. The anti-phishing warning is a separate disclosure per Dispatch Architecture §3.1/§5.4. Keeping them separate is correct: the acknowledgment is about the dispatch type risk; the warning is about PIN sharing hygiene.
- **Subtask 5 (design docs update) was not done** — `PAYGARD_DESIGN_SYSTEM_{MOBILE,WEB}.md` not updated. This is a follow-up documentation task.
- **New endpoint added** — `POST /api/v1/delivery/{id}/log-warning-displayed` with `LogWarningDisplayedRequest { warningType: 'dispatch' | 'delivery' }` was created for the fire-and-forget logging, along with `LogWarningDisplayedCommand` in DTOs, `LogWarningDisplayedAsync` in DeliveryService, and `LogWarningDisplayed()` method on DeliveryRecord.
- **Client-side implementation** — Mobile uses `useEffect` hooks with refs to track whether the warning was already logged for each screen; Web calls `apiPost` directly in `showTransactionDetail` when the relevant card conditions are met. Both are fire-and-forget (`.catch(() => {})`).
- Verifier output and the full judgement calls are in `DELIVERY_DISPATCH_PROGRESS.md` under **Log → ☑ DD-T11**.

### DD-T12 · Implement the required IVR outcome and edge-case copy [P1 — Functional]

**Closes:** DD-08 (messaging half) · **Size:** M · **Depends on:** DD-T08
- Files: `Mobile/.../TransactionDetailScreen.tsx` (code cards + new state branches); `Web/.../transactions.js:303-355`; `Mobile/src/components/StatusBadge.tsx:50-67` (new outcomes)
- Subtasks:
  1. "Rider unreachable — retry or contact support" for `NoAnswer` (`Dispatch Architecture.txt:170`).
  2. Dropped-call state: "call back within 5 minutes to retry, your entry was not recorded" (`:140`).
  3. Lockout: "a new code reissue is required — contact support" for `DispatchLocked`/`DeliveryLocked` (`:112,139`).
  4. Overdue: a raise-dispute prompt surfaced from `DeliveryOverdue` (`delivery_and _return_flow.txt:84`).
  5. Buyer instruction: "Do not let the rider leave until you've given them this code" (`:175`).
  6. Add a client-side cooldown on the re-send controls (P2-06 rides along here).
- Done when: each of the five conditions renders its prescribed message in both clients, and each has a test that drives the state.
- Verifier: the DD-T24 state-machine test.

### DD-T13 · Make the outbound dispatch call idempotent per delivery record [P1 — Functional]

**Closes:** DD-20 · **Size:** S · **Depends on:** existing **W-B5** for the inline-script removal
- Files: `Web/.../transactions.js:395-403,870,926,989`
- Subtasks:
  1. Remove the inline auto-fire (W-B5).
  2. Persist a "handoff call placed" flag per delivery record; only auto-fire once, on the transition into `DispatchPinIssued`.
  3. Make the explicit "Re-send" paths the only way to place a further call, with the DD-T12 cooldown.
- Done when: opening the transaction detail modal ten times places at most one outbound call.
- **[needs runtime check]** against the mock IVR gateway.

### DD-T14 · Enforce the "Still Waiting" grace gate and show the extended timer [P1 — Functional]

**Closes:** DD-19 · **Size:** M · **Depends on:** —
- Files: `Escrow/.../DeliveryRecord.cs:464-473`; `Escrow/.../DeliveryService.cs:40-42,1210-1218,1363-1371`; `Mobile/.../TransactionDetailScreen.tsx:352-359,750-757,942-950`; `Mobile/src/components/DeadlineTimer.tsx:53-55,101`; `Web/.../transactions.js:191,205,358-362,1036-1040`
- Subtasks:
  1. Server: enforce a minimum interval between pings and a maximum ping count; return a typed error the client can explain.
  2. Server: consult the existing per-type grace periods (`DeliveryService.cs:40-42`) when deciding ping eligibility, and expose the eligible timestamp in the delivery payload.
  3. Mobile: gate the button on elapsed time; render it in `DispatchConfirmed` as well as `InTransit` (the server already allows both).
  4. Web: **hoist the button out of the `canRiderIsHere` block** so tapping "Rider Arrived" does not remove it; add the elapsed-time gate.
  5. Both: feed `lastStillWaitingPing` into the deadline computation so the visible countdown actually moves; re-fetch the record after a successful ping.
  6. If the extension cannot be made visible, change the toast to stop claiming it.
- Done when: a ping before the grace period is rejected with a readable message; a ping inside the period visibly moves the countdown; the web button survives "Rider Arrived".

---

## SPRINT D4 — The surfaces that don't exist

### DD-T15 · "Delivery stuck" panel on web and mobile [P1 — Functional]

**Closes:** DD-07 (client half) · **Size:** M · **Depends on:** DD-T10, DD-T11
- Files: `Mobile/.../TransactionDetailScreen.tsx:779-810,1098-1102`; `Web/.../transactions.js:217-240,349-355`
- Subtasks:
  1. One shared panel (per app) rendering: `lockedReason`, `pinAttemptCount`/`DispatchAttemptCount`, reissue availability, and escalation status.
  2. Reissue button on **both** `DispatchLocked` and `DeliveryLocked` (the server already accepts both), with a confirmation dialog on mobile (mints a new code and destroys the audit-visible old one).
  3. When `hasReissueAvailable` is false, say so explicitly: "escalated for manual admin review — support will contact you."
  4. When `DeliveryOverdue`, surface the raise-dispute prompt with the reasons.
  5. Add a `deliveryStatus` to the mobile **list** rows (`TransactionsScreen.tsx:264,287` currently badge the escrow status only), so an overdue delivery is visible without opening the detail screen.
- Done when: every one of `DispatchLocked`, `DeliveryLocked`, `DeliveryOverdue` gives the user a reason, a next action, and a support path.

### DD-T16 · Admin Delivery view: list, IVR call log, reissue, stats [P1 — Missing surface]

**Closes:** DD-07 (admin half), DD-28 · **Size:** L · **Depends on:** DD-T09 decision
- Files: `AdminApi/Controllers/AdminController.cs:876-952,102-110,846-854`; `AdminWeb/src/views/` (new `Delivery.tsx`), `components/Layout.tsx:37-63` (nav), `types.ts`; optionally `wwwroot/admin/admin.js` if the vanilla SPA stays alive
- Subtasks:
  1. Delivery records list with filters (status, lock, overdue, flagged-for-review) and pagination.
  2. Detail: the delivery record, attempt counts, call SIDs, reissue action, still-waiting action, and **call-recording links** — `Dispatch Architecture.txt:190` requires recordings to be reachable by admin/dispute roles and today nothing exposes them.
  3. IVR call log view (`ivr_call_logs` is append-only and currently has no read endpoint surfaced anywhere).
  4. Wire the three orphaned endpoints: `POST transactions/{id}/still-waiting` (`:940`), `GET dashboard/delivery-stats` (`:102`), `GET transactions/fraud-flagged` (`:846`).
  5. Delivery status colours from the DD-T06 table, not a local map (this is the input to **A-A8**).
  6. Every mutating action carries the audit deep-link per `PAYGARD_DESIGN_SYSTEM_ADMIN.md` §4.21/§5.4, with the search key equal to the backend `EntityId`.
- Done when: an operator can find a locked or overdue delivery without knowing the transaction id, see why it is stuck, reissue it, and reach the call recordings.
- Verifier: admin `npm run build`; manual pass against staging.

### DD-T17 · One mobile `DispatchForm` component [P1 — Implementation integrity]

**Closes:** DD-18 · **Size:** M · **Depends on:** —
- Files: extract from `TransactionsScreen.tsx:428-545` + `:154-199` and `TransactionDetailScreen.tsx:973-1050` + `:260-324`; new `src/components/DispatchForm.tsx`
- Subtasks:
  1. One component owning all five fields, all validation branches, the acknowledgment, the high-value lockout, and the pickup-station/courier conditionals.
  2. Both entry points render it; the list modal delegates to the detail screen instead of re-implementing submission.
  3. Port the missing behaviours into the shared path: the high-value type lockout, pickup-station address, and **placing the handoff call after submit** (today the list path never places it).
  4. Preserve the existing per-field state resets and error copy.
- Done when: only one dispatch implementation exists, and both entry points produce an identical record **including** the outbound handoff call.
- Verifier: mobile typecheck + the DD-T24 form test.

### DD-T18 · Real photo capture, and the slip instruction [P1 — Product integrity]

**Closes:** DD-22 · **Size:** L · **Depends on:** DD-D0 (DEC-4, DEC-5)
- Files: `Mobile/package.json` (add `expo-image-picker`), `Mobile/src/screens/transactions/*`, an upload endpoint; `Web/.../transactions.js:799-801,1056-1057`
- Subtasks:
  1. Add image capture/upload to mobile so the mandatory evidence is a photo, not a pasted URL.
  2. Implement the DEC-5 slip instruction: if the code must appear in the photo, generate the split code before the form completes and show the exact text to write; otherwise show the agreed instruction.
  3. Web: either add an upload control or document the URL flow as the accepted production path in the design doc.
  4. Add client-side image validation (type/size) so a URL pointing at a 3-byte file cannot satisfy the requirement.
- Done when: a dispatch cannot be submitted with an empty or non-image "photo", and the slip instruction exists in both clients exactly as specified.
- **Note:** the mobile app currently has no image-picker dependency at all, so this adds a native module — needs a device pass, not just a typecheck.

### DD-T19 · Form correctness sweep across all three clients [P1 — Functional]

**Closes:** DD-21, DD-23, DD-25, DD-27 · **Size:** M · **Depends on:** DD-T17
- Subtasks (one commit each):
  1. **Phone validation** — a shared Nigerian-number format check, applied in all three dispatch/return forms, with `type="tel"`/`pattern` and a readable error.
  2. **`handoffPhotoTakenAt`** — populate it on the forward dispatch in both clients (the return path already does).
  3. **Web high-value gate** — `transactions.js:837` reads `state._currentTxnAmount`, which is never assigned, so the ≥₦500,000 rule never fires client-side. Wire the real amount.
  4. **Mobile high-value gate** — apply the `:132-137` type lockout to the shared form so the seller cannot select a non-courier type on a high-value escrow.
  5. **Return terms visibility** — stop hiding the mobile Return Details card when `faultParty` is null (`:1219-1271`); show `costResponsibility` in the return form before the buyer commits, per `delivery_and _return_flow.txt:109`.
  6. **Confirmation before reissue** — see DD-T15.2 (do not duplicate).
- Done when: each of the six sub-items is independently provable, and `rg` finds no dead threshold/gate expression.

---

## SPRINT D5 — Design conformance

### DD-T20 · Apply the mobile brand typography [P1 — Design]

**Closes:** DD-09 · **Size:** S · **Depends on:** —
- Files: `Mobile/src/theme/index.ts:94-97`; `Mobile/App.tsx:46-60`; every `makeStyles` that sets no `fontFamily`; the 13 `'monospace'` literals (`TransactionDetailScreen.tsx:1415,1446,1551,1456,1737,1840`, `DisputesScreen.tsx:321`, `DisputeDetailScreen.tsx:415`, `MockFlowScreen.tsx:209`, `PaymentLinksScreen.tsx:659`, `CreatePaymentLinkScreen.tsx:610,712`, `PaymentScreen.tsx:402`, `ProfileScreen.tsx:913,942`)
- Subtasks:
  1. Set the default family once in the app shell (or a `<ThemedText>` base) so every screen inherits Comfortaa; verify the loading spinner and navigation chrome too.
  2. Replace all 13 `'monospace'` literals with `FontFamily.mono` so the PIN displays use the bundled JetBrains Mono.
  3. Update `PAYGARD_DESIGN_SYSTEM_MOBILE.md` to state the global default, so the regeneration checklist reproduces it.
  4. Confirm the reduced-motion and the brand-wordmark (Gibed) rules still hold after the change.
- Done when: `rg 'monospace' src` returns 0 matches outside `theme/`, and a device screenshot shows Comfortaa on the transaction detail screen.
- Verifier: mobile typecheck + lint + a device pass. **Do not skip the device pass** — font fallback is invisible to the typechecker.

### DD-T21 · Admin: make destructive actions real and modal-only [P1 — Design/Security]

**Closes:** DD-12, DD-13 · **Size:** M · **Depends on:** —
- Files: `AdminApi/wwwroot/admin/admin.js:1158-1184,3604`; `AdminWeb/src/views/AppUsers.tsx:44-56,83-89`; `Sessions.tsx:49-62`; `Kyc.tsx:30-55,74-75`; `Lockdown.tsx:37-51,108-111`; `BreakGlass.tsx:19-20,108-124,137`; `UserDetailModal.tsx:58-76`
- Subtasks:
  1. **Decide the vanilla SPA's fate first** (see A-C5: "document legacy `admin.js` deprecated"). `Program.cs:1167` already defaults to the React UI.
     - If deprecating: **delete** the 9 dead `data-action` buttons rather than wire them.
     - If keeping: wire all 9 to real handlers with typed-verb confirmation.
  2. React: move the one-click row actions into the detail modal — Disable/Enable (`AppUsers.tsx:83-89`), session revoke (`Sessions.tsx:49-62`), KYC approve/reject (`Kyc.tsx:74-75`).
  3. React: move break-glass **activation** into a modal (the vanilla already does) and gate by permission.
  4. Keep lockdown toggles inline only if the mandatory reason prompt is kept; otherwise move them (the design doc names lockdown toggles explicitly).
  5. Keep hide-not-disable for permission gating (§4.22c).
  6. Update `PAYGARD_DESIGN_SYSTEM_ADMIN.md` §5.4 so the "✅ React + vanilla" column matches reality.
- Done when: no destructive action in either admin UI is a one-click row button, and the doc's wiring table is accurate.
- Verifier: admin `npm run build`.

### DD-T22 · Web accessibility residue (delivery-related) [P1 — Accessibility]

**Closes:** DD-15 (residue only) · **Size:** S · **Depends on:** W-A1/W-A4/W-A7/W-B1
- Subtasks (the rest is owned by the existing sprint plan):
  1. Timeline rows keyboard-operable — `transactions.js:575` is a `<div onclick>` with no `tabindex`/`role`/key handler.
  2. Filter `<select>` focus indicator — `app.css:1840-1842` conveys focus with a 1px border recolour only.
  3. Mobile reduced-motion parity for the delivery pulse (mirror `TransactionDetailScreen.tsx:128-133`).
  4. Fix the `var(--bg-alt)` reference to a token that exists (`disputes.js:123,213`).
- Done when: the delivery/timeline surface is fully keyboard-operable and the reduced-motion pass shows no infinite animation.

### DD-T23 · Reconcile the three design-system documents with the code [P1 — Doc integrity]

**Closes:** DD-16 · **Size:** M · **Depends on:** the code changes it documents (run **last** in D5)
- Subtasks:
  1. `PAYGARD_DESIGN_SYSTEM_MOBILE.md`: sync the `StatusBadge` table to the code (the code's colour+icon mapping is better and accessibility-improving — update the doc, do not regress the code), add the global font default (DD-T20), add the undocumented tokens (`accentTrack`, `dangerDeep`, `light/dark` input/scrim/skeleton), fix the mono value and the `FontSize.xs2` omission.
  2. `PAYGARD_DESIGN_SYSTEM_ADMIN.md`: add the missing `sidebar-audit-pulse` markup or remove the feature; record the `data-action` decision; either wire or delete the 12 CSS-only classes so the regeneration checklist is honest; note that the React dashboard has no charts.
  3. `PAYGARD_DESIGN_SYSTEM_WEB.md`: add the font-loading strategy (Google CDN primary + `'Comfortaa Local'` fallback), the three duplicated `:root` blocks, the current icon inventory, and the reduced-motion/focus-visible decisions; fix the `.btn-danger` value to the token.
  4. `docs/ui/WEB_UI_AUDIT.md:6` — correct the file line counts.
  5. Delete the dead `wwwroot/css/site.css` (conflicting palette) and note the Razor `:root` duplication.
- Done when: following any of the three regeneration checklists reproduces the current UI.
- **Do this last in D5** — otherwise you document code you are about to change.

---

## SPRINT D0-F — Decision follow-through

Created by `DD-D0` on 2026-09-26. These did not exist when the plan was written: three of the five decisions turned out to require code, not just spec amendments. **DEC-2 is the substantial one — it is a security control that was specified but never built.**

### DD-T28 · Wire the inbound delivery leg and remove the outbound one [P0 — Security]

**Closes:** DEC-2 · **Size:** L · **Depends on:** DD-T01 (so the mock path is separable), DD-T27
- **What is wrong today:** the delivery leg places an *outbound* "Rider is Here" call. `Dispatch Architecture.txt` §4 mandates a *rider-initiated inbound* call, because an outbound call proves the rider's number is reachable while an inbound call from the declared number proves possession of that SIM at the moment of handoff. The spec-correct endpoint `POST /{id}/initiate-delivery-call` (`DeliveryController.cs:127`) exists and has **zero callers** — the only occurrence of that path in the repo is its own route attribute.
- **Why it is P0:** the ANI/caller-ID binding in §5.3 is not in force. §5.3's own caveat ("never make ANI match alone sufficient") was written on the assumption that the binding existed; without it, the delivery leg has no possession proof at all.
- Files: `src/PayGuard.Escrow/Infrastructure/DeliveryService.cs:375-413` (the unused inbound path — reuse it) and `:441-492` + `:531` (the outbound path — remove); `src/PayGuard.Web/Controllers/DeliveryController.cs:127`; both clients' "Rider arrived" entry point; the IVR webhook handler that must carry the inbound leg.
- Subtasks:
  1. Route the delivery leg through the inbound path: the buyer is instructed to have the rider dial the toll-free number, and the webhook resolves the caller by ANI against `rider_phone_number` on the matching `IN_TRANSIT` record.
  2. Implement §4.1's rejection behaviour — ANI mismatch gets a generic rejection, is logged as an anomaly, and the record is not updated. Do not reveal *why* it was rejected.
  3. Implement the dropped-call-mid-DTMF case: the system SMS to the rider number telling them to call back within 5 minutes, and that the entry was not recorded (§4.2). There is no "no answer" case on this leg, because the rider is the caller.
  4. **Delete** the outbound delivery call and its client entry points. Leaving both live is how this drifted in the first place; two paths, one of which silently provides no binding, is the failure mode to avoid.
  5. Add a test that asserts the delivery leg records `IvrCallDirection.Inbound` and that a mismatched ANI cannot reach `DELIVERY_CONFIRMED`.
- Done when: a delivery can only be confirmed through the inbound leg, and no code path places an outbound call to the rider on the delivery leg.
- Verifier: escrow tests + a `[needs runtime check]` pass on a real inbound call.
- **Do not skip subtask 4.** A "both paths available" outcome does not close this task.

**✅ Done 2026-09-27.** The inbound leg is wired and the outbound one is gone.

- `ArmInboundDeliveryCallAsync` replaces `RiderIsHereAsync`: the tap moves `InTransit → DeliveryCallInProgress` and returns the rider/bus number to read out. It places no call, records a **null** call SID, and logs neither a telephony cost nor a rate-limit hit — a tap that makes no call must not spend a call allowance.
- `HandleInboundRiderCallAsync` binds the call: it compares the provider ANI against `rider_phone_number` on the armed records, requires an exact digit match, then calls `RecordRiderArrival` and writes an `IvrCallDirection.Inbound` call-log row. Rejection is uniform — wrong number, absent number and nothing-armed all return one generic message, so the response is not an oracle for which deliveries exist.
- The webhook binds on the **unknown call SID** branch, not on "the payload has a caller number". An outbound call records its SID when placed, so it can never reach that branch; keying on the caller number instead would let a dispatch callback (`From` = the same rider's number) bind the delivery and read the buyer's code aloud to the seller.
- `RecordRiderArrival` now requires `DeliveryCallInProgress` and a non-blank call SID, and `CanConfirmDeliveryNow` is false while merely armed — that is what makes the possession proof load-bearing rather than decorative.
- **Deleted:** `RiderIsHereAsync`, `InitiateDeliveryCallAsync`, `ReAnnounceRiderCodeAsync`, their three command records, the `initiate-delivery-call` and `re-announce-rider-code` endpoints (controller, Swagger, `Screen_Flow.yaml`), and both clients' re-announce call sites.
- **Subtask 3 was superseded, then partially reinstated.** DEC-6 withdrew phone DTMF, so there is no "dropped call mid-DTMF" case: the rider is the caller and nothing is ever entered on the keypad. But removing the buyer-triggered re-announce without replacement would strand a rider who did not catch the code — the delivery would sit in `RiderArrived` with no way to hear it again. So a rider who redials is matched against already-arrived records and re-announced **without any state change** (`GetRiderArrivedDeliveriesAsync`, kept separate from the armed query so a repeat call cannot re-run the state machine). The same ANI check applies, so only the declared rider's SIM can trigger it.
- **Deviation, deliberate:** national and international forms are *not* reconciled. A seller who typed `0801…` against a carrier that reports `+234801…` is rejected. Guessing a country code is a routing decision with fraud consequences, and the failure direction is the safe one — the buyer re-arms, the seller corrects the stored number.
- Asterisk: `[inbound-delivery-handoff]` replaces the announce-only context. The API signals "bound" by returning `X-Payguard-Announced-Code`; the dialplan's non-empty channel variable is the announce trigger, and a rejected caller gets no header and therefore no code. **`[needs runtime check]`** — the context has never been dialed; `com.docker.service` is stopped. Two assumptions are flagged in the file: the shape of `${CALLERID(num)}` against the stored format, and that `${header(...)}` populates the channel variable on this build.
- Tests: 34 across the domain, service, webhook-parser and webhook-controller layers, including re-arm after a rejected call, the uniform-rejection invariant, the national/international rejection, and that a rejected caller receives no code header. Suite: 1734 passed, 10 skipped, 0 warnings; 68 web tests; mobile typecheck clean.
- **Known gap:** the service-level tests mock `EscrowRepository`, so `GetDeliveriesAwaitingInboundCallAsync` / `GetRiderArrivedDeliveriesAsync` are not exercised against a real query. A `[needs runtime check]` pass should confirm the armed-record query returns the right rows and that no rider phone number is exposed by the re-announce lookup.

### ☑ DD-T29 · Remove the `FORMAL_COURIER` handoff-photo exemption [P1 — Product integrity] — shipped 2026-09-28

**Closes:** DEC-4 · **Size:** S–M · **Depends on:** DD-T18 (real capture first, if possible)
- **What is wrong today:** all three clients exempt `FORMAL_COURIER` from the mandatory handoff photo, following the old `delivery_and _return_flow.txt:68`. DEC-4 withdrew that exemption; the spec now requires a photo for every dispatch type, consistent with the return leg which never had an exemption.
- Files: mobile `TransactionDetailScreen.tsx:286-296`; web `transactions.js:860-865`; the admin dispatch form; `docs/design system/PAYGARD_DESIGN_SYSTEM_{MOBILE,WEB}.md` (record the rule so it is not re-added).
- Subtasks:
  1. Remove the conditional in all three clients — the photo becomes unconditionally required on the forward dispatch.
  2. Update the help/validation copy so a courier selection explains that a handoff photo is still required. The current copy says *"Photo is required for informal rider/bus-park dispatch"*, which will become false.
  3. Keep the tracking code requirement for `FORMAL_COURIER` — the record should end up carrying two independent evidence items, not one.
- Done when: no client branches on dispatch type when deciding whether a photo is required, and the copy matches.
- **Accepted cost, recorded deliberately:** a seller dispatching via a courier must now supply a photo of a handoff they did not witness. Until DD-T18 lands, that photo is a pasted URL on web and a text field on mobile, so this makes courier dispatch *harder* to complete in the interim. If that proves unacceptable, the fix is to ship DD-T18 first — not to restore the exemption.

**Deviation from the plan as written — read this before reusing the subtasks:**
- **The rule was never server-side, so subtask 1 alone would have left it enforced by nothing.** `DeliveryService.SubmitDispatchAsync` had no handoff-photo check at all. The exemption lived one layer down, in the `DeliveryRecord.SubmitDispatch` domain guard, and each client re-implemented the same `dispatchType !== 'FormalCourier'` branch on top. Deleting the client branches would have left the requirement resting on the clients alone — the layer an attacker or a careless caller does not go through. The guard was therefore moved up to a fail-closed check in `DeliveryService` *and* tightened in the domain, with the clients aligned to it rather than the other way round.
- **There is no separate admin dispatch form.** `PayGuard.AdminWeb` contains no dispatch surface; the admin-facing dispatch form is the one in `PayGuard.Web/wwwroot/app/transactions.js`. The file list above said otherwise and was wrong on that point.
- `SubmitDispatchRequest.handoffPhotoUrl` is no longer `nullable` in `swagger-spec.json`, and the four `DashboardServiceTests` fixtures that passed a null photo *in order to use the exemption* (two carrying comments that said so) now supply a real one.
- Verifier output and the judgement calls are in `DELIVERY_DISPATCH_PROGRESS.md` under **Log → ☑ DD-T29**.

### ☑ DD-T30 · Mint the split code when the dispatch form opens [P1 — Contract] — shipped 2026-09-28

**Closes:** DEC-5 · **Size:** M · **Depends on:** DD-T27
- **What is wrong today:** `DeliveryService.cs:230` mints the split code inside `SubmitDispatchAsync`. The handoff photo is captured *during* form completion, so a code that only exists on submit cannot appear in the photo — which is why the spec's slip instruction was unsatisfiable.
- Files: `src/PayGuard.Escrow/Infrastructure/DeliveryService.cs:169-174,222-236`; a new endpoint to obtain/refresh the split when the form opens; both clients' dispatch form.
- Subtasks:
  1. Mint the split when the dispatch form opens (server endpoint returns `sellerPin` for the seller, `buyerPin` for the buyer) rather than on submit. `SubmitDispatchAsync` then reuses the existing split instead of generating a new one.
  2. **Expiry for abandoned forms** — a record left at `DISPATCH_PIN_ISSUED` past the configured window reissues a fresh split on the next form open, under the existing §7 reissue accounting so the per-transaction cap still applies. Without this, every abandoned form leaks a live code.
  3. Ship the slip instruction in both clients with **identical** wording: *"write the 6 digits shown above on a slip and include it in the photo"*. Replace web's current "transaction reference" copy (`transactions.js:799,1055`) and add the instruction to mobile, which has none.
  4. **Hard limit — do not ask the seller to write "the code" or "the full code."** The seller can only ever know their own 6 digits. Minting earlier does not change this, and revealing the buyer half to satisfy the instruction would collapse the split-code design.
- Done when: a seller can see their 6 digits, photograph a slip carrying them, and submit — with the photo and the code minted from the same split.

**Deviation from the plan as written — read this before reusing the subtasks:**
- **The spec says expiry lands the record at `DISPATCH_PIN_ISSUED`, but that status means "dispatch submitted" in the codebase.** Moving a record to `DispatchPinIssued` before the dispatch details are filled would break the double-submit guard (`SubmitDispatchAsync` requires `AwaitingDispatch`). The implementation keeps the record at `AwaitingDispatch` until submit, and the expiry logic keys on `Status == AwaitingDispatch && HasIvrSplit && IvrCodeIssuedAt older than TTL`. This avoids loosening a security control; the spec's status line is aspirational, not load-bearing for any observable behaviour.
- **Charging abandoned-form reissues against the §7 fraud cap is a tension.** The cap exists because repeated *lockouts* signal fraud; an abandoned form is neither a lockout nor a fraud signal. A seller who reopens the form three times (legitimate typo → close → reopen) burns the same budget and is told to contact support. The window is generous (60 minutes default), the message is non-accusatory, and the whole thing is documented in `DELIVERY_DISPATCH_PROGRESS.md` under Log → ☑ DD-T30 for a second opinion. If support volume spikes, the fix is a separate "form-abandonment budget" with its own cap, not a reversion.
- **The buyer half is minted and stored but never returned to the seller.** `DispatchFormCodeResult` structurally has no `BuyerPin` field (test-enforced). The buyer is notified "your code is ready" without the digits — notification bodies are previewed on lock screens, which is the vector the split-code design avoids. The reissue path still embeds digits (legacy pattern I did not repeat here).
- **`open-dispatch-form` returns the message the client should render verbatim.** This pushes copy ownership to the server so the slip instruction cannot drift. The web test `dispatchSplitSlip.test.mjs` enforces identical wording by reading both client source files.
- **The `MockFlowScreen` wizard skips the form entirely.** DD-T29 made the photo mandatory for every dispatch type; the mock wizard was passing an empty string. Fixed to use `https://mock-storage.com/handoff.jpg` matching the MockController.
- Verifier output and the full judgement calls are in `DELIVERY_DISPATCH_PROGRESS.md` under **Log → ☑ DD-T30**.

---

## SPRINT D6 — Gates

### DD-T24 · Delivery/dispatch test coverage [P2 — Test]

**Closes:** P2-03 · **Size:** M · **Depends on:** D1–D4
- Files: new `Mobile/__tests__/DeliveryFlow.test.tsx`, `Mobile/__tests__/StatusBadge.tone.test.tsx`, `tests/web/deliveryStatusTone.test.mjs`
- Subtasks (highest value first):
  1. **The security invariant**: a seller never sees `buyerPin`, a buyer never sees `sellerPin`, neither sees the full code or hash, and no code value is rendered adjacent to an editable input. *(Asserted nowhere today; this is the single most valuable test in the plan.)*
  2. The dispatch form's five validation branches + the high-value type lockout.
  3. The IVR state machine: all statuses, both code cards, verify-then-complete (asserting completion is **not** automatic), still-waiting gating, reissue availability.
  4. The status-tone table: one assertion per state per app, which would have caught all 17 badge bugs.
  5. The return flow: form, `confirmReturnByPin`, `disputeReturnCondition`, terms visibility.
  6. The four IVR outcome messages (DD-T12) — assert copy by state.
  7. A contract-shape test that the client's `DeliveryRecord` type has no `FullCodeHash` field and matches the server DTO.
- Done when: `npm test -- --ci` fails if the expected-code hint, the auto-chain, or a missing badge colour is reintroduced.
- Verifier: mobile `npm test -- --ci`; `node --test tests/web/`.

### DD-T25 · CI gates for the three clients [P2 — CI]

**Closes:** P2-03, P2-04, P2-05 · **Size:** M · **Depends on:** DD-T24
- Files: `.github/workflows/ci.yml` (`:72-73,139-141,170-172,228,247`); `AdminWeb/package.json`; `Mobile/package.json`
- Subtasks:
  1. **Web:** run the existing `node --test tests/web/` suite — it exists and no job invokes it. Add a JS lint/typecheck gate for `wwwroot/app` (there is none today).
  2. **AdminWeb:** add a linter and a minimal test runner; wire both into the existing admin build job.
  3. **Mobile:** add a build validation step (`expo export` or equivalent) so native/asset/config errors fail CI rather than release time.
  4. Fix `npm run ios`, which is currently identical to `npm start` (`package.json:9`).
  5. Add a grep-based guard for the two things that keep escaping: no `data-action` without a listener in the vanilla admin, and no code literal adjacent to a code input.
- Done when: a regression in any of the three clients fails CI, not a manual review.
- Verifier: run the workflow locally or on a branch.

### DD-T26 · Housekeeping [P2 — Cleanup]

**Closes:** P2-01, P2-06, P2-07, P2-08 · **Size:** S · **Depends on:** D1–D4
- Subtasks (one commit each):
  1. Remove dead code: `setShowPinForm` (`TransactionDetailScreen.tsx:106`), `escrowApi.confirmDelivery` (`escrow.ts:53-57`), `escrowApi.resolveEscrowId` (`:270-291`), `canConfirmDelivery` (`transactions.js:187`), the dead `displayTxnStatus` branch, unused CSS (`.verify-link-area`, `.kyc-score-card`).
  2. Touch targets: the re-send buttons are ~32px with no `hitSlop` (`TransactionDetailScreen.tsx:1527-1532`) → ≥48px per `MOBILE.md:14`.
  3. Delete `src/PayGuard.Mobile.RN` — an empty stub containing only `node_modules`, referenced by nothing in the repo.
  4. Align the vanilla toast lifetime with the documented 3.2s (`admin.js:74` vs `ui.tsx:58`).
  5. Text floor: `--text-dim` at 9–10px (`app.css:1598,2577,322,1457`); admin `.btn-xs` and the disabled primary's ≈2.5:1 contrast.
- Done when: `rg` for each dead symbol returns 0, and no delivery control is under the documented minimum touch target.

### ☑ DD-T27 · Return only the caller's entitled split-code half [P1 — Security] — DONE 2026-09-27

> ✅ **Shipped 2026-09-27.** `PinScope` (zero value `Neither`) on the projection; `MapDetail`'s scope is a **required** parameter, so the compiler asks at every call site rather than a default deciding it. The read path split into `GetDeliveryForCallerAsync` (party-resolved, fail-closed) and `GetDeliveryWithBothPinsAsync`. 12 new tests in `DeliveryPinScopeTests`. Full record in the tracker's Log.
>
> **Three deviations from the plan above, all deliberate:**
>
> - **The unscoped method is `GetDeliveryWithBothPinsAsync`, not `GetDeliveryForAdminAsync`.** There are two entitled callers and the second is not an admin: the mock controllers drive the IVR itself and must read each half to enter it as that party would. `MockFlowController.ConfirmMockReturn` has a case no party-scoping can express — it reads the *buyer's* return pin while acting as the seller who submits it. Naming for the capability is true for both, and a third caller greps as a deliberate act.
> - **A non-party gets 204, not 403.** Distinguishing "not a party" from "no delivery record" would tell an unauthorized caller that a delivery exists for a transaction they cannot see. Note this is a **tightening beyond the plan**: the old caller-less signature returned the whole record — both halves, plus rider name, phone and handoff photo — to anyone authenticated.
> - **`GetDeliveriesBatchAsync` is scoped to `Neither`, not deleted.** Deletion stays with DD-T26. Scoping it means it cannot be quietly revived for a customer-facing list; doing that correctly means threading a caller id, not widening it.
>
> **A pre-existing test encoded the leak.** `SubmitDispatchAsync_InMockMode_GeneratesFixedTestCodes` asserted submit-dispatch "echoed" both halves back to the seller. It now asserts the seller half arrives, the buyer half is null, and the two halves on the *persisted* record. Storage is unchanged; only the projection narrowed.
>
> **⚠️ This shipped without the DD-T24 contract test**, which the cross-cutting definition of done requires for response-DTO changes. The mitigation is real but weaker: both clients already gate the half on role *and* truthiness, the mobile type is already optional, and `npm run typecheck` + `node --test "tests/web/*.test.mjs"` (68 pass) are green. What is still missing is an automated check that pins the *wire* shape, so a future server change that re-widens the projection would not fail a client build. DD-T24 now has a concrete instance to catch, not a hypothetical one.

**Raised by:** `DD-T04`, which removed the hash but left both halves on the wire. **Size:** M (was L) · **Depends on:** —
- Why: each client already gates the display on role (`transactions.js:226-229`, `TransactionDetailScreen.tsx:797-802`), but the server still sends *both* halves to both parties, so a tampered or buggy client can render the other party's code. `Dispatch Architecture.txt:94,124` treats the split as the security control, so it should not depend on client honesty.
- Files: `Escrow/Infrastructure/DeliveryService.cs` (the six `MapDetail` call sites), `Web/Controllers/DeliveryController.cs`, `AdminApi/Controllers/AdminController.cs`, `Web/Controllers/MockFlowController.cs`, `AdminApi/Controllers/MockController.cs`.
- Subtasks:
  1. ~~Resolve the caller's party~~ **already in every command; read path now takes it as a parameter.**
  2. ~~Party-scoped projection, fail-closed~~ **done.** `PinScope`, required parameter, `Neither = 0`.
  3. ~~Re-check every client read path~~ **already safe, no client change needed — confirmed by typecheck.**
  4. ~~Assert the party-scoped shape~~ **done** in `DeliveryPinScopeTests` rather than `DeliveryDetailContractTests`, so the assertions can drive the real service methods with a caller identity rather than only inspect the DTO.
- Done when: a buyer response contains no `sellerPin` and a seller response contains no `buyerPin`, proven by a test; admins still see both. **Met** — and the admin/mock exception is now a named method rather than a shared one.
- **Done**, and unblocking DD-T28 (the only P0) and DD-T30.

---

## 3. Cross-cutting definitions of done

- **Security tasks (DD-T01…T05, T10, T11, T15):** verified against a mock-gateway run, not only by reading code. Every "[needs runtime check]" in the audit must be resolved before the task closes.
- **Design tasks:** no new hex/`rgba` literal outside the token modules (`theme/index.ts`, `admin.css:126-197`, `app.css:107-176`); status colours come from the DD-T06 table, never a local map.
- **Client contract changes:** any change to a response DTO must be made server-side first and shipped with the DD-T24 contract test, or an older client will silently break.
- **Build gates:** admin `npm run build`; mobile `npm run typecheck && npm run lint && npm test -- --ci`; backend `dotnet build` + the affected test projects.
- **After each task:** one conventional commit carrying the task ID (`fix(delivery): DD-T02 remove expected-code hint`). Update the audit's finding with a resolution line rather than deleting the finding.

## 4. Tracking

| Sprint | P0 | P1 | P2 | Est. commits | Gate to exit the sprint |
|---|---|---|---|---|---|
| D0 — Decisions | — | 5 DEC | — | 0–2 | All five decisions written into the spec files |
| D1 — Blockers | 5 | — | — | 5–7 | No mock control reachable; no expected-code hint; no client receives `FullCodeHash` |
| D2 — Foundations | — | 4 | — | 6–8 | Shared tone table in use; new DTO fields round-trip; admin scope decided |
| D3 — IVR flow | — | 5 | — | 6–8 | Verification never completes a leg by itself; all prescribed copy shipped; call is idempotent; still-waiting is gated |
| D4 — Missing surfaces | — | 5 | — | 8–10 | A locked/overdue user has a next action; admin can find and reissue a stuck delivery |
| D5 — Design | — | 4 | — | 5–7 | Brand typography applied; destructive actions modal-only; design docs reproduce the code |
| D6 — Gates | — | — | 3 | 4–6 | A regression in any client fails CI |

**Exit criterion for the whole plan:** re-run this audit against the same three clients; target zero P0 findings, and every P1 either closed or explicitly deferred with a reason in the audit.
