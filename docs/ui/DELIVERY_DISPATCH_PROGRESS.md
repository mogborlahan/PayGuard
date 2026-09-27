# Delivery & Dispatch — Implementation Tracker

> **Plan:** `DELIVERY_DISPATCH_SPRINT_PLAN.md` · **Findings:** `DELIVERY_DISPATCH_UI_AUDIT.md`
> **Started:** 2026-09-26 · **This file is the scoreboard.** It churns; the plan and audit do not.
> **Rule:** a box is only ticked when the task's verifier has been run and its real output is pasted in the Evidence column. No tick, no claim.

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
| **Sprint** | **D1 — Blockers** (D0-F is specced and waiting on DD-T01) |
| **Current task** | ☑ **DD-T05** — dev-asset strip (just completed) |
| **Next up** | **DD-T08** (P1 — missing delivery audit/outcome fields; unblocked by DEC-3) → **DD-T27** (P1 — the split-code half, which gates DD-T28/T30) → **DD-T28** (P0, L — inbound delivery leg) |
| **Blocked on a human** | **Nothing** |
| **P0 open** | 1 of 5 — DD-T28, waiting on DD-T27 (P1) |
| **Overall** | 5 / 31 tasks done · **5 / 5 decisions signed off** |

**Critical path:** DD-D0 → DD-T01 → DD-T08 → DD-T11 → DD-T15. Everything else can run in parallel with a second pair of hands.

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
| DD-T06 | One shared delivery-status → tone table for all three apps | P1 | DD-10, DD-11 | — | ☐ | Feeds existing `A-A8` |
| DD-T07 | Correct the web badge map and the list/detail divergence | P1 | DD-10 | DD-T06 | ☐ | |
| DD-T08 | Add the missing delivery audit/outcome fields to the server contract | P1 | DD-08, DD-24 | DD-D0 ✅ (DEC-3) | ☐ | Unblocked 2026-09-26 |
| DD-T09 | Decide the admin delivery surface (build vs defer) | P1 | DD-28 | — | ☐ | |

## Sprint D3 — The IVR flow, done correctly

| # | Task | Sev | Closes | Depends on | Status | Evidence |
|---|---|---|---|---|---|---|
| DD-T10 | Remove the verification auto-chains; require the explicit completion step | P1 | DD-17 | DD-T02 | ☐ | |
| DD-T11 | Ship the anti-phishing copy and log that it was shown | P1 | DD-08 | DD-T08 | ☐ | |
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
| DD-T27 | Return only the caller's entitled split-code half | P1 | DD-06 (remainder) | — | ☐ | Raised by DD-T04; breaking response shape, sequenced after D1. Also a hard prerequisite for DD-T30 |

## Sprint D0-F — Decision follow-through

Raised by `DD-D0` on 2026-09-26. Three of the five decisions turned out to need code, not just spec amendments.

| # | Task | Sev | Closes | Depends on | Status | Evidence |
|---|---|---|---|---|---|---|
| DD-T28 | Wire the inbound delivery leg; delete the outbound one | **P0** | DEC-2 | DD-T01, DD-T27 | ☐ | Security control specified in §4/§5.3 but never built — ANI binding is not in force today |
| DD-T29 | Remove the `FORMAL_COURIER` handoff-photo exemption | P1 | DEC-4 | DD-T18 | ☐ | Makes courier dispatch harder to complete until real capture lands — accepted deliberately |
| DD-T30 | Mint the split code when the dispatch form opens | P1 | DEC-5 | DD-T27 | ☐ | Includes abandoned-form expiry, or every abandoned form leaks a live code |

---

## Raised during implementation

Not part of any sprint. Added when a task finished and left something real behind.

| # | Task | Sev | Closes | Depends on | Status | Evidence |
|---|---|---|---|---|---|---|
| DD-T31 | Push delivery status from the IVR webhook to the transaction hub, and replace the DD-T03 polling watcher with a subscription | P1 | — | DD-T03 | ☐ | Raised 2026-09-27. `NotifyTransactionUpdate` is private to `TransactionsController`; the IVR webhook holds no `IHubContext<TransactionHub>`, so **nothing is pushed when the IVR confirms a dispatch** — the hub the plan assumed already carries this event does not. DD-T03 shipped bounded polling instead |

---

## Verifier quick reference

| Area | Command | Run from |
|---|---|---|
| Mobile types / lint / tests | `npm run typecheck` · `npm run lint` · `npm test -- --ci` | `src/PayGuard.Mobile` |
| Admin build (typecheck + Vite) | `npm run build` | `src/PayGuard.AdminWeb` |
| Backend | `dotnet build` · `dotnet test tests/PayGuard.Web.Tests/PayGuard.Web.Tests.csproj` | repo root |
| Web JS tests (not yet in CI) | `node --test "tests/web/*.test.mjs"` | repo root |
| API path contract (in CI) | `node scripts/check-api-path-contract.mjs` | repo root |

**Mobile is a git submodule** (`src/PayGuard.Mobile`, its own repository). A change there needs its own commit in that repo *and* a pointer bump in the parent — two commits, not one.

---

## Log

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
| DEC-4 | **Photo mandatory for every dispatch type, `FORMAL_COURIER` included** *(against recommendation)* | 3 clients → **DD-T29** |
| DEC-5 | **Mint the split code before the form completes** *(against recommendation)* | server + 2 clients → **DD-T30** |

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
- **DD-T01's web gate still has no committed test.** Its proof was a throwaway `vm` harness (see the DD-T01 log entry). `dispatchCodeCard.test.mjs` now proves the pattern works against the real shipped files, so porting the capability-gate assertions is cheap — but it remains the gap P2-03 names. Worth doing before DD-T24 formalises the suite.
- The `docs/design system/New/` directory in the working tree is untracked and was left alone; it is not mine and is not part of this task.

**Committed:** `099b4a0` `fix(web): get the dev assets out of the published bundle (DD-T05)`. **Not pushed** — no instruction to push yet.

**Scoping note carried into DD-T27 (2026-09-27, no code yet):** the plan defers DD-T27 as size L, "a breaking response-shape change" that may leak through the list/dashboard joins. Both beliefs were checked and are wrong — the clients are already safe on optional + truthiness guards, and `EscrowService` only ever projects `DeliveryBrief(Status, RiderName, RiderPhone)`, which has no pins. It is size M and server-only. Full measurement is recorded in the plan's DD-T27 section. The one genuine design decision is that `DeliveryController:337` and `AdminController:883` currently share `GetDeliveryByTransactionAsync`, so scoping it has to decide between a fail-closed customer path and a named admin exception.

---

