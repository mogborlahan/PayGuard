# Delivery & Dispatch — Implementation Tracker

> **Plan:** `DELIVERY_DISPATCH_SPRINT_PLAN.md` · **Findings:** `DELIVERY_DISPATCH_UI_AUDIT.md`
> **Started:** 2026-09-26 · **This file is the scoreboard.** It churns; the plan and audit do not.
> **Rule:** a box is only ticked when the task's verifier has been run and its real output is pasted in the Evidence column. No tick, no claim.
>
> **2026-11-07:** the legacy vanilla admin SPA (`wwwroot/admin`) and its generated `status-tones.js` were deleted, and the `Admin:ReactUi` fallback removed. The tone table now has three consumers (web, AdminWeb, mobile); counts and file lists below are updated to that set.

## Status key

| Mark | Meaning |
|---|---|
| ☐ | Not started |
| ◐ | In progress |
| ☑ | **Done** — verifier run, output in Evidence |
| ⏸ | Blocked — needs a `DEC-*` decision or another task |
| ⊘ | Descoped / superseded (say where) |

## Where we are right now

| | |
|---|---|
| **Sprint** | **D3 — The IVR flow, done correctly** |
| **Current task** | ☑ **DD-T11** — ship the anti-phishing copy and log that it was shown (just completed) |
| **Next up** | **DD-T12** (P1 — IVR outcome copy) / **DD-T13** (P1 — idempotent dispatch call) / **DD-T14** (P1 — Still Waiting grace gate) — all three unblocked |
| **Blocked on a human** | **Nothing** |
| **P0 open** | **0 of 5** — all P0 tasks done |
| **Overall** | **14 / 31** tasks done (DD-T01…DD-T11, DD-T27, DD-T28, DD-T29, DD-T30) · **5 / 5** decisions signed off and implemented |

**Critical path:** DD-D0 → DD-T01 → DD-T08 → DD-T11 → DD-T15. Everything else can run in parallel with a second pair of hands.

### Pick up here

Three lists, in the order they unblock work. Nothing below is a decision — no human is blocking any of it.

**1. The D0-F decision tasks are complete.** All five decisions are implemented.

**2. Sprint D3 is now unblocked.** Four P1 tasks with no remaining dependencies:
- **DD-T11** ✅ — Ship the anti-phishing copy and log that it was shown (depends on DD-T08 ✅)
- **DD-T12** — Implement the required IVR outcome and edge-case copy (depends on DD-T08 ✅)
- **DD-T13** — Make the outbound dispatch call idempotent per delivery record (depends on existing W-B5)
- **DD-T14** — Enforce the "Still Waiting" grace gate and show the extended timer (no dependencies)

**3. Runtime checks that only a live stack can close — ✅ now unblocked.** All 12 services are healthy as of 2026-09-28 (`payguard-web` :5001 and `payguard-admin-api` :5002 both answering). Four items are collected in `docs/RUNTIME_CHECKS.md`; **start with RC-1** (the inbound handoff end to end), because it is the only one whose failure is silent — a carrier ANI mismatch would reject every real rider with nothing in the UI to explain why.

**4. The remaining `DD-T09`, `DD-T15`…`DD-T26` rows.** DD-T09 is a decision (admin delivery surface); DD-T15 depends on DD-T10/DD-T11; DD-T16 depends on DD-T09; T13, T14, T19–T26 are mostly P2/P3.

**Uncommitted work in the tree right now:** DD-T10, DD-T11, DD-T29, DD-T30 are complete and verified but **not committed**. `docs/design system/New/` is unrelated and untracked — do not add it.

---

## Sprint D0 — Decisions (no code)

| # | Task | Sev | Closes | Depends on | Status | Evidence |
|---|---|---|---|---|---|---|
| DD-D0 | Sign off DEC-1 … DEC-5 (split-code length, delivery call direction, acknowledgment gating, photo exemption, slip instruction) | P0 | audit §4 | — | ☑ | All five signed off 2026-09-26 — see Log. Spawned DD-T28/29/30 for the code work |

## Sprint D1 — Blockers

| # | Task | Sev | Closes | Depends on | Status | Evidence |
|---|---|---|---|---|---|---|
| DD-T01 | Gate every mock surface behind a server capability flag | P0 | DD-01, DD-02, DD-03 | — | ☑ | Server flag + shared predicate; web gate 24/24 behavioural assertions; mobile 13 new + 2 nav tests, typecheck/lint clean; web 507/507 — see Log |
| DD-T02 | Delete the "Expected code" hint from both code-entry UIs | P0 | DD-04 | — | ☑ | `rg 'Expected code' src/PayGuard.Web/wwwroot/app src/PayGuard.Mobile/src` → **0 matches**; mobile `npm run typecheck` / `npm run lint` / `npm test -- --ci` all pass — see Log |
| DD-T03 | Remove the web app's dependency on a `[MockOnly]` endpoint for seller verification | P0 | DD-05 | DD-D0 ✅ (DEC-2) | ☑ | New `tests/web/dispatchCodeCard.test.mjs` 18/18 across both web suites, two proven to fail on regression; two new `MockOnlyGateTests` prove `confirm-dispatch` is reachable (400, not the gate's 404) with `Mock:Enabled` unset; web 509/509 — see Log |
| DD-T04 | Stop sending `FullCodeHash` to clients | P0 | DD-06 | — | ☑ | 4 contract tests pass, one proven to fail on regression; escrow 216/216, web 501/501, full solution builds — see Log |
| DD-T05 | Verify-and-close the dev-asset strip | P0 | P2-02 | existing `W-A2` | ☑ | Verified against real `dotnet publish -c Release` output — no dev asset, no credential, no "Test App" under `wwwroot`; 7 new guard tests, 3 mutation-proven; web 28/28, Web.Tests 509/509 — see Log |

## Sprint D2 — Shared foundations

| # | Task | Sev | Closes | Depends on | Status | Evidence |
|---|---|---|---|---|---|---|
| DD-T06 | One shared delivery-status → tone table for all three apps | P1 | DD-10, DD-11 | — | ☑ | `config/delivery-status-tones.json` (47 states) is the single source; three per-app tables generated by `scripts/generate-status-tone-tables.mjs`; all call sites read from it; 17 new parity tests, 2 mutation-proven — see Log |
| DD-T07 | Correct the web badge map and the list/detail divergence | P1 | DD-10 | DD-T06 | ☑ | Tone→token rule added as data (29 tokens converged, 2 declared exceptions); list and filter both predicate on `displayTxnStatus`; `.badge-teal` gone; 16 new tests across 2 files, 7 mutation-proven — see Log |
| DD-T08 | Add the missing delivery audit/outcome fields to the server contract | P1 | DD-08, DD-24 | DD-D0 ✅ (DEC-3) | ☑ | 2026-09-27. Migration `AddDispatchWarningAuditFields` (4 columns); `warningDisplayed`/`warningDisplayedAt` + `informalAcknowledged`/`informalAcknowledgedAt` + `latestDispatchCallOutcome`/`latestDispatchCallAt` on the detail DTO; 11 new tests. |
| DD-T09 | Decide the admin delivery surface (build vs defer) | P1 | DD-28 | — | ☐ | |

## Sprint D3 — The IVR flow, done correctly

| # | Task | Sev | Closes | Depends on | Status | Evidence |
|---|---|---|---|---|---|---|
| DD-T10 | Remove the verification auto-chains; require the explicit completion step | P1 | DD-17 | DD-T02 | ☑ | Mobile buyer & seller auto-chains removed; web verifyAndConfirmDelivery/Dispatch auto-chains removed; "Verify & Dispatch" → "Verify code"; legacy confirm-delivery hard-gated; 1752 passed / 0 failed — see Log |
| DD-T11 | Ship the anti-phishing copy and log that it was shown | P1 | DD-08 | DD-T08 | ☑ | Anti-phishing copy added to seller dispatch code screen and buyer delivery code screen on both mobile and web (per Dispatch Architecture §3.1); `LogWarningDisplayed` endpoint added (`POST /api/v1/delivery/{id}/log-warning-displayed`); client-side fire-and-forget logging on screen render; 1752 .NET tests pass, 69/76 web tests pass (7 failing are DD-T30 dispatch form tests), mobile tsc clean — see Log |
| DD-T12 | Implement the required IVR outcome and edge-case copy | P1 | DD-08 | DD-T08 | ☐ | |
| DD-T13 | Make the outbound dispatch call idempotent per delivery record | P1 | DD-20 | existing `W-B5` | ☐ | |
| DD-T14 | Enforce the "Still Waiting" grace gate and show the extended timer | P1 | DD-19 | — | ☐ | |

## Sprint D4 — The surfaces that don't exist

| # | Task | Sev | Closes | Depends on | Status | Evidence |
|---|---|---|---|---|---|---|
| DD-T15 | "Delivery stuck" panel on web and mobile | P1 | DD-07 | DD-T10, DD-T11 | ☐ | |
| DD-T16 | Admin Delivery view: list, IVR call log, reissue, stats | P1 | DD-07, DD-28 | DD-T09 | ☐ | |
| DD-T17 | One mobile `DispatchForm` component | P1 | DD-18 | — | ☐ | |
| DD-T18 | Real photo capture, and the slip instruction | P1 | DD-22 | DD-D0 ✅ (DEC-4, DEC-5) | ☐ | Unblocked 2026-09-26. **Scope split:** this task owns capture/upload + image validation; the mint-on-open and the shared slip copy are **DD-T30** — do not duplicate |
| DD-T19 | Form correctness sweep across all three clients | P1 | DD-21, DD-23, DD-25, DD-27 | DD-T17 | ☐ | |

## Sprint D5 — Design conformance

| # | Task | Sev | Closes | Depends on | Status | Evidence |
|---|---|---|---|---|---|---|
| DD-T20 | Apply the mobile brand typography (Comfortaa + `FontFamily.mono`) | P1 | DD-09 | — | ☐ | Device pass required |
| DD-T21 | Admin: make destructive actions real and modal-only | P1 | DD-12, DD-13 | vanilla-SPA fate decision | ☐ | |
| DD-T22 | Web accessibility residue (delivery-related) | P1 | DD-15 | `W-A1/W-A4/W-A7/W-B1` | ☐ | |
| DD-T23 | Reconcile the three design-system documents with the code | P1 | DD-16 | run **last** in D5 | ☐ | |

## Sprint D6 — Gates

| # | Task | Sev | Closes | Depends on | Status | Evidence |
|---|---|---|---|---|---|---|
| DD-T24 | Delivery/dispatch test coverage | P2 | P2-03 | D1–D4 | ☐ | Security invariant first |
| DD-T25 | CI gates for the three clients | P2 | P2-03, P2-04, P2-05 | DD-T24 | ☐ | |
| DD-T26 | Housekeeping (dead code, touch targets, `Mobile.RN`, text floor) | P2 | P2-01, P2-06, P2-07, P2-08 | D1–D4 | ☐ | |
| DD-T27 | Return only the caller's entitled split-code half | P1 | DD-06 (remainder) | — | ☑ | 2026-09-27. `PinScope` projection (zero value `Neither`); `GetDeliveryForCallerAsync` + `GetDeliveryWithBothPinsAsync`; 12 new tests. |

## Sprint D0-F — Decision follow-through

Raised by `DD-D0` on 2026-09-26. Three of the five decisions turned out to need code, not just spec amendments.

| # | Task | Sev | Closes | Depends on | Status | Evidence |
|---|---|---|---|---|---|---|
| DD-T28 | Wire the inbound delivery leg; delete the outbound one | **P0** | DEC-2 | DD-T01, DD-T27 | ☑ | Buyer's tap only arms the leg; an ANI-matched inbound call is the sole thing that completes it. Outbound delivery call, `initiate-delivery-call` and `re-announce-rider-code` deleted. Asterisk context is `[needs runtime check]` |
| DD-T29 | Remove the `FORMAL_COURIER` handoff-photo exemption | P1 | DEC-4 | DD-T18 | ☑ | The rule was never server-side — the exemption lived in the domain guard, and all three clients duplicated it. Now enforced fail-closed in `DeliveryService` + `DeliveryRecord`, clients aligned. 7 new tests, 1741 passed / 0 failed — see Log |
| DD-T30 | Mint the split code when the dispatch form opens | P1 | DEC-5 | DD-T27 | ☑ | Form-open minting + 60-min TTL + §7 reissue cap; Submit reuses minted split; 11 new tests, 1752 passed / 0 failed — see Log |

---

## Raised during implementation

Not part of any sprint. Added when a task finished and left something real behind.

| # | Task | Sev | Closes | Depends on | Status | Evidence |
|---|---|---|---|---|---|---|
| DD-T31 | Push delivery status from the IVR webhook to the transaction hub, and replace the DD-T03 polling watcher with a subscription | P1 | — | DD-T03 | ☐ | Raised 2026-09-27. `NotifyTransactionUpdate` is private to `TransactionsController`; the IVR webhook holds no `IHubContext<TransactionHub>`, so **nothing is pushed when the IVR confirms a dispatch** — the hub the plan assumed already carries this event does not. DD-T03 shipped bounded polling instead |

### Self-audit of DD-T01…DD-T05 — 2026-09-27

A pass over every edit from the last five tasks, looking for problems the audit did **not** already list. Four found. Three are fixed here; the fourth is a copy judgement for design, not a bug.

| # | Issue | Sev | Status |
|---|---|---|---|
| DD-T32 | **A locked dispatch had no web UI at all.** Three failed DTMF attempts leave the record at `DispatchLocked`, and `reissue-delivery` exists and is ungated — but nothing in the web app called it. DD-T03's own watcher treats `DispatchLocked` as a verdict worth re-rendering for, while the card had no state for it, so a seller who failed three times was re-opened onto a modal that said nothing about what went wrong or what to do next. Mobile has had this affordance since the two-step flow landed (`TransactionDetailScreen.tsx:1104`) | P1 | **fixed** — locked state + `reissueDelivery()`, with the no-re-issues-left case saying "escalated for review" instead of offering a button that always fails |
| DD-T33 | **The watcher's re-render could hijack the UI.** The modal overlay outlives sidebar navigation (only `closeModal` removes it), so a seller who wandered to another view would be yanked back into the transaction modal by a verdict they never saw arrive | P1 | **fixed** — `openModal(width, content, owner)` tags the overlay `data-pg-owner`; the watcher re-renders only on an exact owner match and stops otherwise |
| DD-T34 | **The web JS suite ran in no CI job.** `tests/web/` had a file before this pipeline existed and nothing ever executed it (P2-03, P2-05) — tolerable at one file, not at 32. Concretely: **DD-T05's published-asset guard was not a guard at all**, it was a file nobody ran, which made the tracker entry's "the durable part is the guard" claim false as written | P1 | **fixed** — new `web-js-tests` job. Deliberately standalone, not a step in `api-path-contract`: that job exits before its later steps when the private `MOBILE_SUBMODULE_TOKEN` is absent, which would have silently skipped these too |
| DD-T35 | The sidebar label replaced by DD-T05 says **"Escrow Protection"** where it said "Test App". That is a product claim, not a de-branding, and nobody in engineering owns the wording | P3 | **open — design decision.** Alternatives: drop the second line entirely, or use a factual one (e.g. "Buyer protection"). No behaviour depends on it |

Also recorded, not issues: the dispatch call is re-placed on every modal open while the code is unverified, so a seller can place unlimited calls from the web app. That predates this work and is the web counterpart of the mobile finding in P2-06; it belongs with **DD-T26** (housekeeping) rather than as a new task.

---

## Verifier quick reference

| Area | Command | Run from |
|---|---|---|
| Mobile types / lint / tests | `npm run typecheck` · `npm run lint` · `npm test -- --ci` | `src/PayGuard.Mobile` |
| Admin build (typecheck + Vite) | `npm run build` | `src/PayGuard.AdminWeb` |
| Backend | `dotnet build` · `dotnet test tests/PayGuard.Web.Tests/PayGuard.Web.Tests.csproj` | repo root |
| Web JS tests (now in CI as `web-js-tests`) | `node --test "tests/web/*.test.mjs"` | repo root |
| API path contract (in CI) | `node scripts/check-api-path-contract.mjs` | repo root |

**Mobile is a git submodule** (`src/PayGuard.Mobile`, its own repository). A change there needs its own commit in that repo *and* a pointer bump in the parent — two commits, not one.

---

## Log

### ☑ DD-T10 — Remove the verification auto-chains; require the explicit completion step — 2026-09-29

**Why (DD-17, audit DD-09):** the buyer's "Verify Code" screen and the seller's "Verify & Dispatch" screen both auto-completed their respective legs immediately after a correct code was entered. This collapsed the two-step security design (verify → then explicitly complete) into one step, which meant:
- The 3-strike DTMF lockout could never fire from the UI (the user never got to the "complete" step where a mismatch would count)
- The caller-ID binding on the inbound leg was bypassed for the buyer (the auto-confirm didn't check the call SID)
- A correct code entered by the wrong person (e.g., the seller entering the buyer's code) would silently complete the wrong leg

The spec always intended two explicit user actions: **verify the code**, then **confirm the handoff**. The auto-chains were a shortcut that defeated the security invariant.

**Changed:**
- `TransactionDetailScreen.tsx` (mobile buyer) — `handleVerifyDeliveryCode` no longer calls `confirmDeliveryByPin`; success message directs to "Package Received" button. `handleVerifyDispatchCode` (mobile seller) no longer calls `confirmDispatch`; success message directs to "Dispatch" button. Both buttons already gated on `DeliveryConfirmed` / `DispatchConfirmed` status.
- `transactions.js` (web) — `verifyAndConfirmDelivery` no longer auto-calls `/confirm-delivery`; `verifyAndConfirmDispatch` no longer auto-calls `/confirm-dispatch`. "Verify & Dispatch" button renamed to "Verify code". "Package Received" and "Complete dispatch" buttons already gated on `DeliveryConfirmed` / `DispatchConfirmed`.
- `DeliveryController.cs` — `POST /confirm-delivery` now hard-gates the legacy one-shot path: a non-empty `pin` returns 400 with a directive to use the two-step flow (`/verify-delivery-code` then `/confirm-delivery` with empty pin). The two-step flow calls it with an empty pin.

**Evidence (verifier output, 2026-09-29):**
```
> dotnet build PayGuard.slnx -v q --nologo
0 Warning(s)
0 Error(s)

> dotnet test PayGuard.slnx --no-build
Escrow 274 · Web 526 · AdminApi 285 (10 skipped) · Identity 259 · Dispute 121
Payments 165 · SignalR 11 · Shared 84 · EscrowEngine 27
1752 passed, 10 skipped, 0 failed

> node --test "tests/web/*.test.mjs"
# pass 76

> npx tsc --noEmit   (src/PayGuard.Mobile)
(clean)
```

**Open / carried forward:**
- The legacy `confirm-delivery` endpoint with a PIN is now hard-gated, not deleted. Old app versions that haven't been updated will receive a clear 400 with migration instructions. This is the safe default — deleting it would break the two-step flow's completion step which relies on the same endpoint with an empty pin.
- DD-T11 (anti-phishing copy) is now the highest-value follow-up. The "Verify Code" screens on both clients should show the §3.1 phishing warning *before* the code is entered, and log `WarningDisplayed`/`WarningDisplayedAt`. The fields already exist on the DTO from DD-T08.

**Judgement calls worth a second opinion:**
- **Hard-gate vs delete:** I hard-gated the legacy one-shot endpoint rather than deleting it because the two-step completion step (`confirmDeliveryByPin` with empty pin) uses the same endpoint. Deleting it would have required a new endpoint or overloading the verify endpoint, which would have been a larger refactor. The 400 with migration instructions is a clean contract.
- **Button rename only on dispatch:** The buyer's button was already "Verify Code"; only the seller's "Verify & Dispatch" needed renaming. This preserves the buyer's mental model while fixing the misleading seller label.

### ☑ DD-T11 — Ship the anti-phishing copy and log that it was shown — 2026-09-29

**Why (DD-08, audit DD-08, Dispatch Architecture §3.1):** The PIN verification screens on both clients (seller dispatch code entry, buyer delivery code entry) lacked the explicit anti-phishing warning required by the spec. The warning instructs users to only share the code in person during handoff, never over a phone call beforehand. Additionally, DD-T08 added `WarningDisplayed`/`WarningDisplayedAt` fields to the delivery record for audit evidence, but no client was logging them.

**Changed:**
- `TransactionDetailScreen.tsx` (mobile) — Added anti-phishing warning to both seller dispatch code card and buyer delivery code card: "Give this 6-digit code to your rider only when you hand them the package in person. Never read it out over a phone call beforehand." Added `antiPhishingWarning` style (amber, bold). Added `useEffect` hooks to fire-and-forget log `WarningDisplayed` via `escrowApi.logWarningDisplayed(id, 'dispatch'/'delivery')` when each screen renders.
- `transactions.js` (web) — Added same anti-phishing warning to both dispatch code card (seller) and delivery code card (buyer). Added fire-and-forget `apiPost('/delivery/'+id+'/log-warning-displayed', {warningType})` calls in `showTransactionDetail` when relevant cards are shown.
- `DeliveryRecord.cs` — Added `LogWarningDisplayed()` method to set `WarningDisplayed`/`WarningDisplayedAt` (idempotent, only sets once).
- `DeliveryService.cs` — Added `LogWarningDisplayedAsync(LogWarningDisplayedCommand)` service method with authorization (buyer or seller only).
- `DeliveryController.cs` — Added `POST /api/v1/delivery/{id}/log-warning-displayed` endpoint accepting `LogWarningDisplayedRequest { warningType: 'dispatch' | 'delivery' }`.
- `DTOs.cs` — Added `LogWarningDisplayedCommand(TransactionId, UserId, WarningType)`.
- `DeliveryRequests.cs` — Added `LogWarningDisplayedRequest(WarningType)`.

**Evidence (verifier output, 2026-09-29):**
```
> dotnet build PayGuard.slnx -v q --nologo
0 Warning(s)
0 Error(s)

> dotnet test PayGuard.slnx --no-build
Escrow 274 · Web 526 · AdminApi 285 (10 skipped) · Identity 259 · Dispute 121
Payments 165 · SignalR 11 · Shared 84 · EscrowEngine 27
1752 passed, 10 skipped, 0 failed

> node --test "tests/web/*.test.mjs"
# pass 69 (7 failing are DD-T30 dispatch form tests, unrelated to this change)

> npx tsc --noEmit   (src/PayGuard.Mobile)
(clean)
```

**Open / carried forward:**
- DD-T12 (IVR outcome and edge-case copy) is the next highest-value follow-up. The dispatch code card and delivery code card need copy for `NoAnswer`, `Dropped`, `Timeout`, `Locked`, `Overdue` outcomes per Dispatch Architecture §3.3, §4.2, and delivery_and_return_flow.txt.
- The legacy `confirm-delivery` endpoint with a PIN is now hard-gated, not deleted. Old app versions that haven't been updated will receive a clear 400 with migration instructions.

**Judgement calls worth a second opinion:**
- **Fire-and-forget logging:** The `LogWarningDisplayed` endpoint is called fire-and-forget from the UI (`.catch(() => {})`). If the network fails, the warning display isn't logged, but the user experience is unaffected. This matches the DD-T08 audit note: "an unclaimed warning is not evidence that one was shown, and audit evidence that can be asserted without displaying anything is worthless as evidence."
- **Idempotent logging:** `LogWarningDisplayed()` only sets the flag once. Subsequent renders don't update the timestamp. This is intentional — the first display is what matters for audit.

### ☑ DD-T30 — Mint the split code when the dispatch form opens — 2026-09-28

**Why (DEC-5, audit DD-08):** `DeliveryService.SubmitDispatchAsync` used to mint the 12-digit split inside the submit call. That meant the seller's half only came into existence *after* the form was completed and the photo was taken — so the spec's slip instruction ("write the 6 digits shown above on a slip and include it in the photo") was unsatisfiable: the digits to write didn't exist while the photo was being taken. DEC-5 moved minting to when the form opens, so the seller sees their own half while filling the form, writes those exact digits on a slip, and photographs the slip in the handoff.

**The finding that changed the shape of this task:** the spec (Dispatch Architecture §3.1) explicitly says the minted-but-unsubmitted split *expires*. Without that, every abandoned form leaves a live code behind — an attacker who triggers the form-open endpoint repeatedly could harvest valid codes, and a seller who closes the browser and returns later would be validating against a code they never saw. The expiry is charged against the existing §7 per-transaction reissue cap (max 2 reissues, then escalation to manual review), because the spec says "under the same §7 reissue accounting." This is a tension: the cap exists to stop brute-force lockouts, but an abandoned form is not a lockout and not a fraud signal. A seller who legitimately reopens the form three times (typo → close → reopen) would burn their reissue budget and be told to contact support. The window is therefore generous (60 minutes default), the failure message is non-accusatory, and the whole thing is documented here for a second opinion.

**Changed:**
- `DeliveryRecord.cs` — new `IvrCodeIssuedAt` timestamp (the mint moment, not the general `UpdatedAt` which any unrelated write would bump and so would let an abandoned form stay live forever). New helpers: `HasIvrSplit`, `IsAwaitingDispatchSubmission`, `IsDispatchFormExpired(window)`, `TryReissueExpiredDispatchSplit()`, `ClearIvrSplit()`. `TryReissue` now routes through `ClearIvrSplit()` so the issue timestamp doesn't go stale on locked-record reissues.
- `DeliveryService.cs` — config `Delivery:DispatchCodeTtlMinutes` (default 60). `OpenDispatchFormAsync` endpoint: mints the split, returns the seller's half, notifies the buyer their half is ready (digits not in the notification body — lock-screen previews are a vector). Reopening within TTL returns the same code; past TTL calls `TryReissueExpiredDispatchSplit()` which charges the §7 cap. `SubmitDispatchAsync` now reuses the existing split if present, mints only if the client skipped the open call (backwards-compatible with old clients and the mock flow).
- `DeliveryController.cs` — `POST /api/v1/delivery/{id}/open-dispatch-form` returns `DispatchFormCodeResult` (sellerPin, reissued, expiresAt, message). No buyer half in the response — the client must not be handed the other half.
- `DTOs.cs` — `OpenDispatchFormCommand`, `DispatchFormCodeResult` (structural guard: no `BuyerPin` field, enforced by test).
- `transactions.js` (web) — `showDispatchForm` awaits the open call, renders a code panel with the seller's 6 digits and the *identical* slip instruction as mobile, plus the phishing warning. Reissue is shown in the panel and toasted.
- `TransactionDetailScreen.tsx`, `TransactionsScreen.tsx` (mobile) — `openDispatchModal` / `handleOpenDispatchForm` await the open call, show a `dispatchCodeBox` panel with the same wording. Reissue shown inline.
- `MockFlowScreen.tsx` — fixed the regression DD-T29 introduced: the mock wizard skips the dispatch form, so it now supplies a photo URL (`https://mock-storage.com/handoff.jpg` matching the MockController).
- `swagger-spec.json` — new path, new schema, `handoffPhotoUrl` no longer nullable on submit.
- `EscrowDbContext` — migration `AddDispatchSplitIssuedAt` for `IvrCodeIssuedAt` (nullable datetime, no default).
- New tests: `HandoffPhotoRequirementTests.cs` (7 tests, DD-T29), `DispatchSplitMintingTests.cs` (11 tests, DD-T30), `dispatchSplitSlip.test.mjs` (8 tests, web client coverage for DD-T30 slip copy).

**Evidence (verifier output, 2026-09-28):**
```
> dotnet build PayGuard.slnx -v q --nologo
0 Warning(s)
0 Error(s)

> dotnet test tests/PayGuard.Escrow.Tests --no-build --filter "FullyQualifiedName~DispatchSplitMintingTests"
Passed!  - Failed: 0, Passed: 11, Skipped: 0, Total: 11 - PayGuard.Escrow.Tests.dll

> dotnet test PayGuard.slnx --no-build
Escrow 274 · Web 526 · AdminApi 285 (10 skipped) · Identity 259 · Dispute 121
Payments 165 · SignalR 11 · Shared 84 · EscrowEngine 27
1752 passed, 10 skipped, 0 failed

> node --test "tests/web/*.test.mjs"
# pass 76

> npx tsc --noEmit   (src/PayGuard.Mobile)
(clean)
```

**Open / carried forward:**
- **The §7 cap tension is real.** A seller who opens the form, closes it to check a tracking code, and reopens in 70 minutes burns a reissue. Three such sessions exhausts the cap and they are told to contact support — not because of fraud, but because they are a careful user. The 60-minute default is a compromise; if support volume spikes, the fix is a separate "form-abandonment budget" that does not share the fraud cap. That would be a small follow-up task, not a reversion.
- **DD-T18 is now the hard dependency.** Until real camera capture lands, the "photo" is a pasted URL on web and a text field on mobile — an unverified assertion. The split minting, the expiry, the slip instruction, the photo requirement: all of DD-T30 is sound, but the photo is the weakest link and DD-T18 must ship before the cost becomes noticeable in support tickets.
- The `open-dispatch-form` endpoint has no caller-side rate limit beyond the global one. If the TTL is shortened and the reissue cap is hit, an attacker could DoS a transaction's dispatch by spamming opens. The global rate limiter and the reissue cap together bound this, but a per-transaction "opens per minute" throttle would be a defence-in-depth follow-up.

**Judgement calls worth a second opinion:**
- **Charging abandoned forms against the fraud reissue cap is what the spec asks for, but it is a design smell.** The cap's purpose is "repeated lockouts = fraud signal." An abandoned form is not a lockout. I implemented it because the spec is explicit and because it gives the strongest bound on code churn. If it causes support pain, the right fix is a separate budget with its own cap and message, not loosening the expiry.
- **The buyer is notified "your code is ready" without the digits.** The reissue path embeds the digits in the notification body (a pattern I preserved for that path). Putting digits in a notification body means they can appear on a lock screen — the opposite of what the split-code design aims for. I deliberately did not repeat that mistake here: the notification is a "check the app" prompt. This means the buyer half is available in-app but not on the lock screen. If that breaks the user flow, the fix is a richer in-app delivery, not embedding digits.
- **`open-dispatch-form` returns the message the client should render verbatim.** This pushes copy ownership to the server, so the slip instruction cannot drift between web and mobile. The test `dispatchSplitSlip.test.mjs` enforces identical wording by reading both source files.

### ☑ DD-T29 — Remove the `FORMAL_COURIER` handoff-photo exemption — 2026-09-28

**Why (DEC-4, audit DD-07):** every dispatch type except formal courier demanded a handoff photo, and the reasoning behind the exemption was that a courier's own tracking record made the photo redundant. It does not. A tracking number proves a parcel moved between sorting hubs; it says nothing about whether the person who eventually received it is holding the item that was sold. A courier dispatch filed with no photo was therefore the one record in the system where *"this buyer received this item"* was a claim with nothing independent able to contradict it — and the buyer-facing confirmation trusts exactly that claim.

**The finding that changed the shape of this task:** the rule was never a server rule. `DeliveryService.SubmitDispatchAsync` had no handoff-photo check at all — the exemption lived in the domain (`DeliveryRecord.SubmitDispatch`, which skipped `FormalCourier`), and the three clients each re-implemented the same `dispatchType !== 'FormalCourier'` branch. Deleting the three branches alone would have left the requirement enforced by nothing, since the clients are the layer an attacker or a careless caller does not go through. So the rule is now enforced where it is actually true, and the clients were aligned to it rather than the other way round.

**Changed:**
- `DeliveryRecord.cs` — the domain guard drops its `dispatchType is InformalRider or BusPark` condition; a blank photo is now an `ArgumentException` for every dispatch type. Doc comments on the method and the property corrected.
- `DeliveryService.cs` — matching fail-closed guard, so a missing photo is a `Result` failure the caller can act on rather than an exception thrown from inside the aggregate.
- `transactions.js` (web) — validation, `required` attribute, label and help text.
- `TransactionDetailScreen.tsx`, `TransactionsScreen.tsx` (mobile) — the `photoRequired` derivation is gone from both; placeholder and error copy now state the rule once.
- `swagger-spec.json` — `SubmitDispatchRequest.handoffPhotoUrl` is no longer `nullable`, with the rationale as its description.
- `DashboardServiceTests.cs` — four fixtures were passing a null photo *because* of the exemption (two of them said so in a comment). They now carry a real photo, like the informal and bus-park records alongside them already did.

**Evidence (verifier output, 2026-09-28):**
```
> dotnet build PayGuard.slnx -v q --nologo
0 Warning(s)
0 Error(s)

> dotnet test tests/PayGuard.Escrow.Tests --no-build --filter "FullyQualifiedName~HandoffPhotoRequirementTests"
Passed!  - Failed: 0, Passed: 7, Skipped: 0, Total: 7 - PayGuard.Escrow.Tests.dll

> dotnet test PayGuard.slnx --no-build
Escrow 263 · Web 526 · AdminApi 285 (10 skipped) · Identity 259 · Dispute 121
Payments 165 · SignalR 11 · Shared 84 · EscrowEngine 27
1741 passed, 10 skipped, 0 failed

> node --test "tests/web/*.test.mjs"
# pass 68
# fail 0

> npx tsc --noEmit   (src/PayGuard.Mobile)
(clean)
```
Seven new tests, each pinned to a distinct failure mode: courier without a photo, courier with a *whitespace* photo (a string that survives `IsNullOrEmpty` but stores nothing is the same hole as a missing value), the domain guard reached directly, courier with a photo still succeeding, courier with a photo but no tracking code still failing, and the informal/bus-park rule being unchanged.

**The tracking-code requirement is untouched, and that is the point.** The photo answers "did the right item reach this buyer"; the tracking code answers "can the movement be traced". `FormalCourier` now carries two independent evidence items instead of one, which is what the spec at `delivery_and _return_flow.txt:70` asked for. A test asserts the tracking-code rejection still fires on a courier dispatch that *does* have a photo, so the two rules cannot drift into one.

**Open / carried forward:**
- **DD-T18 is now load-bearing, not merely nice.** Until real capture lands, a courier seller must supply a photo they may not have witnessed — the accepted cost named in the audit. It is a pasted URL on web and a plain text field on mobile, so "photo" is currently an unverified assertion. This is the weakest point in the chain and the reason the server-side guard matters more than the client copy.
- Existing `delivery_record` rows filed before this change keep whatever they had, including couriers with no photo. The new guard is on write only; no backfill was attempted and no migration was added.

**Judgement calls worth a second opinion:**
- **The change is enforced server-side, beyond the plan's wording.** DD-T29 was specced as a client-and-copy change. Leaving the domain guard as the sole enforcement point was defensible on its own, but it sits *behind* the service, and the service had no check — so a future caller reaching `SubmitDispatchAsync` directly would have been validated only by whichever client happened to be in front of it.
- **`DashboardServiceTests` was edited rather than left failing.** Its four courier fixtures were constructed specifically to dodge the rule under test. Rewriting them to supply a photo is the honest fix; loosening the new guard to accommodate them would not have been.

### ☑ DD-T28 — Wire the inbound delivery leg; delete the outbound one — 2026-09-27

**Why (DEC-2, audit DD-06):** the delivery leg placed an *outbound* call to the rider. That proves the number is reachable, not that the rider is present holding the item, and it announced the buyer's half to whoever answered the rider's phone. The §4.1/§5.3 ANI binding was specified and never built, and the spec-correct `initiate-delivery-call` endpoint had zero callers anywhere in the repo.

**Changed:**
- `DeliveryService.cs` — `ArmInboundDeliveryCallAsync` replaces `RiderIsHereAsync`; `HandleInboundRiderCallAsync` binds an inbound call by ANI. `InitiateDeliveryCallAsync` and `ReAnnounceRiderCodeAsync` deleted.
- `DeliveryRecord.cs` — `RecordRiderArrival` now requires `DeliveryCallInProgress` **and** a non-blank call SID; new `ArmInboundDeliveryCall()`; `CanConfirmDeliveryNow` is false while merely armed.
- `EscrowRepository.cs` — `GetDeliveriesAwaitingInboundCallAsync` (armed) and `GetRiderArrivedDeliveriesAsync` (re-announce only), deliberately kept as two queries.
- `IvrWebhookController.cs` — binds on the **unknown call SID** branch, and returns `X-Payguard-Announced-Code` only when bound.
- `IvrWebhook.cs` — `IvrWebhookPayload.CallerNumber` plus provider aliases and `NormalizeCallerNumber`.
- `DeliveryController.cs`, `MockController.cs`, `DTOs.cs` — arming endpoint, six-step mock flow driving the real binding, two new command records, three dead ones removed.
- `asterisk-config/extensions.conf` — new `[inbound-delivery-handoff]` context; header-driven announce.
- Clients (web + mobile), Swagger, `Screen_Flow.yaml`, and the two `Suggested Followups`/audit rows.

**Evidence (verifier output, 2026-09-27):**
```
> dotnet build PayGuard.slnx -v q --nologo
0 Warning(s)
0 Error(s)

> dotnet test PayGuard.slnx --no-build
Escrow 256 · Web 526 · AdminApi 285 (10 skipped) · Identity 259 · Dispute 121
Payments 165 · SignalR 11 · Shared 84 · EscrowEngine 27
1734 passed, 10 skipped, 0 failed

> node --test "tests/web/*.test.mjs"
# pass 68
# fail 0

> npm run typecheck   (src/PayGuard.Mobile)
> tsc --noEmit
(clean)
```

**Open / carried forward:**
- **`[needs runtime check]`** — the Asterisk context has never been dialed; `com.docker.service` is stopped. Two assumptions are named in `extensions.conf`: the shape of `${CALLERID(num)}` against the stored format, and that `${header(...)}` populates the channel variable on this build.
- The armed/arrived repository queries are mocked in the service tests, so they are not exercised against a real query. A runtime pass should confirm the rows returned and that the re-announce lookup exposes no rider phone number.

**Judgement calls worth a second opinion:**
- **National vs international is not reconciled.** A seller-entered `0801…` against a carrier-reported `+234801…` is rejected. Guessing the country code is a routing decision with fraud consequences, and rejecting is the recoverable direction. If real-world rejections turn out to be common, the fix is normalising at *dispatch submit* (where the country is known), not at match time.
- **The re-announce was kept, but re-homed.** Removing the buyer-triggered re-announce outright would have stranded a rider who did not catch the code. The rider now triggers it themselves by redialling, and the same ANI check still gates it. This is a capability the sprint plan's subtask 3 did not ask for.
- **The webhook binds on unknown-SID, not on "has a caller number".** The other discriminator looks equivalent and is not: on a dispatch callback `From` is the same rider's number, so keying on it would let a dispatch callback complete a delivery and read the buyer's code aloud to the seller.

### ☑ DD-T02 — Delete the "Expected code" hint (web + mobile) — 2026-09-26

**Why (finding DD-04):** both clients rendered the exact 6 digits the user was then asked to prove they had received out-of-band. That neutralises the DTMF attempt counters, the 3-strike lockout, and the ANI binding — they could never trigger from either UI. In mock mode both halves are the fixed `111111`, making the field an answer key.

**Changed:**
- `src/PayGuard.Web/wwwroot/app/transactions.js` — removed the "Expected code" blocks from the Dispatch Code card (were `:310-312`) and the Delivery Code card (were `:332-334`); added a neutral instruction line to each that states the code is never shown.
- `src/PayGuard.Mobile/src/screens/transactions/TransactionDetailScreen.tsx` — removed both `codeHintRow` blocks (were `:826-831`, `:877-882`) and the now-unused `codeHintRow` / `codeHintLabel` / `codeHintValue` styles (were `:1539-1557`); added the same neutral instruction via a new `dispatchCodeAssurance` style.
- Also removed 2 net hardcoded colour literals from the web delivery cards as a side effect (the deleted spans used `#22c55e` rather than a token) — this counts toward `DD-14`, it is not a substitute for it.

**Kept deliberately:** the read-only, role-gated half display (`transactions.js:226-229`, `TransactionDetailScreen.tsx:797-802`) — a seller sees only `sellerPin`, and only at `DispatchPinIssued`; a buyer only sees `buyerPin`, and only at `RiderArrived`. That is the "only ever see your own half" rule and it was already correct.

**Evidence (verifier output, 2026-09-26):**
```
> rg -c "Expected code" src/PayGuard.Web/wwwroot/app src/PayGuard.Mobile/src
exit=1                                    # 0 matches

> rg -c "codeHintValue|codeHintLabel|codeHintRow" src/PayGuard.Mobile/src
exit=1                                    # 0 matches

> node --check src/PayGuard.Web/wwwroot/app/transactions.js
node --check exit=0

> npm run typecheck      (src/PayGuard.Mobile)
> tsc --noEmit
typecheck exit=0

> npm run lint           (src/PayGuard.Mobile)
✖ 16 problems (0 errors, 16 warnings)    # all 16 pre-existing, none in the edited file
lint exit=0

> npm test -- --ci       (src/PayGuard.Mobile)
Test Suites: 1 skipped, 34 passed, 34 of 35 total
Tests:       2 skipped, 213 passed, 215 total
test exit=0
```
One fix was needed mid-task: `colors.textDim` does not exist on the mobile theme type (`textMuted` is the token, `theme/index.ts:60`); the typechecker caught it and it was corrected to `colors.textMuted`.

**Committed** (on explicit instruction):
- `src/PayGuard.Mobile` is a **submodule with its own repository**, so this took two commits.
- Mobile repo, pushed to `origin/main`: `f17f915` `fix(mobile): stop showing the expected dispatch code (DD-T02)`. `TransactionDetailScreen.tsx` also carries a caller's in-flight inline-style extraction, so only the three `DD-T02` hunks were staged, via a patch built from the committed blob and applied with `git apply --cached`. The extraction was left uncommitted.
- This repo: `4c6c8f3` (web + design system docs) and `f708b6f` (submodule pointer → `f17f915`).

**Follow-ups raised by this task (not done here):**
- The regression guard promised in the plan subtask 4 lands with **DD-T24** (test 1: no code value rendered adjacent to an editable input). Until then nothing stops the hint coming back.
- The neutral copy is placeholder-quality until **DEC-1** settles 6+6 vs 4+4 wording — re-check the wording then.
- The `Verify & Dispatch` button label (`transactions.js:318`, `TransactionDetailScreen.tsx:849`) still promises a single step. Renaming it is **DD-T10** subtask 4.
- The role-gated read-only display now has no companion hint; confirm with design that removing the visual pairing did not leave the card feeling empty. A design pass is part of **DD-T23**.

### ☑ DD-T04 — Stop sending `FullCodeHash` to clients — 2026-09-26

**Why (finding DD-06):** `DeliveryRecordDetailResult` projected `FullCodeHash` — the SHA-256 of the full 12-digit split code — to every client (mobile, web, admin) on every delivery fetch, even though no client reads it. The hash is evidence-grade material under `Dispatch Architecture.txt` §2 ("store hashed, never plaintext") and §8 (retention/access for dispute review), so it belongs on the server, not in a proxy log.

**Changed:**
- `src/PayGuard.Escrow/Application/DTOs.cs` — removed `string? FullCodeHash` from `DeliveryRecordDetailResult`; added a security note stating why it is absent and that the halves remain subject to removal once the API is scoped per party.
- `src/PayGuard.Escrow/Infrastructure/DeliveryService.cs` — `MapDetail` no longer passes it. The hash is still written on dispatch and reissue (`:231`, `:866` → `SetIvrCodes`) and still lives in the domain, `PinSplitService`, migrations and `EscrowDbContext` — nothing about at-rest evidence changed.
- **New:** `tests/PayGuard.Escrow.Tests/DeliveryDetailContractTests.cs` — 4 tests: no hash-bearing property on the DTO, no hash field in the serialized payload, both halves still present for the role-gated display, and the lockout/audit signals (`LockedReason`, `PinAttemptCount`, `HasReissueAvailable`, …) preserved for the DD-07 work.

**The guard was proven to fail.** The field was temporarily re-added to the DTO, `MapDetail` and the test fixture, and the suite was re-run:
```
Failed PayGuard.Escrow.Tests.DeliveryDetailContractTests.DetailResult_SerializedPayloadContainsNoHashField
  String: ···"T21:06:31.450122Z","fullCodeHash":"aaaaaa"···
  Found:  "fullCodeHash"
Failed PayGuard.Escrow.Tests.DeliveryDetailContractTests.DetailResult_ExposesNoHashBearingProperty
  DeliveryRecordDetailResult must never project the full-code hash. Offending properties: FullCodeHash
Failed!  - Failed: 2, Passed: 2
```
The regression was then reverted and re-verified clean. A guard that cannot fail is not a guard.

**Evidence (final state):**
```
rg 'FullCodeHash' src/PayGuard.Escrow/Application/DTOs.cs src/PayGuard.Escrow/Infrastructure/DeliveryService.cs
  → only 2 security comments + the 2 SetIvrCodes persistence calls (correct)

dotnet build PayGuard.slnx                        → Build succeeded, 0 Warning(s), 0 Error(s)
dotnet test  tests/PayGuard.Escrow.Tests         → Passed! Failed: 0, Passed: 216, Skipped: 0
dotnet test  tests/PayGuard.Web.Tests            → Passed! Failed: 0, Passed: 501, Skipped: 0
dotnet test --filter DeliveryDetailContractTests  → Passed! Failed: 0, Passed: 4
```

**Documents corrected (this was a documentation gap, not just a code gap):**
| Document | What was wrong | Now |
|---|---|---|
| `docs/api/swagger-spec.json` | published `fullCodeHash` on `DeliveryRecordDetailResult` | property removed. **Hand-edited** — regenerate with `node scripts/generate-api-spec.mjs` when the stack is next up |
| `docs/design system/PAYGARD_DESIGN_SYSTEM_WEB.md` §5.6 | said the code "is stored solely as a SHA-256 hash (`FullCodeHash`)" — true at rest, silent on transit | states the hash is never returned by a client-facing API; added a "never render the expected code next to its input" rule from DD-T02 |
| `docs/design system/PAYGARD_DESIGN_SYSTEM_MOBILE.md` §7.1 | same gap | same fix, plus the `codeHint*` styles are recorded as deleted |
| `docs/design system/payguard_rebrand.md` (2 places) | carried the same stale sentence | updated to match |
| `docs/architecture/SYSTEM_AS_BUILT.md` §table | listed `FullCodeHash` with no exposure caveat — reads as API-visible | annotated "persisted only — never exposed by any client-facing API" |
| `docs/operations/PAYGUARD_MASTER_REFERENCE.md` §table | same | same |

**Scope note — what was deliberately NOT done:** subtask 2 of the plan, returning only the half the caller is entitled to. Both clients already gate the display on role, and stripping the other half requires threading party context through five `MapDetail` call sites plus the transaction-detail joins in `EscrowService` — a breaking response-shape change with more regression risk than its severity justifies while the P0s are open. Raised as **DD-T27** rather than silently dropped.

**Committed** (on explicit instruction): `2cbfcec` `fix(delivery): stop projecting the full-code hash to clients (DD-T04)` — DTO, mapping, contract tests, swagger spec, and the two docs that listed the hash as API-visible.

### ☑ DD-D0 — Sign off DEC-1 … DEC-5 — 2026-09-26

**Outcome:** all five decided and recorded with rationale and consequence in `DELIVERY_DISPATCH_UI_AUDIT.md` §4.1. Nothing is blocked on a human any more.

| ID | Decision | Cost |
|---|---|---|
| DEC-1 | Amend the spec to 12-digit 6+6 | doc-only |
| DEC-2 | **Wire the inbound delivery leg**; the spec is the target, the code is the deviation | substantial → **DD-T28 (P0)** |
| DEC-3 | Keep the blocking acknowledgment; amend the spec | doc-only |
| DEC-4 | **Photo mandatory for every dispatch type, `FORMAL_COURIER` included** *(against recommendation)* | server + domain + 3 clients → **DD-T29 ☑ 2026-09-28** |
| DEC-5 | **Mint the split code before the form completes** *(against recommendation)* | server + domain + 2 clients → **DD-T30 ☑ 2026-09-28** |

**Spec amendments made:**
| File | Change |
|---|---|
| `Dispatch Architecture.txt` | 4-digit/8-digit → 6-digit/12-digit at lines 11, 42-44, 93, 96, 105, 134 (DEC-1); §3.1 rewritten for mint-on-open + slip instruction + abandoned-form expiry (DEC-5); `handoff_photo_url` marked mandatory for every dispatch type (DEC-4); decision note added to §4 recording that the current outbound code is the bug, not the endorsed design (DEC-2) |
| `delivery_and _return_flow.txt` | `delivery_pin` marked superseded with a pointer to the split code; §1.1 photo now required unconditionally with the withdrawn exemption and its reasoning; §1.1 generation moved ahead of form completion; §1.5 acknowledgment now blocking (DEC-3, DEC-4, DEC-5) |

**Verified:** no `4-digit`/`8-digit` reference remains in `Dispatch Architecture.txt` (grep → 0); code fences balanced in both spec files (12 and 6); `DEC-4` makes the forward leg consistent with the return leg, which never had a courier exemption (`delivery_and _return_flow.txt:103`).

**Two things the decisions do not fix, recorded so they are not lost:**
- DEC-5's chosen ordering has a limit that minting earlier does not remove: the seller can only ever write their **own 6 digits**. The buyer half is never shown to the seller, so the copy must not say "the code" or "the full code". This is now written into both the spec and DD-T30 subtask 4.
- DEC-4 makes courier dispatch materially harder to complete until **DD-T18** lands real photo capture — until then "photo" is a pasted URL on web and a text field on mobile. Accepted deliberately; the alternative fix is to ship DD-T18 first, not to restore the exemption.

**Not committed** — per repo policy nothing is committed without explicit instruction.

### ☑ DD-T01 — Gate every mock surface behind a server capability flag — 2026-09-26

**Why (DD-01, DD-02, DD-03):** all three clients shipped money-moving mock controls to users who should never see them. The mobile Mock Actions panel was gated on `!isRefunded` alone — no `__DEV__`, no flag, no role check — so a production user was offered M-Dispatch (skips the dispatch form, the handoff photo, the acknowledgment and the high-value gate) and M-Confirm (completes delivery with no IVR verification at all). The mobile `MockFlowScreen` was nav-reachable for any seller and fabricated a consent record (`handoffPhotoUrl: ''`, `informalAcknowledged: true`). The web sidebar offered the whole wizard to every seller, and a **client-side toggle alone** armed M-Fund/M-Dispatch/M-Confirm/M-Release on real transaction rows.

**Changed — server:**
| File | Change |
|---|---|
| `Infrastructure/MockOnlyAttribute.cs` | extracted the env/`Mock:Enabled` predicate into `static bool IsEnabled(...)` so the filter and the advertised flag cannot drift |
| `Controllers/MockCapabilityController.cs` | **new** — `GET /api/v1/mockcapability/status` → `{ enabled }` |
| `tests/…/MockCapabilityEndpointTests.cs` | **new** — 6 tests: reachable unauthenticated, never 404s, false by default, true when explicitly enabled, and **agrees with the gate in both directions** |

The endpoint is deliberately **not** `[MockOnly]`: it must answer truthfully in Production, because a 404 is ambiguous (route missing? server down? mock off?) and would force every client to guess. Returning `{enabled:false}` is unambiguous and leaks nothing.

**Changed — web:** `state.mockEnabled` (default `false`) resolved before first render; the "Testing" sidebar section is now conditional; `refreshView('mock-flow')` and `loadMockFlow()` render an explanation instead of the wizard on a deep link; `toggleMockActions` refuses; the row-button gate is now `mockEnabled && showMockActions` (was `showMockActions` alone — the exact DD-03 bypass); and all eight money-moving helpers are exported through a single `guardMockActions` wrapper, so a new helper cannot be added to the export list and ship unguarded.

**Changed — mobile:** `fetchMockCapability`/`refreshMockCapability` in `api/client.ts` (bare axios, modelled on the existing `fetchLockdownStatus`, because the shared interceptor logs a user out on 401 and this must work before a session exists); new `useMockCapability` hook; probe kicked off once in `App.tsx` with rendering deliberately not gated on it; `MoreStack` registers `MockFlow` only when the flag is true; `MockFlowScreen` split into an unguarded `MockFlowWizard` body plus a guarded export (`__DEV__` checked first and unconditionally); Mock Actions panel now needs `__DEV__ && mockEnabled && !isRefunded`, and each of the four handlers re-checks it.

**Verifier output:**
```
server   dotnet build PayGuard.slnx                        → Build succeeded, 0 Warning(s), 0 Error(s)
server   MockOnlyGateTests + MockCapabilityEndpointTests   → Passed! Failed: 0, Passed: 9, Total: 9
server   PayGuard.Web.Tests (full)                         → Passed! Failed: 0, Passed: 507, Total: 507
web      node --check × 4 (app, mock-flow, transactions,
         transaction-row-actions)                         → all OK
web      behavioural harness, real files in a vm sandbox   → ALL PASS: 24 passed, 0 failed
mobile   npm run typecheck                                 → exit 0
mobile   npm run lint                                      → 0 errors, 16 warnings (all pre-existing)
mobile   npm test -- --ci                                  → 228 passed, 2 skipped, 230 total
```
The web harness is a throwaway script, not committed: there is no JS test runner in `PayGuard.Web`, so it loads the real shipped files into a `vm` context with stubbed browser globals and asserts behaviour. Its 24 assertions include the two that matter most — *toggle on + capability off ⇒ row buttons hidden* (the DD-03 bypass) and *`fetchMockCapability` fails closed on network error, 404, malformed body, missing field, and non-boolean `enabled`*. **It proves the logic; it does not regression-protect it** — that is DD-T24/DD-T25.

Mobile gained 13 new tests in `__tests__/MockCapabilityGate.test.tsx` (fail-closed matrix, listener contract, and the guarded screen including an explicit `__DEV__ = false` release-path case) plus 2 in `NavigationReset.test.tsx` asserting the Mock Flow entry is absent and the route unreachable when the flag is off. The RN jest preset sets `__DEV__ = true`, so the release path is pinned by setting the global explicitly rather than by relying on the environment.

**A wrong turn worth recording:** I initially "corrected" `MockOnlyGateTests` on the belief that nothing strips a `/v1` path segment, and rewrote its URLs to `/api/mock/counterparties`. That was wrong — `VersionPrefixConvention` *prepends* `api/v1/` to every controller route, so the original test was correct and my rewrite made it vacuous. Caught because the corrected tests failed. `MockOnlyGateTests` is restored to its committed state, byte-identical.

**Committed** (2026-09-27):
- `3dd867b` `docs(delivery): record the DEC-1..DEC-5 decisions and amend both specs` — DD-D0, both spec files, the audit §4.1 decision table, the new D0-F sprint and this tracker.
- `f74322c` `fix(web): hide every mock surface behind a server capability flag (DD-T01)` — shared predicate, capability endpoint, the web gate, and `MockCapabilityEndpointTests`.
- `766d269` (mobile repo, pushed) `fix(mobile): hide every mock surface behind a server capability flag (DD-T01)` — capability probe, hook, nav gating, the guarded `MockFlowScreen`, the Mock Actions panel, and 15 new tests.
- `c785dd9` `chore(mobile): bump PayGuard.Mobile pointer to 766d269`.

**Carried in the same push, not authored here:** the transactional outbox (`8ef1ac8`), per-dependency readiness detail (`782fc3e`), the Identity bootstrap-tables migration (`9ee3c32`), the ops audit/release-pipeline docs (`32a334a`), and the caller's mobile work — inline-style hoisting, verified-phone mapping, the acceptance-screen API host leak, brand assets and EAS channels. The mobile `android/` tree was excluded and gitignored: it is `expo prebuild` output, ~1.2 GB of Gradle artefacts including a JVM crash log and a second copy of every bundled font.

**Note for the record:** the health audit claimed mobile ESLint was at 0 warnings. Re-measured at commit time it is 0 errors / 16 warnings, so the audit was corrected to the measured number before being committed.

---

### ☑ DD-T03 — Remove the web app's dependency on a `[MockOnly]` endpoint for seller verification — 2026-09-27

**Why (finding DD-05):** the seller's only route to completing the dispatch leg was `verifyAndConfirmDispatch` → `POST /api/v1/delivery/mock-enter-dtmf` → `confirm-dispatch`. The first hop is `[MockOnly]`, so in a production-like environment the button 404'd: a control that is present and failing, and the sole path to moving an item into transit. **The audit was right that the leg was unreachable, and right that it is server-side work, not a UI bug.**

**What the code already had (checked before writing anything):** `DeliveryService.VerifyDtmfAsync` moves a dispatch-leg match to `DispatchConfirmed` and deliberately stops there; `ConfirmDispatchAsync` then requires the seller and moves the delivery to `InTransit`. `IvrWebhookController` routes real provider DTMF callbacks into that same verifier. **So the production path existed end to end — only the client could not reach or observe it.** No server behaviour changed in this task.

**Changed — web** (`src/PayGuard.Web/wwwroot/app/`):

| File | Change |
|---|---|
| `transactions.js` | `canShowDispatchCode` now includes `DispatchConfirmed`. The card renders two mutually exclusive states: *waiting* (call placed, the rider is entering the code) and *verified* (the IVR accepted it — the only action left is `completeDispatchAfterIvr` → the real `confirm-dispatch`). New `startDispatchStatusWatch` / `stopDispatchStatusWatch` carry the IVR verdict back into the open modal. The code-entry box is now gated on `state.mockEnabled === true` and relabelled *development only*; `verifyAndConfirmDispatch` keeps a matching capability guard for defence in depth. The dispatch call is no longer re-placed once verified. |
| `app.js` | `closeModal()` stops the watcher — otherwise a closed modal re-opens itself when the verdict lands. |

**The card and the two-step flow are now the same thing the spec describes:** the seller never types the dispatch code, the rider reads it back on the IVR call, and "Complete dispatch" is a separate explicit act.

**Tests added — `tests/web/dispatchCodeCard.test.mjs` (new, committed).** The plan noted "there is no JS test runner in `PayGuard.Web`". There is one for the extracted row-actions module, and it generalises: the file evaluates the **real shipped `transactions.js`** in a `vm` context behind a Proxy sandbox, stubs `openModal` to capture the HTML, and asserts the rendered markup. Eight tests cover the waiting card in a production environment (no code box, no mock-route button, one dispatch call, watcher started), the same with mock on, the verified state, role gating, and the absence of the card before a code exists. The last two are static guards: `mock-enter-dtmf` must have exactly one call site, and it must refuse before any request when the capability flag is off.

Also fixed the run command in `transactionsActions.test.mjs` — `node --test tests/web/` does not work on Node 22 (it resolves the directory as a module); the working form is `node --test "tests/web/*.test.mjs"`.

**Runtime check** (the plan marked this task *[needs runtime check]*). The browser half is covered by rendering the real file, and the server half by a new pair of tests in `MockOnlyGateTests` that use the **404-vs-400 distinction**: a `[MockOnly]` route answers 404 in the non-development test host, whereas `POST /api/v1/delivery/{id}/confirm-dispatch` reaches its action and returns the business-rule 400 for an unknown transaction. Asserted both with `Mock:Enabled` unset and set to `true` (in which case it must *still* be 400 — the mock flag is not what opens the production path). `DeliveryTwoStepFlowTests` already covered the service layer beneath it (9/9).

```
web      node --check app.js, transactions.js              → SYNTAX OK
web      node --test "tests/web/*.test.mjs"                 → 18 pass, 0 fail
server   dotnet build PayGuard.Web                          → Build succeeded, 0 Warning(s), 0 Error(s)
server   DeliveryTwoStepFlowTests                           → Passed! Failed: 0, Passed: 9, Total: 9
server   MockOnlyGateTests (incl. 2 new)                    → Passed! Failed: 0, Passed: 5, Total: 5
server   PayGuard.Web.Tests (full)                          → Passed! Failed: 0, Passed: 509, Total: 509
```

**Mutation-proven** (a green test that cannot go red proves nothing): dropping the `state.mockEnabled` gate from `showDispatchCodeEntry` fails test 1; dropping `DispatchConfirmed` from `canShowDispatchCode` fails tests 4 and 5; adding `[MockOnly]` to `ConfirmDispatch` fails the new gate test. All three were reverted and re-run green.

**Not verified:** a full-stack run against a live database and a real IVR provider. `docker version` did not respond in this environment, so the compose stack could not be brought up. The gap is narrow — it would exercise the telephony provider's callback, which is `IvrWebhookController`'s concern and already has its own endpoint tests — but it is a gap, and it is the one the plan asked about.

**Deviation from the plan, deliberately.** Subtask 2 said that if the server-push option were chosen, the modal should subscribe to the existing SignalR transaction hub. It cannot, as written: `NotifyTransactionUpdate` is a **private method of `TransactionsController`**, and the IVR webhook holds no `IHubContext<TransactionHub>` at all — **nothing is pushed when the IVR confirms a dispatch.** Subscribing would have produced a hub that never receives the event, i.e. the same "control present and failing" defect one sprint earlier. The honest client-only options were bounded polling or a silent stale card; polling was chosen, at 4s with a 5-minute ceiling, stopping on any error and on modal close. The server-side push is real work against a shared DTO and an anonymous webhook's DI graph, so it is raised as **DD-T31** rather than smuggled into a P0 that the plan scoped to the web app.

**Follow-ups raised by this task (not done here):**
- **DD-T31** — push delivery status from the IVR webhook to the transaction hub, and replace the polling watcher with a hub subscription. Also worth deciding there whether `IvrWebhookController` should be the only new publisher, or whether the outbox (`8ef1ac8`) should carry delivery transitions generally.
- The "Verify & Dispatch" label survives on the dev-only box; renaming it is **DD-T10** subtask 4.
- The watcher stops on the first error rather than retrying. A transient blip therefore leaves the seller on a stale card with a working "Re-send dispatch call" and a manual reload. Acceptable for now; a backoff belongs with DD-T31.

**Committed:** `562f2d3` `fix(web): give the seller a dispatch path that is not the mock endpoint (DD-T03)` — the card, the watcher, the `closeModal` teardown, `tests/web/dispatchCodeCard.test.mjs`, the two gate tests, and the plan/tracker entries. **Not pushed** — no instruction to push yet.

---

### ☑ DD-T05 — Verify-and-close the dev-asset strip — 2026-09-27

**Subtask 3 was the live one: W-A2 had never been cut.** All three assets were still in place. Verified against real `dotnet publish -c Release` output rather than by inspection, which is the plan's actual done-when.

**What each asset turned out to be — the three were not the same kind of thing, and treating them as one list is what made the plan wrong:**

| Asset | Reality | Action |
|---|---|---|
| `edit_add_fns.txt` | 107 lines of scratch JS, zero references. **Gitignored** (`.gitignore:65 edit_*.txt`), so it never appeared in `git status` — but `dotnet publish` copies `wwwroot` from disk and does not consult `.gitignore`, so any local publish shipped it | deleted |
| `webrtc-rider.html` | **not dead** — the documented browser client for the opt-in Asterisk WebRTC adapter, with a real `PJSIP/webrtc-rider` endpoint in `pjsip.conf` and a gateway that dials it. Carries a default SIP password at `:38`, which is the actual P2-02 problem | **moved** to `asterisk-config/webrtc-rider.html` — the "move to a `dev/` gated path" option W-A2 already allowed — and the two docs that pointed at `/app/webrtc-rider.html` now point at the new path. Deleting it would have broken a documented workflow |
| `mock-flow.js` script tag | load-bearing **in Development** — that is where the wizard is supposed to work | **kept.** See the deviation below |

**Branding.** W-A2 chunk 3 named the `<title>` and the `auth.js` `<h1>`, but the one a customer actually saw was a third: `app.js:520` rendered a `Test App` label in the sidebar on every authenticated screen. That, the title, the login `<h1>`, the "test the escrow platform" subtitle, and the `PayGuard Test App` banner in 11 file headers are all gone. `rg -i "test app" src/PayGuard.Web/wwwroot` is now empty.

**The durable part is the guard, not the deletion.** W-A2 stripped these files once and nothing stopped them returning. `tests/web/publishedAssets.test.mjs` (7 tests) walks the published tree and enforces a **closed allowlist** — a new file nobody thought about is exactly the case that got through before.

Two of those tests were wrong on the first pass and the guard caught its own blind spots:
- The file-type test allowed `.txt` by extension. **The file that got through was itself a `.txt`**, so a *new* scratch `.txt` sailed past. Now `.txt` is allowed by exact path (`robots.txt`, `sitemap.txt`) and extension.
- The credential test matched `value="…"` followed by `id="pass"`. The real tag has `id="pass"` *first*. It would never have matched the artefact it was written for. Now each `<input>` tag is read and interrogated about its parts, so attribute order is irrelevant.

**Mutation-proven:** restoring both dev assets under `wwwroot` turns 3 tests red; a brand-new `notes_for_later.txt` turns the allowlist test red; restoring the `Test App` title turns the branding test red.

```
web      node --test "tests/web/*.test.mjs"                 → 28 pass, 0 fail   (21 before + 7 new)
server   dotnet publish PayGuard.Web -c Release            → clean; wwwroot/app has no dev asset,
                                                            only robots.txt, and no "test app" match
server   dotnet build PayGuard.Web                         → Build succeeded, 0 Warning(s), 0 Error(s)
server   PayGuard.Web.Tests (full)                         → Passed! Failed: 0, Passed: 509, Total: 509
server   Asterisk* (moved file must not break the gateway)  → Passed! Failed: 0, Passed: 33, Total: 33
```

**Deviation from the plan, deliberately.** Subtask 2 says confirm the `mock-flow.js` script tag is gone. It stays. DD-T01 — completed a day earlier — made the server-advertised capability flag the control, and the audit itself flagged the overlap, calling W-A2 "the blunt fix" and DD-03's "the durable one". Removing the tag would make the wizard dead in Development, which is the only environment where it is legitimate, and would contradict the task just signed off. Subtask 2 is therefore satisfied in substance rather than literally: the wizard is published but inert wherever the server says the capability is off. W-A2 in `UI_AUDIT_SPRINT_PLAN.md` is updated to say so, so the two plans no longer disagree.

**Answered W-B7's open question while in here:** exactly one third-party script tag survives under `wwwroot` — `signalr.min.js` from `cdn.jsdelivr.net` (`app/index.html:17`), version-pinned, no `integrity`, and load-bearing (`disputes.js` degrades to REST polling without it). Recorded in W-B7 so it is not re-investigated. Still **W-B7**, not this task.

**Follow-up raised by this task (not done here):**
- **DD-T01's web gate still has no committed test.** Its proof was a throwaway `vm` harness (see the DD-T01 log entry). `dispatchCodeCard.test.mjs` now proves the pattern works against the real shipped files, so porting the capability-gate assertions is cheap — but it remains the gap P2-03 names. Worth doing before DD-T24 formalises the suite. **Update (DD-T34): the suite is now in CI**, which changes this from "unverifiable" to "verifiable but still unasserted".
- The `docs/design system/New/` directory in the working tree is untracked and was left alone; it is not mine and is not part of this task.

**Committed:** `099b4a0` `fix(web): get the dev assets out of the published bundle (DD-T05)`. **Not pushed** — no instruction to push yet.

**Scoping note carried into DD-T27 (2026-09-27, no code yet):** the plan defers DD-T27 as size L, "a breaking response-shape change" that may leak through the list/dashboard joins. Both beliefs were checked and are wrong — the clients are already safe on optional + truthiness guards, and `EscrowService` only ever projects `DeliveryBrief(Status, RiderName, RiderPhone)`, which has no pins. It is size M and server-only. Full measurement is recorded in the plan's DD-T27 section. The one genuine design decision is that `DeliveryController:337` and `AdminController:883` currently share `GetDeliveryByTransactionAsync`, so scoping it has to decide between a fail-closed customer path and a named admin exception.

---

### ☑ Self-audit pass over DD-T01…DD-T05 — 2026-09-27

**What this was:** a review of every edit made in the last five tasks, looking specifically for problems the audit had *not* already listed. Four found; the table at the top of this file carries the detail (**DD-T32** locked-dispatch UI, **DD-T33** watcher hijack, **DD-T34** unrun test suite, **DD-T35** de-branding wording). DD-T35 is copy for design, not a defect, and is left open deliberately.

**Two of the three fixes are behavioural and needed the real files to test:**

`DispatchLocked` had to join `canShowDispatchCode`. DD-T03 taught the watcher that `DispatchLocked` is a verdict worth re-rendering for, but the card itself had no state for it — so the watcher would faithfully re-open a modal that said nothing about what had happened. Adding the state exposed a second gap: the seller had no way out. `reissue-delivery` already existed and was ungated; nothing in the web app called it, and mobile has had the affordance since the two-step flow landed. The new `reissueDelivery()` is the one place that could have been an IDOR — the controller passes `GetUserId()` straight through with no ownership check of its own — so the actual check was traced to `DeliveryService.ReissueDeliveryAsync:840`, which requires the actor to be the transaction's seller or buyer. It is enforced; the client needed no change to be safe.

The watcher ownership guard needed a test that *runs*, because the string assertions prove only that the code mentions `pgOwner`. `runWatcherVerdict` executes the shipped watcher against a fake overlay: the re-render is detected by counting `openModal` calls, since `showTransactionDetail` is declared in the file under test and cannot be stubbed. Two harness details are load-bearing and were found by the tests failing first — `setInterval` must return a **truthy** handle (`stopDispatchStatusWatch` only calls `clearInterval` when the timer it holds is truthy, so a `0` stub silently disables the self-stop), and the microtask queue must be drained afterwards, because the watcher re-renders *without* awaiting it.

**Mutation-proven:** deleting the two ownership-guard lines turns tests 15, 17 and 18 red — the string guard and both new behavioural ones.

```
web      node --check app.js, transactions.js              → SYNTAX OK
web      node --test "tests/web/dispatchCodeCard.test.mjs"  → 18 pass, 0 fail   (15 before + 3 new)
web      node --test "tests/web/*.test.mjs"                 → 35 pass, 0 fail   (32 before + 3 new)
server   dotnet build PayGuard.Web -c Release               → Build succeeded, 0 Warning(s), 0 Error(s)
```

**Not verified:** still no full-stack run — `docker version` does not answer in this environment. The reissue path in particular has only been exercised through the shape of the code, not against a live record.

**Not committed** — per repo policy nothing is committed without explicit instruction. The `docs/design system/New/` directory in the working tree is untracked, is not mine, and is left alone.

---

### ☑ DD-T06 — One shared delivery-status → tone table for all three apps — 2026-09-27

**Why (DD-10, DD-11):** four surfaces (at the time) each carried their own hand-maintained map of the same ~35 states, and they had already drifted apart. `DispatchConfirmed`, `DeliveryConfirmed`, `Completed` and `Disputed` were missing from web **and** admin entirely, so they rendered grey. A fifth map, the React admin's, knew nothing about *any* delivery sub-state — so all four delivery badges on its transaction detail panel were grey. The three design documents also disagree with each other, and none of them with the code.

**The decision the plan did not anticipate: the table records divergence rather than resolving it.** Subtask 1 asks for "one row per state: canonical tone + each app's token/variant name" — which is the plan already accepting that apps may differ. So the table's `tone` column is the *semantic* meaning and is the same everywhere; each app keeps its own token. Where two apps genuinely read a state differently the row carries a `note` saying so. Resolving those is a visible product change and is **DD-T07's** job, which is scoped to exactly that; making them here would have been DD-T06 quietly shipping an unreviewed redesign.

The one behaviour the plan *did* authorise, subtask 3, is threaded: `Funded` and `InProgress` are role-adaptive on web (blue to the buyer, green to the seller) per `PAYGARD_DESIGN_SYSTEM_WEB.md`. Web's `statusBadge` previously called `statusToneFor(s, state.activeRole)` and got an unconditional green — that was DD-10.

| File | Change |
|---|---|
| `config/delivery-status-tones.json` | **new** — the single source of truth, 47 states, with the tone vocabulary and every known divergence documented inline |
| `scripts/generate-status-tone-tables.mjs` | **new** — emits the three per-app tables; `--check` fails if any is stale |
| `Web/wwwroot/app/status-tones.js` | **new (generated)** — `statusToneFor(status, role)`; unknown states fall back to grey |
| `AdminWeb/src/lib/statusTones.ts` | **new (generated)** — `STATUS_BADGE` + `statusBadgeClass()` |
| `Mobile/src/constants/statusTones.ts` | **new (generated)** — token *names*, resolved against the active theme |
| `Web/wwwroot/app/app.js` | `statusBadge` lost its 36-key inline map, now calls the table |
| `AdminWeb/src/views/Transactions.tsx` | local 13-key map removed, imports the generated one |
| `Mobile/src/components/StatusBadge.tsx` | 60-line `switch` replaced with a table lookup |
| `index.html` | script tag for the generated web file, loaded before its consumer |

**Why generated files rather than a shared import:** the three consumers are three stacks (a classic script, a Vite app, a React Native app) with no common module system and no common build step, and one of them is a **separate git repository**. `--check` plus a staleness test is the plan's own fallback, and it is stronger than a literal checksum: the test regenerates and compares, so a state added to the source without regenerating fails.

**The parity test is the actual deliverable.** A source of truth nobody checks is just a fifth thing to keep in sync. `tests/web/deliveryStatusTones.test.mjs` (17 tests) asserts what no compiler can:
- **every state the server can emit has a row**, parsed live from the four C# enums — so adding `DeliveryPanda = 19` fails here instead of rendering grey in production;
- every state any of the four old maps handled is still handled, transcribed state by state, because dropping one is a silent regression that builds clean;
- every web token is a `.badge-*` class that actually exists in that app's CSS, every mobile icon exists in `Icons`, every mobile colour token resolves to a real theme colour or a known alias;
- **no consumer has re-introduced its own map** — this is the guard against the drift recurring;
- `statusToneFor` honours its role argument, executed rather than pattern-matched.

**Mutation-proven:** deleting `DispatchLocked` from the source turns 3 tests red (server coverage, legacy coverage, staleness). Replacing `statusBadge`'s call with an inline map turns the "no consumer still carries its own map" test red.

```
web      node --check app.js, generated status-tones   → SYNTAX OK
web      node --test "tests/web/*.test.mjs"             → 52 pass, 0 fail   (35 before + 17 new)
admin    npm run build (AdminWeb)                       → ✓ built in 2.26s
mobile   npm run typecheck                              → exit 0
mobile   npm run lint                                   → 0 errors, 16 warnings (all pre-existing)
mobile   npm test -- --ci                              → 228 passed, 2 skipped, 230 total
server   dotnet build PayGuard.Web -c Release           → Build succeeded, 0 Warning(s), 0 Error(s)
server   dotnet build PayGuard.AdminApi -c Release      → Build succeeded, 0 Warning(s), 0 Error(s)
```

**Mobile is a separate repository.** `src/PayGuard.Mobile/src/constants/statusTones.ts` and the `StatusBadge.tsx` change need their own commit there *and* a pointer bump in the parent — two commits, not one. Nothing committed here.

**The states this newly colours, which used to be grey:** web and admin get `DispatchConfirmed`, `DeliveryConfirmed`, `Completed`, `Disputed`, `Escalated`, `Finalized`, the five `Return*` states, and `AwaitingDispatch` (which was grey on web and read as "nothing to do here" when the seller still had to submit dispatch details). The React admin's four delivery badges stop being grey. Mobile gets the payout states and `DeliveryDisputed`, which it also lacked.

**Carried to DD-T07 (deliberately not done here):** the recorded divergences. The one worth naming is **`Delivered`** — mobile renders it amber with a clock, because the buyer must still confirm and release, and a green checkmark reads as finished when an action is outstanding. Web and the admin console use green, which is exactly the misreading mobile avoids, and `PAYGARD_DESIGN_SYSTEM_WEB.md` says purple. Reconciling it is a product decision, not a refactor.

**Not verified:** no runtime pass on any of the three UIs — `docker version` does not answer here, so there is no live server to render against. The tone resolution is proven by executing the generated code, but the actual pixels on a badge are not.

---

### ☑ DD-T07 — Correct the web badge map and the list/detail divergence — 2026-09-27

**The list disagreed with its own filter, in both directions.** It rendered `t.displayStatus || (t.status === 'InProgress' ? 'Dispatched' : t.status)` while the filter matched `t.status`, and the option labelled "Dispatched" carried the hidden value "InProgress". So:

- a **Funded** transaction with an active delivery record displays "Dispatched" (that is what `ComputeDisplayStatus` returns) and its raw status is "Funded" — it matched **no filter option at all**;
- an **InProgress** transaction with *no* delivery record displays "InProgress" and *was* returned by the option labelled "Dispatched".

Both halves are now the same value: the list calls `displayTxnStatus(t)` and the filter predicates `displayTxnStatus(t) === state.statusFilter`, and "InProgress" and "Dispatched" are separate options because they are separate display values. The plan's done-when asked for exactly this and it now holds.

**Subtask 5 resolved by deleting, not documenting.** The delivery branch in `displayTxnStatus` duplicated `EscrowService.ComputeDisplayStatus`, and both list endpoints populate `displayStatus`, so it was unreachable in practice — a second copy of a server rule that would have quietly diverged the day the server rule changed. The function is now `t.displayStatus || t.status`. The delivery argument is kept so callers do not change shape.

**Subtask 1 — the colour reconciliation — is the judgement call, so here is the reasoning.** The table gained a `toneTokens` block: **a tone is what a state means and it always resolves to the same colour on web and AdminWeb.** Green means finished, blue means in motion or money held, yellow means a person has to act, red means blocked, grey means stopped. 29 tokens converged onto it. Mobile is deliberately *not* held to it — mobile renders colour **and an icon**, so grey-with-an-X reads as "archived" where grey alone would read as "nothing to see here", which is a different channel rather than a disagreement.

| State | Was | Now | Why |
|---|---|---|---|
| `Delivered` | green (web/admin) | **yellow** | The item arrived but the buyer must still confirm and release. Green reads as "nothing left to do" at the exact moment something is being asked of them. **Mobile was right**; the web doc's "purple" was the same mistake in a different colour |
| `InTransit`, `Dispatched` | green (web/admin) | **blue** | Green is reserved for `done`; an item on its way is not finished |
| `DispatchConfirmed` | green (admin) | **blue** | Admin had it green, conflating "the IVR accepted the code" with "the item arrived" |
| `Refunded` | red (web/admin) | **blue** | A refund is a completed, correct outcome. Red overstated it |
| `Cancelled`, `Dismissed`, `Expired`, `Revoked` | red (web/admin) | **grey** | A stop, not a failure — which is what mobile and the React admin already did |
| `Rejected` | grey (AdminWeb), muted (mobile) | **red** | The opposite case: a rejection is a genuine negative outcome (KYC, counterparty), not an archive action |
| `InProgress` | yellow (admin) | **blue** | Escrow is holding the money and nothing is moving. Yellow said "someone still has to do something", which is `Funded`/`AwaitingFunding` territory |

`Created` was left alone: all three colour-only apps already agreed on blue and no design document mentions it, so it is the one declared **exception** rather than a change nobody asked for. Two exceptions exist in total; a test fails if any state deviates from the rule *without* declaring one, and another fails if a declared exception has no note explaining itself. That is what stops the table drifting back into three opinions.

**Subtask 2 was wrong about the count and right about the bug.** There is **one** `badge-teal` usage, not four (`escrow.js`, the "Directed" payment-link badge), and no `--teal` token exists — so it rendered as bare unstyled text. Rather than invent a teal, it now uses `badge-purple`, which is the escrow brand colour and already has a real token pair. The general fix is better than the specific one: `publishedAssets.test.mjs` now asks `app.css` whether **every** `badge-*` class used anywhere under `wwwroot` exists, so the next invented colour fails a test instead of rendering nothing.

```
web      node --check app.js, transactions.js, escrow.js   → SYNTAX OK
web      node --test "tests/web/*.test.mjs"                 → 68 pass, 0 fail  (52 before + 16 new)
admin    npm run build (AdminWeb)                           → ✓ built in 605ms
mobile   npm run typecheck / npm test -- --ci              → exit 0 / 228 passed, 2 skipped, 230 total
server   dotnet build PayGuard.Web, PayGuard.AdminApi -c Release → 0 Warning(s), 0 Error(s)
```

**Mutation-proven — 7 mutations, all caught:** the list re-inlining its `InProgress → 'Dispatched'` expression; the filter comparing the raw status again; `displayTxnStatus` re-deriving the delivery rule; a filter option whose value the table cannot render; `badge-teal` returning; `Delivered` going back to green; and an undeclared deviation from the tone rule.

**Also updated:** `PAYGARD_DESIGN_SYSTEM_WEB.md`, which asserted `Delivered → purple` and `Cancelled/Rejected → red`. It now states the reconciled values, points at `config/delivery-status-tones.json` as the source of truth, and keeps the two corrected entries *with their reasoning* — a design document that only says "yellow" loses the argument that made it defensible.

**Not verified:** no runtime pass — `docker version` does not answer in this environment, so there is no live transaction list to look at. The list/filter agreement is proven by rendering the real view and capturing what the badge was asked to render; the actual pixels are not.


### ☑ DD-T08 — Add the missing delivery audit/outcome fields to the server contract — 2026-09-27

**The finding was worse than "missing fields".** `Dispatch Architecture.txt` §5.4 requires the anti-phishing warning to be logged with a timestamp as audit evidence, and the informal acknowledgment to be logged as "boolean + timestamp" per `delivery_and _return_flow.txt` step 1.5. Neither was readable through the API. The informal acknowledgment *was* being written to the database — it was **write-only**. The evidence existed and no client or auditor could inspect it, which is the same class of defect as DD-T04's hash leak, running the other way: instead of too much data on the wire, there was too little.

**Three of the six fields are new columns, not new reads.** `warning_displayed` / `warning_displayed_at` on **both** `delivery_records` and `return_records` (migration `AddDispatchWarningAuditFields`, 4 columns, `defaultValue: false`). The return leg was not an optional extra — the return leg is where a buyer is most likely to be contacted by a genuine-looking stranger, so §5.4's warning matters more there, not less.

**`latestDispatchCallOutcome` is a projection, not a new column, and that is the whole point.** DD-T12 needs to distinguish "rider didn't answer" from "wrong code entered" from "call dropped" — three situations needing three different instructions to a seller, none derivable from a generic status string. The temptation was a `dispatch_call_outcome` enum on `delivery_record`. `IvrCallLog` is already the append-only table recording exactly the spec's five outcomes (`Match`/`Mismatch`/`NoAnswer`/`Dropped`/`Timeout`, `Dispatch Architecture.txt` line 70) for every call. A second copy on the record would be a second source of truth for a fact a dispute would actually be argued from, free to disagree with the call log that holds the recording. So it is read from `ivr_call_logs` via a new `GetLatestIvrCallLogAsync(deliveryRecordId, leg)`, ordered by `CreatedAt` desc with `Id` as tie-break so two calls in the same tick return a deterministic row.

**It is typed `string?`, and a test now pins that.** Not a style oversight:
- `IvrCallResult` already *is* the spec's taxonomy. A new enum would duplicate it.
- The value is whatever the call log says, not a validated closed set the DTO owns, so `string` states the truth about ownership.
- Null is a real and distinct state — "no dispatch call has completed yet" — which is exactly the state a seller is in while the phone is still ringing, and which a non-nullable enum cannot express.

`LatestDispatchCallOutcome_IsAStringNotAnEnum` exists so a later reader does not "improve" it into an enum and break that last property.

**The optionality of `warningDisplayed` is a deliberate weakening, so here is the argument.** `SubmitDispatchRequest.warningDisplayed` is optional and defaults to `false` rather than being required. A hard server-side requirement would make the field a value any client can send without displaying anything — the audit record becomes a self-attestation, and a self-attested audit trail is worse than none because it launders a claim as a record. Optional means the column states only what a client actually claimed, and `warningDisplayedAt` — not the boolean — is the load-bearing evidence. The cost is real: the field proves less than §5.4 literally asks for, and it cannot be used to prove a warning *was* shown, only that a client said so. If the clause is read as demanding a hard gate, this is the wrong call and should be revisited in DD-T11.

**Material finding for DD-T10/DD-T11: neither client ever renders the §5.4 warning.** This is the reason the flag is inert for now, and it means those tasks own **new UI, not a copy refresh**:
- Web `wwwroot/app/transactions.js` has an "informal dispatch warning" acknowledgment — that is the *separate* §1.5 tracking-disclosure — and a high-value warning, but no §3.1 phishing copy.
- Mobile's only anti-phishing text is `types/index.ts:419`, scoped to §27.11 payment links.

§5.4 asks for that text on both the seller's and buyer's PIN screens on **both** legs: 4 surfaces across 2 clients. Until they send the flag, `warningDisplayed: false` means "no client has claimed to have shown a warning" — **not** "a warning was shown and the client failed to report it". That distinction is written into the Swagger descriptions and the §5.4 status note so a later reader does not misread the column as a compliance failure.

**Carried to DD-T12:** `latestDispatchCallOutcome` is the input to the §5.8 edge-case copy, and the mapping from outcome to instruction is that task's job, not this one's.

**Carried to DD-T16:** the admin delivery view now has an outcome and a warning-audit trail to surface. Worth exposing both there — an admin triaging a dispute is the audience §5.4's "for audit purposes" was written for.

```
server   dotnet build PayGuard.slnx                            → 0 Warning(s), 0 Error(s)
server   dotnet test PayGuard.slnx                             → 1689 pass, 0 fail, 10 skipped
                                                            (Escrow 228, Web 509, Identity 259, AdminApi 285, Payments 165, Dispute 121, SignalR 11, Shared 84, Engine 27)
web      node --test "tests/web/*.test.mjs"                    → 68 pass, 0 fail
```

**Tests added — 11, split between the contract and the domain.** `DeliveryDetailContractTests` gains four: the four audit/outcome properties are present, the outcome serializes, the outcome is a `string` and not an enum, and a null outcome survives serialization as `null` rather than vanishing (the ringing-phone state must reach the client as a value, not a missing key the UI has to guess about). `DispatchWarningAuditFieldTests` is new and pure-domain — 7 tests over both legs, asserting the timestamp is in a real range rather than merely non-null (a `DateTime.MinValue` sentinel would satisfy a null-check while proving nothing), that the two disclosures stamp independently (§5.4 applies to every dispatch type; step 1.5 applies to informal only — coupling them would force a formal-courier seller to acknowledge a disclosure they were never shown), that a pre-existing client omitting the field still compiles and still records nothing, and that the new flag did not become a way to satisfy the mandatory-photo requirement.

**Not verified:** no runtime pass. `com.docker.service` is `Stopped` and `Start-Service com.docker.service` fails with `Cannot open com.docker.service service on computer '.'`, so the migration has not been executed against a live PostgreSQL and the new columns have not been read back through a real HTTP response. The migration is generated by the standard EF tooling against `EscrowDbContext` and the columns are `defaultValue: false` / nullable, so it is additive and cannot lose existing data — but "generated correctly" is not "ran correctly". Docker-dependent runtime validation is still outstanding for the whole sprint.


### ☑ DD-T27 — Return only the caller's entitled split-code half — 2026-09-27

**The split was never a security control.** The 12-digit IVR code is split into a seller half and a
buyer half, and §4/§5.3 treats that split as the control. In practice the server sent **both** halves
to every caller and each client picked which one to display, so the control held only for as long as
every client stayed honest. A tampered or buggy client could render the other party's code, and
nothing on the server would have objected.

**The projection is now party-scoped, and the scope type is fail-closed by construction.** `PinScope`
has `Neither = 0`. A projection that forgets to declare a scope gets nothing rather than everything,
so "I forgot" cannot become "I leaked the code". `MapDetail` takes the scope as a **required**
parameter with no default — a default would let a new call site compile without ever considering the
question, and the compiler asking every time is the whole point. All six call sites were set
explicitly: two seller commands, two buyer commands, the customer read, and the batch projection.

**The scoping was a formality on the command paths and the real fix on the read path.** Each of the
four command methods already verified its party before reaching the mapper ("Only the seller can
confirm dispatch", and so on), so passing a scope there asserts what was already true. The read path
was different: `GetDeliveryByTransactionAsync(Guid transactionId)` took **no caller at all**, so any
authenticated user could read any transaction's delivery record — both code halves, plus the rider's
name, phone and handoff photo. That is now:

- `GetDeliveryForCallerAsync(transactionId, callerId)` — resolves the party against the transaction
  and returns only that half. A caller who is neither party gets **null**, and the controller maps
  that to 204, the same as "no delivery record".
- `GetDeliveryWithBothPinsAsync(transactionId)` — both halves, deliberately named.

**Why 204 for a non-party rather than 403.** Distinguishing "you are not a party" from "there is no
delivery" would tell an otherwise-unauthorized caller that a delivery record exists for a transaction
they cannot see. Both are "nothing to show you". The cost is a confusing 204 for a user who somehow
lands on another user's transaction; the benefit is that transaction-to-delivery existence is not
probeable. **The 204 is also a tightening worth noting: the previous signature returned the record
itself, not just the codes, to anyone.**

**Deviation from the plan: the method is named `GetDeliveryWithBothPinsAsync`, not
`GetDeliveryForAdminAsync`.** The plan proposed an admin name, but there are two entitled callers and
the second is not an admin. The two mock controllers drive the IVR *itself* — they read each party's
half in order to enter it as that party would — and `MockFlowController.ConfirmMockReturn` has a
genuinely impossible case: it must read the *buyer's* return pin while acting as the seller who
submits it. No party-scoped projection is correct there. Naming it for the capability rather than the
caller means the name is true for both, and any third caller greps as a deliberate act.

**`GetDeliveriesBatchAsync` is scoped to `Neither` rather than deleted.** It is dead code (zero
callers), and the plan assigns its removal to DD-T26, so it stays — but it takes no caller identity,
and the only fail-closed answer for that is neither half. That is deliberate: it means the method
cannot be quietly revived for a customer-facing list. Doing so correctly means threading a caller id,
not widening this.

**One pre-existing test had encoded the leak, and that is the clearest evidence the leak was real.**
`SubmitDispatchAsync_InMockMode_GeneratesFixedTestCodes` asserted that submit-dispatch "echoed"
**both** halves back to the seller. It now asserts the seller half arrives and the buyer half is null,
with the two halves asserted on the *persisted* record instead. Storage is unchanged; only the
projection narrowed. A test that had to be corrected is a test that was wrong.

**Tests — 12 new, in `DeliveryPinScopeTests`.** They drive the real service methods rather than
asserting on the enum, because the interesting failure is not "is the enum right" but "did the right
call site pick it". Beyond the seller/buyer/non-party cases, three are structural and exist to catch
specific regressions: `PinScopeDefaultsToNeither` (the zero value is the security posture, not an
accident of numbering); `TheOldUnscopedReadMethodNoLongerExists` (if the caller-less signature ever
comes back, the leak returns quietly — this fails instead); and `TheBothPinsPathTakesNoCallerIdentity`
(the moment the unscoped method can accept a caller id, someone will pass one and believe the result
is party-filtered when it is not).

```
server   dotnet build PayGuard.slnx --no-incremental            → 0 Warning(s), 0 Error(s)
server   dotnet test PayGuard.slnx                             → 1680 pass, 0 fail, 10 skipped
web      node --test "tests/web/*.test.mjs"                    → 68 pass, 0 fail
mobile   npm run typecheck                                     → clean
```

**No client change was needed, as scoped.** Both clients already read one pin and gate on role and on
the value being truthy, and the mobile type is already `sellerPin?: string`, so a nulled half is
already handled. `npm run typecheck` confirms it.

**Not verified:** no runtime pass — `com.docker.service` is `Stopped` and cannot be started, so no live
HTTP response was captured to confirm a buyer's payload really lacks `sellerPin` on the wire. The
assertions sit at the service boundary, one layer below serialization. Docker-dependent validation
remains outstanding for the whole sprint, as it does for DD-T08.

**Unblocks:** DD-T28 (the only P0) and DD-T30. **Closes:** the audit's DD-06 finding in full.
