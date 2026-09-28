# PayGuard — Delivery & Dispatch UI Conformance Audit

> **Date:** 2026-09-26
> **Reviewer:** Kilo (static, read-only code review of `main` @ `caeea33`)
> **Apps in scope:** `src/PayGuard.AdminWeb` (React admin) + `src/PayGuard.AdminApi/wwwroot/admin` (vanilla admin SPA), `src/PayGuard.Mobile` (React Native), `src/PayGuard.Web/wwwroot/app` (customer web SPA)
> **Judged against:** `docs/design system/PAYGARD_DESIGN_SYSTEM_{ADMIN,MOBILE,WEB}.md` and `docs/System_Specs/Implemented/{Dispatch Architecture.txt, delivery_and _return_flow.txt}`
> **Method:** static review only. Nothing was built, run, or modified. Runtime claims are marked **[needs runtime check]**.
> **Planning:** `docs/ui/DELIVERY_DISPATCH_SPRINT_PLAN.md` (task/subtask breakdown, references the finding IDs below)
> **Status:** DRAFT — awaiting review. Severity and the `DEC-*` decisions in §4 need sign-off before implementation starts.

---

## 1. Why this document exists

The three existing UI audits (`WEB_UI_AUDIT.md`, `MOBILE_UI_AUDIT.md`, `ADMIN_UI_AUDIT.md`, all 2026-09-06) and their sprint plan audit **UI craft** — layout, a11y, performance, theming hygiene. They do **not** audit the delivery/dispatch **feature** against its specs, and they do not check the code against the **design-system documents** as a contract.

This audit covers the two gaps:

1. **Design conformance** — does the shipped UI implement what `PAYGARD_DESIGN_SYSTEM_*.md` specifies (tokens, status colours, component inventory, brand rules)?
2. **Delivery & dispatch conformance** — do the three clients implement `Dispatch Architecture.txt` and `delivery_and _return_flow.txt`, including the security controls?

---

## 2. Scorecard

| Area | Design conformance | Delivery/dispatch conformance |
|---|---|---|
| **Admin (React + vanilla)** | Tokens ✅ 100% correct · 9/19 doc'd components missing markup · 1 documented feature (`audit-pulse`) absent in both UIs · vanilla user modal 9 dead buttons | ❌ No delivery list, no IVR call log, no reissue, no delivery stats, 3 live endpoints with no UI caller |
| **Mobile** | Tokens ✅ 100% correct · ⚠️ brand font bundled but applied in 1 of 24 screens · StatusBadge diverges from doc on 6 rows (code is better) | ❌ Anti-phishing copy absent, expected-code hint defeats verification, delivery leg uses the wrong call direction, mock panel ships unguarded |
| **Web** | Tokens ✅ 100% correct · 8 status states wrong/missing · 6× admin-gold in the customer SPA · no dialog semantics, no mobile nav | ❌ Seller verification depends on a `[MockOnly]` endpoint, mock Flow UI exposed in production, no reissue/lockout/overdue surface |

**Token values are 100% correct in all three apps** — zero drift in any `:root` block. Every design finding below is either a *missing component*, a *component that bypasses the token*, or a *document that lies about the code*.

---

## 3. Verified correct — do not regress these

Worth stating explicitly, because the remediation work touches these files:

- **Token values.** `AdminWeb/src/styles/admin.css:126-197`, `AdminApi/wwwroot/admin/admin.css:144-215`, `Web/wwwroot/app/app.css:107-176`, `Mobile/src/theme/index.ts:5-68` — every documented value matches (bg `#080c18`, border `#1e2a45`, text `#f0f4fc`/`#8899b4`/`#7a8ba8`, and each app's own accent: admin gold `#F5A623`, mobile `#d4af37`, web indigo `#818cf8`).
- **Role/status gating of the split code is correct.** A seller only ever sees `sellerPin`, and only at `DispatchPinIssued`; a buyer only sees `buyerPin`, and only at `RiderArrived` — `Mobile/.../TransactionDetailScreen.tsx:797-802`, `Web/.../transactions.js:226-229`. Never both, never concatenated.
- **No client ever renders the full 12-digit code.** The app also does not *send* a delivery code (verification is server-side). Since `DD-T04` the full-code **hash** is no longer sent either — it is not in `DeliveryRecordDetailResult` at all.
- **No `111111` mock PIN leaks into the mobile app** (the single `111111` hit is a test GUID).
- **Admin audit deep-link contract (§5.4) is 15/15 correct** where it is wired — every "View audit log" search key equals the backend's `EntityId`.
- **Mandatory handoff photo is genuinely enforced** client-side *and* server-side for informal/bus-park (mobile `TransactionDetailScreen.tsx:275-278`; server `DeliveryController.cs:37`), and unconditionally for returns.
- **Value-based tiering is enforced** on mobile both client- and server-side (₦500,000 → formal courier required) — `TransactionsScreen.tsx:132-137,160-167`; `DeliveryService.cs:204-206`.
- **Reissue cap is enforced server-side** — max 2, then manual admin escalation (`DeliveryRecord.cs:130,416-417`; `DeliveryService.cs:860-861`).
- **Mutating delivery calls are well instrumented** — 12/12 have loading state and error surfacing.
- **Mobile honours reduced-motion** for the pulsing code card (`TransactionDetailScreen.tsx:128-133`) — copy this pattern, don't remove it.
- **Zero `TODO`/`FIXME`/`HACK`** in the mobile source; the comment culture in the dispatch area is genuinely good (documents *why*, e.g. `TransactionsScreen.tsx:67-68`, `:215-218`).

---

## 4. Spec conflicts — decisions required before implementation

These are not code bugs. They are contradictions *between your own documents*, and each one makes a "violation" either unavoidable or wrong to fix. **Pick the authority, record it, then implement.**

| ID | Conflict | Spec A | Spec B / current code | Why it matters | Recommendation |
|---|---|---|---|---|---|
| **DEC-1** | Split-code length | `Dispatch Architecture.txt:93,96,105` — **8-digit, split 4+4** | `PAYGARD_DESIGN_SYSTEM_{MOBILE,WEB}.md:139` and `PinSplitService.cs:85` + `maxLength={6}` — **12-digit, split 6+6** | Every warning string in the dispatch spec says "4-digit" and is therefore wrong | Amend `Dispatch Architecture.txt` §2/§3 to 12-digit 6+6. The implementation and both design docs already agree. |
| **DEC-2** | Delivery-leg call direction | `Dispatch Architecture.txt:119-142` — delivery leg is a **rider-initiated INBOUND** call; ":142 the direction itself is part of the binding proof" | `DeliveryService.cs:474,492` + both clients use **OUTBOUND** (`rider-is-here`). Spec-correct `POST /delivery/{id}/initiate-delivery-call` (`DeliveryController.cs:127`) has **zero callers anywhere** | The ANI/caller-ID binding control (§4.1, §5.3) does not exist in practice. `§156` ("never make ANI match alone sufficient") was written assuming it did | ✅ **RESOLVED by DD-T28 — inbound leg wired.** The buyer's tap now only arms the record (`InTransit → DeliveryCallInProgress`, `ArmInboundDeliveryCallAsync`); the rider dials the handoff number; an ANI-matched call is bound in `HandleInboundRiderCallAsync`, and only that unlocks the buyer's code entry. The outbound `rider-is-here` call, the `initiate-delivery-call` endpoint, and `re-announce-rider-code` were all removed. The phone-DTMF half of the design was withdrawn (DEC-6) — the buyer enters their half in the app. |
| **DEC-3** | Informal-dispatch acknowledgment | `delivery_and _return_flow.txt:92` — **non-blocking modal**; "no need to gate submission on it, just record it" | Blocking inline checkbox in all three clients — mobile `TransactionDetailScreen.tsx:279`, web `transactions.js:819` | The spec explicitly chose not to gate. The code gates | Keep the blocking version (it is the safer product and the copy is good) and amend the spec to say so — **or** implement the non-blocking modal. Do not leave the doc contradicting the UI. |
| **DEC-4** | Handoff photo | `Dispatch Architecture.txt:53` — "**still mandatory**, independent of call outcome" | `delivery_and _return_flow.txt:68` — required **unless** `FORMAL_COURIER`; both clients implement the exemption | Determines whether a courier dispatch without a photo is a compliance failure | Pick one. Note the fraud-gap argument in `delivery_and _return_flow.txt:68` is the stronger one; recommend keeping the courier exemption and fixing the dispatch spec. |
| **DEC-5** | The "slip in the photo" instruction | `delivery_and _return_flow.txt:71` — "instruct seller UI to show **'write this code on a slip and include it in the photo'**" | Web's copy was silently rewritten to "include a slip with the **transaction reference**" (`transactions.js:801`); mobile has no instruction at all | The code does not exist yet at submit time, so the instruction is unsatisfiable as written | Re-spec: generate the split code **first**, then reveal the slip instruction, **or** change the requirement to the transaction reference. Whichever you pick, the copy in both clients must match. |

### 4.1 Decisions taken — 2026-09-26

All five are signed off. `DEC-4` and `DEC-5` went against the recommendation above; both are recorded with their consequence so the choice is visible rather than implied.

| ID | Decision | Rationale | Consequence / required work |
|---|---|---|---|
| **DEC-1** | **Amend the spec to 12-digit 6+6.** | The implementation (`PinSplitService.cs:26-30`), both design docs and every `maxLength={6}` already agree. The 4+4 references were a leftover from an earlier design — including inside the IVR's own call script, which would have prompted a rider for 4 digits against a 6-digit answer. | **Doc-only.** `Dispatch Architecture.txt` amended at lines 11, 42-44, 93, 96, 105, 134. No code change. |
| **DEC-2** | **Wire the inbound delivery leg.** The spec is the target; the code is the deviation. | §4's reasoning holds: an outbound call proves the rider's number is *reachable*, an inbound call from the declared number proves *possession of that SIM at the point of handoff*. Today the delivery leg has no possession proof at all, and §5.3's ANI binding was written assuming it did. Rewriting the spec to bless the outbound path would have documented the weaker control as intended. | **Substantial.** Route the delivery leg through the existing inbound path, verify caller ID against `rider_phone_number`, and **remove** the outbound "Rider is Here" path and its client entry points rather than leaving both live. A decision note now sits in `Dispatch Architecture.txt` §4 so nobody reads the current code as endorsement. Blocks **DD-T03**. |
| **DEC-3** | **Keep the blocking checkbox; amend the spec.** | The acknowledgment is the seller's confirmation that they read the anti-phishing warning, and `Dispatch Architecture.txt` §5.4 requires the warning-displayed flag as audit evidence. An unacknowledged warning evidences nothing. The flow spec's non-blocking choice was a friction argument, not a security one. | **Doc-only.** `delivery_and _return_flow.txt` §1.5 amended. Client behaviour already correct. |
| **DEC-4** | **Photo mandatory for every dispatch type, `FORMAL_COURIER` included.** *(Against recommendation.)* | A courier handoff is still a change of possession, and the photo is the only artifact tying the named courier to *this* transaction at *this* moment; a tracking code proves a parcel moved, not who handed it over. The return leg already carried no courier exemption (`delivery_and _return_flow.txt:103`), so this also makes the two legs consistent. | **Client change in all three clients** — remove the exemption. Accepted cost: a courier dispatch now needs a photo the seller did not personally witness, and until **DD-T18** lands, "photo" is a pasted URL on web and a plain text field on mobile. Courier dispatch becomes materially harder to complete until then. This ordering should be a deliberate one. |
| **DEC-5** | **Generate the split code before the form completes.** *(Against recommendation.)* | The photo is captured *during* form completion, so a code minted on submit cannot appear in it. Minting on form open is the only ordering where the instruction is satisfiable at all. | **Server + client change.** Mint on dispatch-form open, with expiry/reissue for abandoned forms under the existing §7 reissue cap. **Hard limit, recorded in the spec:** the seller can only ever write their own 6 digits — the buyer half is never shown to the seller, so the copy must not say "the code" or "the full code". Both clients use identical wording. Must land after **DD-T27**, or the buyer's half is in the seller's payload and the slip is theatre. |

**Net effect on the plan:** `DD-D0` is complete, which unblocks `DD-T03`, `DD-T08` and `DD-T18`. It is no longer doc-only — DEC-2, DEC-4 and DEC-5 each require code work, tracked as **DD-T28** (inbound delivery leg), **DD-T29** (courier photo exemption removal) and **DD-T30** (mint-on-open).

---

## 5. P0 findings — blockers

### DD-01 · Mobile ships one-click mock money-movement to real users

- `Mobile/.../TransactionDetailScreen.tsx:1172` (`{/* ── Mock Actions (testing shortcuts) — hidden for archived refunds ── */}`), disclosure at `:1179`, buttons at `:1187` (M-Fund), `:1192` (M-Dispatch), `:1208` ("One-click mock actions for testing. Skips real payment/dispatch flows.")
- Gate is `!isRefunded` only. **No `__DEV__`, no feature flag, no role check.**
- Handlers at `:565-576` call `escrowApi.mockFund` / `mockDispatch` / `mockConfirmDelivery` / `mockRelease` → `POST /api/v1/mock/{id}/…`
- **Blast radius:** M-Dispatch moves a real `Funded` escrow to `InProgress`, bypassing the entire dispatch form — no rider, no handoff photo, no informal acknowledgment, no high-value gate, no `submitDispatch` audit row. M-Confirm completes delivery with **no 6+6 verification at all**.
- **[needs runtime check]** `MockFlowController` is class-level `[MockOnly]`, so the server should 404 outside Dev/Staging — but the UI still advertises the controls on real transactions. Confirm the server behaviour, then hide the UI.

**Fix:** gate the panel on a server-supplied capability flag (see DD-03) and `__DEV__`; remove it entirely from release builds.

### DD-02 · Mobile `MockFlowScreen` is nav-reachable and fabricates a consent record

- `Mobile/.../MainTabs.tsx:81` (screen registered), `:103` (More-menu item for any seller)
- `MockFlowScreen.tsx:39,75` — `submitDispatch(id, {dispatchType:'InformalRider', handoffPhotoUrl:'', informalAcknowledged:true})`. Three problems in one call: the mandatory photo is bypassed with an empty string, **`informalAcknowledged: true` is hardcoded** so the consent record is a fabrication, and every client-side guard in the real form is skipped.
- `MockFlowScreen.tsx:43,79` (PIN `123456`), `:95` (return PIN `654321`), `:29,65` (`sellerId: 'mock-seller'` — not even a GUID)

**Fix:** remove the nav registration, or gate it exactly as DD-01.

### DD-03 · Web exposes the full Mock Flow to every seller, with a toggle that arms buttons on real rows

- `Web/.../app.js:460-462` — "Testing → Mock Flow" sidebar section rendered for any seller; **no client gate at all**
- `Web/.../mock-flow.js:466-515` (page), `:9-18` (`toggleMockActions`), `:496-498` (the toggle)
- `Web/.../transaction-row-actions.js:77-86` — M-Fund/M-Dispatch/M-Confirm/M-Release appear on **real transaction rows** once toggled; they 404 in production, so the user is invited to press failing money-moving buttons
- `mock-flow.js:22-154` — the 9-step wizard (Create Escrow → Fund → Dispatch → Confirm Delivery → Release → Dispute → Resolve → Return → Refund)
- `appsettings.Production.json` has no `Mock` key; `MockOnlyAttribute.cs:14-25` allows everything in Dev/Staging and 404s otherwise — **but nothing tells the user that**, and no banner exists.

**Fix:** add `GET /api/v1/mock/status` returning `{ enabled }`; hide the Testing nav section, the wizard, and the row mock buttons unless `enabled`; show a "mock unavailable in this environment" banner if a user deep-links. Note `UI_AUDIT_SPRINT_PLAN.md` **W-A2** already removes the `mock-flow.js` script tag from `index.html` — coordinate so the two do not conflict (W-A2 is the blunt fix; this is the durable one).

### DD-04 · The 6+6 verification is defeated by the UI showing the expected code next to its own input

- Web seller: `transactions.js:311` (`Expected code:` + `delivery.sellerPin`) with the input at `:313-316`
- Web buyer: `transactions.js:333` + input at `:335-338`
- Mobile seller: `TransactionDetailScreen.tsx:828-829` (`styles.codeHintValue` at `:1551`)
- Mobile buyer: `TransactionDetailScreen.tsx:879-880`

**Consequence:** the user is handed the exact 6 digits the system is about to ask them to prove they received out-of-band. The DTMF attempt counters, the 3-strike lockout (`Dispatch Architecture.txt:112,139`) and the ANI binding can therefore **never trigger from either client**. In mock mode both halves are the fixed `111111`, making the field an answer key.

This inverts the security purpose of the split code (`Dispatch Architecture.txt:94,124,156-159`; `PAYGARD_DESIGN_SYSTEM_WEB.md:357`).

**Fix:** delete the `codeHintRow` / "Expected code:" elements in both clients. The read-only, role-gated half display (`:797-802` / `:226-229`) already satisfies "only ever see your own half" — keep that, remove the hint. If production is IVR-DTMF-only, remove the in-app inputs entirely and show a "waiting for the call" state instead.

> **✅ RESOLVED 2026-09-26 by `DD-T02`.** Both hints and their styles removed; verifier output in `DELIVERY_DISPATCH_PROGRESS.md` §Log. The role-gated read-only display was kept. Residual: no regression test yet (lands with `DD-T24`), and the button label still says "Verify & Dispatch" (`DD-T10`).

### DD-05 · The web seller's verification path calls a `[MockOnly]` endpoint

- `transactions.js:963` — `apiPost('/delivery/mock-enter-dtmf', …)`
- `DeliveryController.cs:151-152` — `[MockOnly]` on that route; 404 outside Dev/Staging
- The button is `transactions.js:318` ("Verify & Dispatch")

**Consequence:** in production the seller cannot complete the dispatch leg at all, and gets a 404 with no explanation. The two-step server design (`DeliveryController.cs:188-207`, `VerifyDeliveryCodeRequest`/`ConfirmDispatchRequest` in `DeliveryRequests.cs:17-29`) is unreachable from the customer web app.

**Fix:** decide the production verification path — either (a) drive completion off the server status pushed over SignalR after the real IVR DTMF webhook, or (b) ship a real non-mock verification endpoint. Do not leave a button that 404s in production.

### DD-06 · `FullCodeHash` and both code halves are returned to every client

- `Escrow/Application/DTOs.cs` — `DeliveryRecordDetailResult` includes `string? FullCodeHash, string? SellerPin, string? BuyerPin`
- `AdminApi/Controllers/AdminController.cs:876-888` returns that record unfiltered
- `Escrow/.../DeliveryService.cs:1385` — `MapDetail` populates `r.FullCodeHash, r.SellerPin, r.BuyerPin`

No UI renders them, but the hash of the full code crosses the API boundary on every delivery fetch (mobile, web, and admin), landing in proxies and logs. `Dispatch Architecture.txt:42,190` treats the hash as evidence-grade material.

**Fix:** project a client-facing DTO without `FullCodeHash` (and ideally without the half the caller is not entitled to); keep the full record server-side for the audit trail. Add a contract test asserting no client payload contains it.

> **✅ RESOLVED 2026-09-26 by `DD-T04`.** `FullCodeHash` removed from `DeliveryRecordDetailResult` and from `MapDetail`; the hash stays in the database and in `PinSplitService` for the audit/dispute path. `tests/PayGuard.Escrow.Tests/DeliveryDetailContractTests.cs` locks it (4 tests, one of which was proven to fail when the field is re-added). The `SellerPin`/`BuyerPin` half-scoping was **not** done here — it requires threading party context through six service methods and is raised as `DD-T27`. Docs corrected: `docs/api/swagger-spec.json`, `PAYGARD_DESIGN_SYSTEM_{WEB,MOBILE}.md`, `payguard_rebrand.md`, `SYSTEM_AS_BUILT.md`, `PAYGUARD_MASTER_REFERENCE.md`.

### DD-07 · Lockout, overdue and reissue are dead ends in all three surfaces

| Surface | Current state |
|---|---|
| Web | `DispatchLocked` / `DeliveryLocked` / `DeliveryOverdue` render as a red badge and nothing else (`app.js:332`). **`POST /delivery/{id}/reissue-delivery` (`DeliveryController.cs:172`) has zero web callers.** `lockedReason`, `pinAttemptCount`, `flaggedForReview` are in the payload and rendered by no screen. |
| Mobile | Reissue button exists (`TransactionDetailScreen.tsx:1098-1102`) but is gated on `DispatchLocked` **only**, while the server accepts `DispatchLocked || DeliveryLocked` (`DeliveryService.cs:847-849`, `DeliveryRecord.cs:419-420`) → a delivery-leg lockout offers no button. When `hasReissueAvailable === false` the button silently vanishes — no "a reissue is required" text anywhere, though `Dispatch Architecture.txt:112` requires notifying both parties. `lockedReason` is read by no screen. |
| Admin | No reissue action, no lockout list, no delivery list at all, no IVR call log. Call recordings (`DispatchCallRecordingUrl`/`DeliveryCallRecordingUrl`) are required by `Dispatch Architecture.txt:190` to be reviewable by admin/dispute roles — **there is no path to them today.** |
| All | `delivery_and _return_flow.txt:84` — overdue "**surfaces a prompt to raise a formal dispute**" — absent everywhere. |

**Fix:** one shared "delivery stuck" panel (web + mobile) rendering reason / attempts / reissue-or-escalated / dispute CTA; an admin Delivery view with reissue, still-waiting, delivery stats, fraud-flagged list and IVR call log including recording links.

### DD-08 · The required IVR messaging, anti-phishing copy and its audit flag are all absent

`Dispatch Architecture.txt` requires four specific user-facing messages plus §5.4 anti-phishing copy with a logged "warning displayed" boolean + timestamp. Status:

| Requirement | Spec | Status |
|---|---|---|
| Anti-phishing copy on **both** PIN screens | `:158-159`, verbatim copy at `:96` | ❌ absent — mobile's only copy is "Enter the 6-digit code the rider read to you…" (`:823-825`, `:874-876`); the web equivalent is a bare label |
| "Warning displayed" boolean + timestamp logged | `:159` | ❌ **impossible — the server contract has no field.** `SubmitDispatchRequest` (`Web/DTOs/DeliveryRequests.cs:3-13`) is a 10-parameter record with no warning/audit flag. (The only anti-phishing text in the codebase is in payment-links — a different surface.) |
| "Rider unreachable — retry or contact support" | `:170` | ❌ absent in both clients |
| Dropped call → "call back within 5 minutes", entry not recorded | `:140` | ❌ absent; no delivery status carries a call outcome at all |
| Lockout → "a new PIN reissue is required" | `:112`, `:139` | ❌ absent |
| Overdue → raise-dispute prompt | `delivery_and _return_flow.txt:84` | ❌ absent |
| Buyer instruction "Do not let the rider leave until you've given them this code" | `:175` | ❌ absent |

**Fix:** extend the request DTOs (see DD-21), add a `DispatchCallOutcome` to the delivery DTO, then implement the copy. This is the highest-value item for a product whose core promise is protection against a party deceiving the other.

---

## 6. P1 findings

### 6.1 Design-system conformance

**DD-09 · Mobile: the brand font is shipped but almost never applied**
`assets/fonts/Comfortaa-*.ttf` are registered (`app.json:25-41`), loaded (`App.tsx:32-44`), and referenced in **one file** — `AboutScreen.tsx:82-97`. Every other screen, including all of delivery/dispatch, sets no `fontFamily`, and `App.tsx:46-60` installs no global default → the app renders in the platform system font. `FontFamily.mono` is defined (`theme/index.ts:97`) but all 13 usage sites hardcode `'monospace'`, including the PIN displays (`TransactionDetailScreen.tsx:1415,1446,1551`). `PAYGARD_DESIGN_SYSTEM_MOBILE.md:436` ("Comfortaa font family") is therefore satisfied in assets and violated in rendering. **Cheapest high-impact fix in the whole audit.**

**DD-10 · Web status-badge map is wrong and incomplete** — `app.js:329-336` vs `PAYGARD_DESIGN_SYSTEM_WEB.md:340-348`

| State | Doc | Code | Bug |
|---|---|---|---|
| `DispatchConfirmed` | green | **absent → grey** | missing key |
| `Completed` | green | **absent → grey** | missing key |
| `Disputed` | pink | **absent → grey** | missing key |
| `DeliveryConfirmed` | green | **absent → grey** | the state the "Package Received" card renders in |
| `InProgress` | blue (buyer) / green (seller) | yellow, no role adaptivity | wrong, and structurally impossible — `statusBadge(s,label)` has no role parameter |
| `Delivered` | purple | green | wrong; `.badge-purple` (`app.css:1509`) is dead code |
| `Dispatched` | blue | green | wrong |

Also: `.badge-teal` is used 4× (`dashboard.js:48,70,188`, `kyc.js:51`, `profile.js:74`) and **defined nowhere** — trust tiers render unstyled. The transactions list bypasses `displayTxnStatus` with a weaker inline expression (`transactions.js:75`) that ignores the delivery record, so list and detail can disagree; the "Dispatched" filter option filters on raw `t.status` and returns nothing.

**DD-11 · Admin: delivery statuses are uncoloured in the React app, wrong in the vanilla app**
`AdminWeb/src/views/Transactions.tsx:27-33` `STATUS_BADGE` contains **zero** delivery sub-states, so all nine documented states fall back to `badge-gray` (`:156`, `:180`) — `DispatchLocked` looks identical to `DispatchPinIssued`. The vanilla `adminStatusColor` (`admin.js:1320-1325`) has the full map but renders `Dispatched` green where the doc says blue. `AdminWeb/src/lib/configMeta.ts:8` hardcodes the tier colours that the vanilla tokenises at `admin.js:3022` — a port regression.

**DD-12 · The vanilla admin's user-detail modal is entirely non-functional, and the design doc says otherwise**
`admin.js:1158-1184` renders **9** `data-action` buttons (enable, disable, update-trust, reset-password, force-rekyc, revoke, device, delete, export-profile). A repo-wide search for a listener (`dataset.action` / `getAttribute('data-action')`) in `wwwroot/admin/*.js` returns **0 matches**. `deleteUser()` is defined at `admin.js:3604` and has no call site. `PAYGARD_DESIGN_SYSTEM_ADMIN.md:406-408` marks DeleteUser / RevokeUserTokens / ClearDeviceBinding as "✅ React + vanilla" — **true only for React** (and for revoke/device via the *Teams* modal, `admin.js:3689-3690`).
Note `Program.cs:1167` sets `Admin:ReactUi=true` by default, so the React app is the live admin.

**DD-13 · Design-doc §4.22 "modal-only destructive actions" is violated in both admin UIs**
One-click row buttons: `AppUsers.tsx:83-89` (Disable, no confirmation), `admin.js:1059-1065` + `:1210` (Enable, no confirmation), session revoke as a row button in both (`Sessions.tsx:49-62`, `admin.js:1285`), KYC approve/reject rows (`Kyc.tsx:74-75`, `admin.js:1600-1601`), lockdown inline switches (`Lockdown.tsx:108-111`, `admin.js:3817`), break-glass revoke card-level (`BreakGlass.tsx:137`). React break-glass **activation** is inline (`BreakGlass.tsx:108-124`) while vanilla puts it in a modal (`admin.js:4390`). Typed-verb confirmation exists only in React (`UserDetailModal.tsx:58-76`).

**DD-14 · Components bypass their tokens**
- **Web:** `disputes.js:123,124,125,213,214,215` inject **6× `#d4af37` gold** — which `PAYGARD_DESIGN_SYSTEM_WEB.md:690` reserves for admin — into the customer dispute chat. `transactions.js` carries 11 raw hex concentrated in the delivery-code cards. `.btn-danger` uses `#dc2626`/`#b91c1c` (`app.css:1119,1126`) while the doc specifies `--danger-btn #ef4444` (`:138`) — and `--danger-btn`/`--pink-btn` are defined-but-unused. `dispatchPulse` hardcodes indigo (`app.css:2128-2129`) so the pulse does not adapt to the seller-green theme. Dead `var(--bg-alt)` reference (`disputes.js:123,213`).
- **Admin:** 17 raw hex across `views/*.tsx` + `lib/configMeta.ts:8`; `Lockdown.tsx:95` `#4ade80` has **no matching token at all**; `DisputeWorkspace.tsx:419` falls back to web-app indigo `#4f8ef7`. Vanilla `admin.js`: ~55 literals (mostly Chart.js, which is unavoidable).
- **Mobile:** 60 hex + 35 `rgba()` = 95 literals outside `theme/`, including **four duplicated semantic palettes** — `ToastContext.tsx:81-84` (a second green/red), `TrustScoreScreen.tsx:30-34`, `ConnectivityBanner.tsx:54-56`, `score.ts:11` (`#14b8a6`, a teal in no token). A light/dark toggle would change the tokens and not these.

**DD-15 · Web accessibility gaps the design system implies**
`openModal` (`app.js:566-576`) emits no `role="dialog"`, no `aria-modal`, no `aria-labelledby` — **zero ARIA in the entire SPA**. No Escape-to-close anywhere (the only `keydown` is the bank autocomplete, `kyc.js:288-291`). No focus trap, no focus restoration, no body scroll lock. No `:focus-visible` rule anywhere; `.filter-bar select` conveys focus with a 1px border recolour only (`app.css:1840-1842`). No `prefers-reduced-motion` block despite `dispatchPulse` (2.4s infinite), `tl-pulse` and spinners. Timeline rows are `<div onclick>` with no `tabindex`/`role`/key handler (`transactions.js:575`). Password-reveal toggles are `aria-label`ed but `tabindex="-1"` — keyboard-unreachable (`app.js:626`, `auth.js:20,72,586`). `--text-dim` is 5.67:1 (passes AA) but used at 9-10px and carries meaning. **≤768px hides the sidebar with no replacement** (`app.css:2464`) — no drawer, no hamburger, no bottom bar; the design doc lists a `menu` icon for exactly this (`WEB.md:665`) and it does not exist. On a phone the customer web app has **no navigation**.

**DD-16 · The design documents claim to be regeneration sources but contradict the code**
`PAYGARD_DESIGN_SYSTEM_ADMIN.md:6` and `MOBILE.md:6` both say "Regenerate from this file if lost or corrupted". Following the mobile checklist **reintroduces** the 6 `StatusBadge` divergences (`MOBILE.md:125-135` vs `StatusBadge.tsx:37-90`) — and the code's version is deliberately better (colour **plus** icon, so status never relies on colour alone, `StatusBadge.tsx:28-34`). Also: 12 documented classes are CSS-only in both admin UIs (`.stat-progress`, `.toggle-switch`, `.config-services-grid`, `.avatar-circle`, `.user-row`, `.file-link`, `.tl-chain`, `.payment-links-stats`, `.badge-dot`, `[data-onclick]`, `.sidebar-refresh-row`, and **`.sidebar-audit-pulse` — a documented admin feature with zero markup in either UI**); the React dashboard has no `.dash-redesigned-card` and **no charts at all** (no `chart.js` in `package.json`), so §4.5/§4.6 are vanilla-only; the web doc's icon inventory is stale in both directions (10 listed icons do not exist, 16 real ones are undocumented); `docs/ui/WEB_UI_AUDIT.md:6` claims `index.html` is 2444 lines (actual 32) and `app.css` 2770 (actual 2789); the `:root` block is duplicated in 3 Razor views (`PaymentLinkLanding.cshtml:27-58`, `Dashboard.cshtml:25+`, `PaymentLinkError.cshtml:15+`) with no regeneration note; and `wwwroot/css/site.css` is a dead file declaring a *conflicting* palette.

### 6.2 Delivery & dispatch behaviour

**DD-17 · Auto-chaining after verification defeats the two-step gate**
The spec's design intent is that entering the right code must never by itself release the escrow — a separate "Dispatch" / "Package Received" action completes the leg. Instead:
- Mobile buyer: `TransactionDetailScreen.tsx:435` calls `confirmDeliveryByPin(id, '')` immediately on `isMatch`, making the "Package Received" card (`:919-929`) unreachable.
- Mobile seller: `:491` auto-confirms, yet a "Dispatch" button is also rendered (`:1084-1093`). One of the two paths is dead.
- Web: **two contradictory implementations coexist** — `transactions.js:999-1024` auto-chains, while `:911-914` (list row) requires the explicit press. The computed flag `canConfirmDelivery` (`:187`) is never used.

**DD-18 · Mobile has two divergent dispatch forms**
`TransactionsScreen.tsx:428-545` (list modal) vs `TransactionDetailScreen.tsx:973-1050` (detail). Divergences: the list modal **never places the handoff call** (fires and toasts, `:191`) so a seller dispatching from the list silently gets no call; only the detail form has the high-value type lockout (`:132-137` vs `:981`); pickup-station address exists only in the list form (`:469-470`); informal riders are offered a pickup station only in the list form (`:481-484`).

**DD-19 · "Still Waiting" has no elapsed-time gate, no visible extension, and disappears**
`delivery_and _return_flow.txt:82` requires it be available "once a configurable time has passed since `dispatched_at`". Per-type grace periods exist server-side (`DeliveryService.cs:40-42` — bus 36h, informal 48h, courier 72h) but are **never consulted**: no client gate (mobile `:948`, web `:205` — state-only) and no server gate (`DeliveryRecord.cs:464-473` appends a timestamp unconditionally, so a buyer can ping 100× in a second). The toast claims "Overdue timer extended" (`TransactionDetailScreen.tsx:356`, `transactions.js:1039`) but **no visible timer changes** — `DeadlineTimer.tsx:53-55,101` is computed only from `deliveredAt`/`createdAt` with no ping input. In web the button is nested inside the `canRiderIsHere` block (`transactions.js:358-362`), so it **disappears the moment the buyer taps "Rider Arrived"**. On mobile it renders only in `InTransit` although the server also allows `DispatchConfirmed`.

**DD-20 · Re-opening the web transaction modal re-places outbound dispatch calls**
`transactions.js:395-403` injects an inline `<script>` that fires `triggerDispatchCall` every time the code card renders. No once-only guard, no debounce. (Removing the inline script is already `UI_AUDIT_SPRINT_PLAN.md` **W-B5**; the idempotency guard is additional.)

**DD-21 · `handoffPhotoTakenAt` is never sent on the forward dispatch**
The field exists in the DTO (`DeliveryRequests.cs:12`) and is wired server-side (`DeliveryController.cs:50`), and the **return** form does send it (`TransactionDetailScreen.tsx:536`) — but neither forward-dispatch form populates it (web `transactions.js:860-865`, mobile `TransactionDetailScreen.tsx:286-296`).

**DD-22 · The handoff "photo" is a URL text box, and the slip instruction is missing**
Neither client has an image picker (`package.json:14-34` — no `expo-image-picker`/`camera`); the field is a `TextInput` for a URL (`TransactionDetailScreen.tsx:1005-1007`, `transactions.js:800`). So the mandatory *evidence* control is a paste field. The spec's slip instruction (`delivery_and _return_flow.txt:71`) is absent on mobile and rewritten on web (see DEC-5).

**DD-23 · Phone format validation is absent in all three clients**
Spec §1.1: "Phone must pass basic format check." Code only does `.trim()` non-emptiness (mobile `TransactionDetailScreen.tsx:261-264`, web `transactions.js:855`). No regex, no `type="tel"`, no `pattern`.

**DD-24 · `informalAcknowledged` has no timestamp anywhere**
`SubmitDispatchRequest` carries the boolean but no `InformalAcknowledgedAt`, though the spec requires "boolean + timestamp" (`delivery_and _return_flow.txt:92`).

**DD-25 · Web's value-based tiering gate is dead code**
`transactions.js:837` tests `state._currentTxnAmount`, which is **never assigned** → `NaN >= 500000` is always false → the ≥₦500,000 warning never renders and the FormalCourier requirement is never surfaced client-side. (The server still rejects it, so this is a UX dead gate rather than a hole.) Mobile enforces it correctly, except the detail form lets the seller select a non-courier type and only fails at submit (`TransactionDetailScreen.tsx:981`).

**DD-26 · Read failures silently delete the entire IVR UI**
`TransactionDetailScreen.tsx:161-162,177` swallow errors with `catch {}` — a transient 500 on `getDeliveryRecord` is indistinguishable from "no delivery record", so the dispatch/delivery cards vanish with no message. The mobile detail screen also does **not** subscribe to SignalR transaction updates (unlike `TransactionsScreen.tsx:104`) and has no `RefreshControl` (`:694`), so counterparty actions are invisible until manual re-entry — a real problem in a multi-party IVR flow. `handleStillWaiting` (`:352-359`) does not re-fetch, so the ping count stays stale.

**DD-27 · Reissue and return-flow edge cases**
Reissue is gated to `DispatchLocked` only (mobile `:1098`) though the server accepts `DeliveryLocked` too; there is no confirmation dialog before minting a new code (`:1099`) although `notice.confirm` exists and is used for Cancel; the mobile Return Details card hides entirely when `faultParty` is null (`:1219-1271`), hiding cost responsibility and the deadline while the `ReturnRequired` action button still renders (`:1105`); and the return form shows no `costResponsibility` before the buyer commits to dispatching (spec `delivery_and_return_flow.txt:109`).

**DD-28 · Admin has no delivery/dispatch surface beyond a per-transaction detail row**
The only admin delivery UI is a panel inside the transaction detail modal (`Transactions.tsx:118-194`, `admin.js:1392-1424`). Absent: a delivery records list, IVR call log, call-recording access, reissue action, rider reputation, and callers for three live endpoints — `POST transactions/{id}/still-waiting` (`AdminController.cs:940`), `GET dashboard/delivery-stats` (`:102`), `GET transactions/fraud-flagged` (`:846`).

---

## 7. P2 findings

- **P2-01 Dead code.** Mobile: `setShowPinForm` value discarded (`TransactionDetailScreen.tsx:106`); `escrowApi.confirmDelivery` (`escrow.ts:53-57`, no caller, and it bypasses delivery records entirely); `escrowApi.resolveEscrowId` (`:270-291`). Web: `canConfirmDelivery` (`transactions.js:187`); `confirmDispatch` has no UI caller (`:916-920`); the documented branch of `displayTxnStatus` (`app.js:382`) is dead behind the `t.displayStatus` short-circuit at `:379`; `verify-link-area` CSS (`app.css:2742-2760`) and `.kyc-score-card` (`app.css:682-735`) are never used.
- **P2-02 Dead dev assets shipped publicly.** `Web/wwwroot/app/webrtc-rider.html` (a dev Asterisk/SIP lab with default password `testpassword` at `:38`) and `Web/wwwroot/app/edit_add_fns.txt` (107 lines of scratch JS) are directly downloadable in production. *(Already covered by `UI_AUDIT_SPRINT_PLAN.md` **W-A2** — do not duplicate.)*
- **P2-03 No test coverage for delivery/dispatch.** 36 mobile test files, **none** for delivery or dispatch. The sellerPin/buyerPin role-separation invariant — the security property of the whole feature — is asserted nowhere. The only JS test for the web app (`tests/web/transactionsActions.test.mjs`) is never run by any CI job.
- **P2-04 No lint or test tooling for the admin web app.** `package.json:7-24` has `typecheck` and `build` only; no linter, no test runner, no test file.
- **P2-05 CI gaps.** Mobile: no `expo export`/EAS build validation, so a native/asset error only surfaces at release. Web: no JS lint/typecheck at all, and its one JS test is unwired. Admin: builds but is untested.
- **P2-06 Mobile re-send buttons are ~32px** with no `hitSlop` and no client cooldown (`TransactionDetailScreen.tsx:1527-1532,857,905`), against a documented 48px minimum (`MOBILE.md:14,438`). Sellers can place unlimited calls.
- **P2-07 Doc/consistency nits.** Vanilla admin toast lifetime 3000ms vs the documented ≈3.2s (`admin.js:74` vs `ui.tsx:58`). `src/PayGuard.Mobile.RN` is an empty stub containing only `node_modules` and is referenced by nothing in the repo — delete it. `npm run ios` is identical to `npm start` (`package.json:9`).
- **P2-08 Sub-minimum text sizes** carrying meaning: `--text-dim` at 9-10px (`app.css:1598,2577,322,1457`); admin `.btn-xs` 11px, disabled primary `#666` ≈2.5:1.

---

## 8. What already exists that you should not rebuild

From `docs/ui/UI_AUDIT_SPRINT_PLAN.md` (2026-09-06). Overlap is mapped per task in `DELIVERY_DISPATCH_SPRINT_PLAN.md` §2.

| Existing task | Covers part of |
|---|---|
| **W-A1** mobile drawer for ≤768px | DD-15 (web has no nav below 768px) |
| **W-A2** strip dev artifacts | P2-02 |
| **W-A4** accessible `openModal` | DD-15 |
| **W-A7** / **A-A3** `prefers-reduced-motion` | DD-15, mobile parity |
| **W-A8** / **A-B2** / **M-A3** hex→token sweeps | DD-14 |
| **W-B1** `:focus-visible` | DD-15 |
| **W-B5** remove inline script in `innerHTML` | DD-20 (first half) |
| **A-A8** consolidate admin status-badge mapping | DD-11 (first half) |
| **M-A4** font-scaling policy | DD-09 (different concern: scaling vs. family) |

---

## 9. How to re-verify these findings

| Claim class | Command |
|---|---|
| Mobile types/lint/tests | `cd src/PayGuard.Mobile && npm run typecheck && npm run lint && npm test -- --ci` |
| Admin build (typecheck + Vite) | `cd src/PayGuard.AdminWeb && npm run build` |
| Backend contracts / DTOs | `dotnet test tests/PayGuard.Web.Tests/PayGuard.Web.Tests.csproj` |
| Delivery flow behaviour (not in CI) | `node scripts/check-api-path-contract.mjs` covers path shape only; a delivery E2E harness does not exist — see sprint plan task **DD-T22** |
| Dead-button claim (DD-12) | `rg 'data-action' src/PayGuard.AdminApi/wwwroot/admin/admin.js` → 9 hits; `rg 'dataset\.action' src/PayGuard.AdminApi/wwwroot/admin/*.js` → 0 hits |

Static review cannot prove runtime behaviour. Every claim marked **[needs runtime check]** in this document should be confirmed against a running environment before the corresponding fix is closed.
