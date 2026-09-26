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
| **Sprint** | **D1 — Blockers** |
| **Current task** | ☑ **DD-T04** — stop sending `FullCodeHash` to clients (just completed) |
| **Next up** | **DD-T01** (P0, M — needs a new server endpoint for the mock-capability flag) → **DD-T05** (P0, S — verify-and-close `W-A2`) |
| **Blocked on a human** | **DD-D0** — the five `DEC-*` decisions (audit §4). Blocks DD-T03, DD-T08, DD-T18, and parts of DD-T10 |
| **P0 open** | 2 of 5 (DD-T01, DD-T05; DD-T03 waits on DEC-2) |
| **Overall** | 2 / 27 tasks done · 0 decisions signed off |

**Critical path:** DD-D0 → DD-T01 → DD-T08 → DD-T11 → DD-T15. Everything else can run in parallel with a second pair of hands.

---

## Sprint D0 — Decisions (no code)

| # | Task | Sev | Closes | Depends on | Status | Evidence |
|---|---|---|---|---|---|---|
| DD-D0 | Sign off DEC-1 … DEC-5 (split-code length, delivery call direction, acknowledgment gating, photo exemption, slip instruction) | P0 | audit §4 | — | ⏸ | Awaiting product sign-off. DEC-2 is a fraud-model decision, not a UI one |

## Sprint D1 — Blockers

| # | Task | Sev | Closes | Depends on | Status | Evidence |
|---|---|---|---|---|---|---|
| DD-T01 | Gate every mock surface behind a server capability flag | P0 | DD-01, DD-02, DD-03 | — | ☐ | |
| DD-T02 | Delete the "Expected code" hint from both code-entry UIs | P0 | DD-04 | — | ☑ | `rg 'Expected code' src/PayGuard.Web/wwwroot/app src/PayGuard.Mobile/src` → **0 matches**; mobile `npm run typecheck` / `npm run lint` / `npm test -- --ci` all pass — see Log |
| DD-T03 | Remove the web app's dependency on a `[MockOnly]` endpoint for seller verification | P0 | DD-05 | DD-D0 (DEC-2) | ⏸ | |
| DD-T04 | Stop sending `FullCodeHash` to clients | P0 | DD-06 | — | ☑ | 4 contract tests pass, one proven to fail on regression; escrow 216/216, web 501/501, full solution builds — see Log |
| DD-T05 | Verify-and-close the dev-asset strip | P0 | P2-02 | existing `W-A2` | ☐ | |

## Sprint D2 — Shared foundations

| # | Task | Sev | Closes | Depends on | Status | Evidence |
|---|---|---|---|---|---|---|
| DD-T06 | One shared delivery-status → tone table for all three apps | P1 | DD-10, DD-11 | — | ☐ | Feeds existing `A-A8` |
| DD-T07 | Correct the web badge map and the list/detail divergence | P1 | DD-10 | DD-T06 | ☐ | |
| DD-T08 | Add the missing delivery audit/outcome fields to the server contract | P1 | DD-08, DD-24 | DD-D0 (DEC-3) | ⏸ | |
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
| DD-T18 | Real photo capture, and the slip instruction | P1 | DD-22 | DD-D0 (DEC-4, DEC-5) | ☐ | |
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
| DD-T27 | Return only the caller's entitled split-code half | P1 | DD-06 (remainder) | — | ☐ | Raised by DD-T04; breaking response shape, sequenced after D1 |

---

## Verifier quick reference

| Area | Command | Run from |
|---|---|---|
| Mobile types / lint / tests | `npm run typecheck` · `npm run lint` · `npm test -- --ci` | `src/PayGuard.Mobile` |
| Admin build (typecheck + Vite) | `npm run build` | `src/PayGuard.AdminWeb` |
| Backend | `dotnet build` · `dotnet test tests/PayGuard.Web.Tests/PayGuard.Web.Tests.csproj` | repo root |
| Web JS tests (not yet in CI) | `node --test tests/web/` | repo root |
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

