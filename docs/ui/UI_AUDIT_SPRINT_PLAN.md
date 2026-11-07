# PayGuard UI — Holistic Audit Sprint Plan

> **Related:** `DELIVERY_DISPATCH_SPRINT_PLAN.md` (2026-09-26) covers design-system conformance and the
> delivery/dispatch feature. Several tasks overlap — that plan's §2 maps each overlap and says which
> plan owns the work, so the two do not collide.

Sources (all 2026-09-06 re-run audits):
- `docs/ui/MOBILE_UI_AUDIT.md` — **12/20 Acceptable** (0 P0 / 4 P1 / 8 P2 / 3 P3)
- `docs/ui/WEB_UI_AUDIT.md` — **6/20 Poor** (2 P0 / 7 P1 / 8 P2 / 3 P3)
- `docs/ui/ADMIN_UI_AUDIT.md` — **9/20 Poor** (3 P0 / 8 P1 / 8 P2 / 6 P3)

Every task below is deliberately small (single file/scoped change), independently
committable, and carries a "Done when" check so progress is provable. Tasks are
ordered for execution: **blockers first**, then the highest-leverage shared fixes.

## Execution order (recommended)

1. **Sprint 1 — Blockers** (W-A1→A2, A-A1→A3): navigation + dev artifacts + admin modal + motion. (5 P0)
2. **Sprint 2 — Web P1** (W-A3→A8): keyboard, dialogs, labels, scripts, tokens.
3. **Sprint 3 — Admin P1** (A-A4→A10): keyboard rows, shared API, pagination/badge extraction.
4. **Sprint 4 — Mobile P1** (M-A1→A4): virtualize dashboard, edge-to-edge, token sweep, font scaling.
5. **Sprint 5 — Web + Admin P2** (W-B1→B9, A-B1→B8): focus-visible, type floor, reduced-motion, deprecation.
6. **Sprint 6 — Mobile P2** (M-B1→B7): motion driver, polling timers, labels, image sizing, widths.
7. **Sprint 7 — Polish + re-audit** (all P3 + final pass).

Work each numbered task as its own commit. Run the relevant verifier before committing
(web/admin: `npm run build` in `src/PayGuard.AdminWeb`; mobile: `npx tsc --noEmit` + `npx eslint .`).

---

## TRACK W — Customer Web SPA (`src/PayGuard.Web/wwwroot/app` + root `index.html`)

### Sprint 1 — Blockers

**W-A1. Add a mobile drawer/slide-in nav to the app SPA** [P0 — Responsive]
- Files: `app/index.html`, `app.js`, `app.css` (sidebar `display:none` at `:2444-2448`)
- Chunks:
  1. Add a hamburger button (visible <768px) with `aria-label="Open menu"`, `aria-expanded`.
  2. Add a slide-in drawer containing the existing sidebar links + switch-role + Sign Out.
  3. Add overlay + Esc/click-outside to close; focus moves into drawer on open and returns on close.
  4. Keep sidebar intact ≥768px (no regression).
- Done when: below 768px a user can reach every nav item, switch role, and sign out with keyboard only.

**W-A2. Strip dev/test artifacts from the shipped bundle** [P0 — Implementation Integrity]

> ✅ **Done 2026-09-27**, under `DELIVERY_DISPATCH_SPRINT_PLAN.md` **DD-T05**, with one chunk changed — see the deviation note below. Verified against real `dotnet publish -c Release` output.

- Files: `app/index.html:30` (mock-flow.js), `webrtc-rider.html`, `app/edit_add_fns.txt`, title/branding
- Chunks:
  1. ~~Remove the `mock-flow.js` `<script>` tag and its usages from `app/index.html` + `app.js`.~~ **Not done, deliberately.** DD-T01 made the server-advertised capability flag the control; the tag stays so the wizard still works in Development, and is inert everywhere else. Removing it would kill the dev workflow the flag exists to enable.
  2. `webrtc-rider.html` and `edit_add_fns.txt` are out of `wwwroot`. `edit_add_fns.txt` was pure scratch and is deleted. `webrtc-rider.html` is a real dev tool for the opt-in Asterisk WebRTC adapter, so it was **moved to `asterisk-config/webrtc-rider.html`** — the "move to a `dev/` gated path" option this chunk already allowed — rather than deleted, and the two docs that pointed at `/app/webrtc-rider.html` now point at the new path.
  3. `<title>` is `PayGuard`, and `auth.js` no longer says "payguard test app" / "test the escrow platform". Also cleared the customer-facing `Test App` label in the `app.js` sidebar and the `PayGuard Test App` banner in 11 file headers — the audit named the title and h1, but the sidebar label was the one a user actually saw.
- Done when: no dev credentials, no scratch files, no "Test App" branding anywhere served to customers. Enforced by `tests/web/publishedAssets.test.mjs`, which allowlists file types rather than denylisting known bad ones — the original `.txt` was itself a `.txt`, so a new scratch file would not have been caught by extension.

### Sprint 2 — Web P1

**W-A3. Make click-only elements keyboard-operable** [P1 — Accessibility]
- Files: `notifications.js:22`, `dashboard.js:105-120,141,150`, `transactions.js:575`
- Chunks:
  1. `notifications.js` mark-read row → keyboard-activatable.
  2. `dashboard.js` quick-action divs → real buttons/anchors.
  3. `dashboard.js:141` row + `:150` td onclicks → role/tabindex + Enter/Space handlers.
  4. `transactions.js:575` timeline toggle → button semantics.
- Done when: MoneyBox + `rg 'onclick=' ` shows no div/tr/td handlers without keyboard support.

**W-A4. Convert `openModal` into an accessible dialog** [P1 — Accessibility]
- Files: `app.js:566-576` `openModal`/`closeModal`
- Chunks:
  1. Add `role="dialog"`, `aria-modal="true"`, `aria-labelledby` (title id).
  2. Trap focus inside the modal; restore focus on close.
  3. Esc closes; overlay click-close preserved (with `aria-hidden` guard).
- Done when: dialog announced, focus contained, Esc works — verified in a browser pass.

**W-A5. Associate labels with inputs** [P1 — Accessibility]
- Files: `auth.js:19-20,586`, `app.js:626`, and label/input pairs in `transactions.js`/`escrow.js`/`kyc.js`
- Chunks: 1. Login labels, 2. Register labels, 3. Profile/change-password labels, 4. kyc/escrow/transaction form labels.
- Done when: every `<label>` has `for` matching an input `id` (spot-check via `rg '<label'`).

**W-A6. Defer render-blocking scripts and drop unused SignalR** [P1 — Performance]
- Files: `app/index.html:17-30`
- Chunks:
  1. Add `defer` to all non-critical local `<script>`s; keep boot-critical ones deterministic.
  2. Remove the Microsoft SignalR CDN script (unused by customer UI).
  3. Add `integrity=` (SRI) to retained external CDNs (Google Fonts links if kept remote).
- Done when: no parser-blocking scripts beyond the immediate shell; `rg 'signalr' app/` returns only legit references.

**W-A7. Add `prefers-reduced-motion` overrides** [P1 — Accessibility]
- Files: `app.css` (`:1180` spin, `:2087/:2097`, `:1928` tl-pulse, `:2106` dispatchPulse)
- Chunks: add one `@media (prefers-reduced-motion: reduce)` block; kill infinite spin/pulse; keep opacity-only fades.
- Done when: `rg 'prefers-reduced-motion' app.css` matches; all `animation: ... infinite` are covered.

**W-A8. Replace hard-coded hexes with `var(--...)` tokens** [P1 — Theming]
- Files: `app.css:1101,1107,1111,655,874,948,961,921,939` (+ any others found)
- Chunks: 1) danger/success ramps, 2) surface/background hexes, 3) text/slate hexes.
- Done when: `rg '#[0-9a-fA-F]{3,6}' app.css --no-filename` shows only deliberate exceptions (none expected).

### Sprint 5 — Web P2

- **W-B1. Add `:focus-visible` styling** [P2] — `app.css`; apply to buttons, links, `.quick-action`, rows. Done when `rg ':focus-visible' app.css` matches.
- **W-B2. Raise sub-12px text floor** [P2] — `dashboard.js:213` (10px), `notifications.js:25` (12px), `app.css:2010` (11px), `auth.js:352` (10px) → ≥11px minimum, aim 12px.
- **W-B3. Add landmarks + h1 hierarchy** [P2] — `app/index.html` `<div id="app">`; add `<header>`/`<main>` landmarks; each top-level view gets one `<h1>`/`<h2>` correctly ordered.
- **W-B4. Replace `window.prompt` step-up with a real modal** [P2] — `transactions.js:693-706`; render an accessible password-capture modal reusing `openModal` (post W-A4), keep `X-Step-Up-Password` header.
- **W-B5. Remove inline `<script>` built into `innerHTML`** [P2] — `transactions.js:395`; replace `setTimeout` inline script with post-insert `setTimeout`.
- **W-B6. Unify landing/app brand tokens** [P2] — create a shared CSS custom-property file; both `index.html:36-75` and `app.css:84-155` consume it.
- **W-B7. Add SRI or self-host remaining CDNs** [P2] — sip.js from unpkg (`webrtc-rider.html` — removed from the published bundle in W-A2, but the file itself lives at `asterisk-config/webrtc-rider.html` and still loads it from unpkg). **The "verify nothing else remains" question is now answered** (DD-T05, 2026-09-27): one third-party script tag survives under `wwwroot` — `signalr.min.js` from `cdn.jsdelivr.net` at `app/index.html:17`, version-pinned but with no `integrity` attribute, and it is **load-bearing**: `disputes.js` degrades to REST polling without it, so self-hosting it is the real fix. `fonts.googleapis.com` is a stylesheet and a separate concern.
- **W-B8. Password toggles keyboard-operable** [P2] — `auth.js:20/72/586`, `app.js:626` — drop `tabindex="-1"`.
- **W-B9. Add `aria-label` to switch-role icon** [P2] — `app.js:496`.

### Sprint 7 — Web P3

- **W-C1. Verify product images use a real asset pipeline** [P3] — `escrow.js:317/492` data-URL placeholders; document or wire real CDN.
- **W-C2. Confirm JWT/role handling server-side hardened** [P3] — `auth.js:39-49` base64 JWT + forced `activeRole='Buyer'`; verify server re-validates on every request (no client trust).

---

## TRACK A — Admin console (`src/PayGuard.AdminWeb`, built to `wwwroot/admin-react`)

> Rebuild after any `.tsx` change: `npm run build` in `src/PayGuard.AdminWeb`.

### Sprint 1 — Blockers

**A-A1. Make the shared `Modal` an accessible dialog** [P0 — Accessibility]
- File: `src/components/ui.tsx:13-37`
- Chunks:
  1. Add `role="dialog"`, `aria-modal="true"`, `aria-labelledby`; close button `aria-label="Close"`.
  2. Focus trap + initial focus on open + focus restore on close.
  3. Escape-to-close handler.
- Done when: dialog opens/closes with keyboard, SR announces it, focus never escapes the modal.

**A-A2. Replace `<768px` sidebar `display:none` with a drawer** [P0 — Responsive]
- Files: `src/components/Layout.tsx:110-133`, `admin.css:2057-2058`
- Chunks:
  1. Add hamburger + slide-in drawer (sidebar content reused), `aria-expanded`/`aria-controls`.
  2. Overlay + Esc to close; focus management matches W-A1.
  3. Touch targets in drawer ≥44px.
- Done when: below 768px every view is reachable via keyboard/touch.

**A-A3. Add `prefers-reduced-motion` overrides** [P0 — Accessibility]
- Files: `admin.css` (spin `:2011-2013`, slideIn `:2015-2018`, fadeIn `:2020-2023`, slideUp `:2025-2028`, tl-pulse `:1283-1286`, tl-fadeIn `:1385-1388`, auditPulse `:2042-2048`, envPulse `:2104-2107`)
- Chunks: one reduce block disabling slide/fade/pulse; keep essential opacity transitions.
- Done when: `rg 'prefers-reduced-motion' admin.css` matches and all infinite/pulse animations are covered.

### Sprint 3 — Admin P1

**A-A4. Make clickable rows/cards keyboard-operable** [P1]
- Files: `src/views/Disputes.tsx:67,77-79`, `Config.tsx:124-125`, `Dashboard.tsx:45`
- Chunks: 1) Disputes table rows, 2) Config collapsible card, 3) Dashboard stat-cards.
- Done when: `rg 'onClick' src/views src/components` — every non-button element carries `role="button"`+`tabIndex`+key handler, or is a real button.

**A-A5. Label icon-only buttons** [P1]
- Files: grep `title=` on icon-only buttons: `ui.tsx:30`, `Config.tsx:206,215` (+ Dashboard/ErrorEvents)
- Chunks: add `aria-label` to each; `aria-hidden="true"` on decorative inline SVGs.
- Done when: `rg 'aria-label' src --no-filename | Measure` count ≥ icon-only button count.

**A-A6. Route `Rules.tsx` and `Adapters.tsx` through shared `api.ts`** [P1 — Implementation Integrity]
- Files: `src/views/Rules.tsx:22,37-39`, `src/views/Adapters.tsx:21-39,47`
- Chunks: 1) Rules → `api.get`/`api.post`, 2) Adapters → `api.get`/`api.post`.
- Done when: both views lose their private `fetch`/`sessionStorage`/`token()` code and share the 401 handling.

**A-A7. Extract a shared `<Pagination>` component** [P1 — Implementation Integrity]
- Files: `Transactions.tsx:102-108`, `AuditLogs.tsx:178-184`, `ErrorEvents.tsx:148-154`, `Payments.tsx:56-62`, `Sessions.tsx:107-112`, `AppUsers.tsx:83-88`, `PaymentOps.tsx:129-136`
- Chunks: 1) Create `src/components/Pagination.tsx`; 2) swap Transactions + AuditLogs; 3) swap ErrorEvents + Payments; 4) swap Sessions + AppUsers + PaymentOps. Behavior identical.
- Done when: `rg 'Prev|pageSize' src/views` shows zero duplicated pagination blocks.

**A-A8. Consolidate status-badge mapping** [P1 — Implementation Integrity]
- Files: `format.ts:78-88` vs `Transactions.tsx:27-33`, `ErrorEvents.tsx:10-15`, `Sessions.tsx:18-22`, `PaymentOps.tsx:10-14`
- Chunks: 1) one `statusClass()` in `format.ts`; 2) migrate 4 views; 3) delete local maps.
- Done when: exactly one source of truth; `rg 'STATUS_BADGE|sevBadge|sessionBadge|opStatusClass' src/views` → 0.

**A-A9. Port remaining un-paginated views to server-side paging** [P1 — Performance]
- Files: `Disputes.tsx:29,62`, `Approvals.tsx:12-21`, `Kyc.tsx:12-20`, `Kyb.tsx:13-22`, `Teams.tsx:23-32`
- Chunks: 1) Disputes (highest volume); 2) Approvals; 3) Kyc; 4) Kyb; 5) Teams.
- Done when: every list view passes page/pageSize and renders ≤20 rows (verify API accepts params for each).

**A-A10. Extract shared `<DetailRow>`/`<StatCard>`** [P1 — Implementation Integrity]
- Files: `DisputeWorkspace.tsx:32-39`, `PaymentOps.tsx:219-226`, `ErrorEvents.tsx:179-183`, `UserDetailModal.tsx:38-40`
- Chunks: 1) create component; 2) migrate 4 usages; 3) delete local helpers.
- Done when: `rg 'wsRow|const Row =|const row =|const stat =' src/views src/components` → 0.

### Sprint 5 — Admin P2

- **A-B1. Associate Login/ChangePassword labels (`htmlFor`+`id`)** [P2] — `src/views/Login.tsx:35-52` + ChangePassword form. Done when label ↔ input linked.
- **A-B2. Replace 16 inline hexes with tokens** [P2] — `DisputeWorkspace.tsx:23,219,238,374,421`, `Dashboard.tsx:80`, `ErrorEvents.tsx:86`, `PaymentOps.tsx:184-185`, `Transactions.tsx:167,192`, `Lockdown.tsx:73-74`, `Teams.tsx:118` → `var(--danger/--warning/--success/--purple/--info)`.
- **A-B3. Add light theme (or document single-theme decision)** [P2] — either `data-theme="light"` token set + toggle, or a comment/README stating the deliberate single-dark-theme choice.
- **A-B4. Stack dispute-workspace panes on narrow screens** [P2] — `index.css:66,90`; `@media (max-width:768px)` stacks `.ws-pane-right`.
- **A-B5. Enlarge touch targets ≥44px** [P2] — `admin.css:619-623 .btn-sm`, `:2273-2277 .btn-xs`, `:511-528 .btn`, `:2353-2370 .action-btn`, `:1622-1628 .switch` (test that button `min-height:44px` doesn't break dense tables — use padding not margin).
- **A-B6. Raise sub-11px text + disabled contrast** [P2] — `admin.css:238,257,933,975`, `index.css:36` → ≥11px; disabled-button `#666/#333` (≈2.5:1) → ≥4.5:1.
- **A-B7. Centralize date formatting** [P2] — add `date()` beside `format.ts:66-68`; migrate `Transactions.tsx:95`, `Kyb.tsx:48`, `Kyc.tsx:62`, `Approvals.tsx:43`, `DisputeWorkspace.tsx:57`.
- **A-B8. Memoize inline `DisputeWorkspace` sub-components** [P2] — `PartyCard`/`MessageBubble`/`PendingRulingCard`; stabilize `onNewMessage` dep (`DisputeWorkspace.tsx:90-94`, `useDisputeChat.ts:197`).

### Sprint 7 — Admin P3

- **A-C1. Add `:focus-visible` for `.btn`** [P3] — `admin.css:511-527`.
- **A-C2. Mark loading overlays `aria-busy="true"`** [P3] — `DisputeWorkspace.tsx:148-154`.
- **A-C3. Add list semantics to card lists** [P3] — Dashboard stat cards, Teams/Approvals (`role="list"`/`aria-label`).
- **A-C4. Co-locate magic-number DTO enums** [P3] — `types.ts:34,38,39`, `Rules.tsx:8-13` → `format.ts`.
- **A-C5. Document legacy `admin.js` deprecated** [P3] — ✅ Done 2026-11-07: the legacy `wwwroot/admin` SPA was deleted and the `Admin:ReactUi` fallback removed; the React console is the only admin UI.

---

## TRACK M — Mobile app (`src/PayGuard.Mobile`)

> Verifier per change: `npx tsc --noEmit` + `npx eslint .`. Jest: `npx jest` (note: suite has order-dependent flakiness; run failing files isolated).

### Sprint 4 — Mobile P1

**M-A1. Virtualize the Dashboard active-transactions list** [P1 — Performance]
- Files: `src/screens/home/DashboardScreen.tsx:331` (`ScrollView`) + `:474` (`activeTxns.map`)
- Chunks:
  1. Extract the active list into a `FlatList` with `keyExtractor` and stable `getItemLayout`.
  2. Keep the header/analytics as `ListHeaderComponent` so the ScrollView → FlatList swap preserves layout.
  3. Verify no missing keys / render warnings in logs.
- Done when: `rg -n 'activeTxns.map' src/screens` → no matches; long lists scroll smoothly.

**M-A2. Handle Android 15+ edge-to-edge + full safe-area edges** [P1 — Conformance/Adaptivity]
- Files: `App.tsx:20`, `app.json`, `package.json`
- Chunks:
  1. Add `left`/`right` to SafeAreaView edges (or adopt `react-native-edge-to-edge`).
  2. Enable Expo/Android config for edge-to-edge (`android.edgeToEdgeEnabled` or the library's setup).
  3. Check landscape/split-view horizontal insets in a quick device pass.
- Done when: status/nav bars never overlap chrome in light+dark, portrait+landscape.

**M-A3. Sweep remaining color literals into the theme** [P1 — Theming]
- Files: `TrustScoreScreen.tsx:29-35,43-47`, `TransactionDetailScreen.tsx:13`, `disputes/DisputeDetailScreen.tsx:408,413-417`, `DashboardScreen.tsx:871-891,945`, `ToastContext.tsx:81-84`, `score.ts:11`, `MainTabs.tsx:351-376`
- Chunks (one per file, 7 commits):
  1. `TrustScoreScreen` standalone hex/rgba maps → tokens.
  2. `TransactionDetailScreen` rgba → token.
  3. `DisputeDetailScreen` `#f87171`/`#ef444422`/`#ef444466` → tokens.
  4. `DashboardScreen` literal clusters → tokens.
  5. `ToastContext` toast colors → tokens.
  6. `score.ts` `#14b8a6` → token.
  7. `MainTabs` dark-shell surfaces → theme-aware (light variant).
- Done when: `rg '#[0-9a-fA-F]{3,6}' src --glob '*.tsx' --glob '*.ts'` returns only intended exceptions (0 expected outside theme).

**M-A4. Add a font-scaling policy** [P1 — Adaptivity/Accessibility]
- Files: `theme/index.ts` (`FontSize`), shared buttons (`minHeight:44`)
- Chunks:
  1. Define `maxFontSizeMultiplier` policy (numeric/CTA text capped, e.g. 1.3–1.5).
  2. Apply to critical screens (Dashboard, Payments, Disputes, OTP).
  3. Verify layouts at 1.3×/1.6×/2.0× font scale in a device pass.
- Done when: no fixed-height control truncates at 2.0× system text (spot-checked).

### Sprint 6 — Mobile P2

- **M-B1. Native-driver motion where possible** [P2] — `ProfileScreen.tsx:66-67`, `TransactionDetailScreen.tsx:142-143` opacity loops; use `useNativeDriver: true` when not color-based.
- **M-B2. Pause payment polling when backgrounded** [P2] — `PaymentScreen.tsx:44-97`; clear interval on `AppState` background, resume on active.
- **M-B3. Event-driven toast pruning** [P2] — `ToastContext.tsx:51`; only run the 500ms interval while toasts exist.
- **M-B4. Label remaining interactive elements + non-color status** [P2] — `EmptyState.tsx:22`, `NotFoundScreen.tsx:54`, `DashboardScreen.tsx:382` (role="button"); add icon/text to red/green/gold-only signals (`TrustScoreScreen.tsx:341-344,373-376`).
- **M-B5. Size remote images** [P2] — add `Image.prefetch`/`getSize`/aspect-ratio for photos (`TransactionDetailScreen`, Register selfie).
- **M-B6. Scale hard-coded dashboard widths** [P2] — `DashboardScreen.tsx:906` `width:200`, `:916` `width:'47%'` → `useWindowDimensions`/flex.
- **M-B7. Make floating chrome theme-aware** [P2] — `MainTabs.tsx:351-376` light-variant surfaces (or explicit documented decision).

### Sprint 7 — Mobile P3

- **M-C1. Deduplicate DeadlineTimer interval re-creation** [P3] — `DeadlineTimer.tsx:91-96`.
- **M-C2. Dismiss/eyebrow toggle role** [P3] — `DashboardScreen.tsx:382` `accessibilityRole="button"`.

---

## Cross-cutting definitions of done

- **A11y tasks**: verify with keyboard-only navigation + a screen reader pass on the affected surface.
- **Theming tasks**: no new `hex`/`rgba` literals outside the token modules (`theme/index.ts`, `admin.css:84-157`, `app.css:84-155`).
- **Perf tasks**: no new `setInterval`/`.map`-in-ScrollView/list regressions introduced.
- **Build gates**: admin `npm run build`; mobile `tsc --noEmit` + `eslint .`; backend unaffected unless noted.
- **After each sprint**: commit (conventional), then resume; after **Sprint 7** re-run `$impeccable audit` to confirm score movement.

## Tracking

| Sprint | P0 | P1 | P2 | P3 | Est. commits |
|--------|----|----|----|----|--------------|
| 1 — Blockers | 5 | — | — | — | 8 |
| 2 — Web P1 | — | 6 | — | — | 8–10 |
| 3 — Admin P1 | — | 7 | — | — | 8–10 |
| 4 — Mobile P1 | — | 4 | — | — | 5–7 |
| 5 — Web+Admin P2 | — | — | 17 | — | 10–12 |
| 6 — Mobile P2 | — | — | 7 | — | 7 |
| 7 — Polish + re-audit | — | — | — | 12 | 6–8 |

Target after full execution: Web ≥12/20 (Acceptable), Admin ≥13/20 (Acceptable), Mobile ≥16/20 (Good).