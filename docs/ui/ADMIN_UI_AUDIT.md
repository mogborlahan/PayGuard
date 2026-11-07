# PayGuard Admin — Impeccable Technical Audit

- **Target:** `src/PayGuard.AdminWeb` (React 19 + Vite + TypeScript admin console; builds to `src/PayGuard.AdminApi/wwwroot/admin-react`, the only admin UI served under `/admin` — the vanilla `wwwroot/admin` SPA and the `Admin:ReactUi` flag were removed 2026-11-07)
- **Date:** 2026-09-06 (updated 2026-11-07)
- **Method:** Static source-level audit per the Impeccable `audit` playbook (web). No running browser; findings verified by reading source. Legacy vanilla admin (`wwwroot/admin/admin.js`, 4573 lines) was used as deprecated contrast and has since been deleted; those findings are retained as history.
- **Scope:** `src/App.tsx`, `src/main.tsx`, `src/components/*`, `src/views/*.tsx` (20 views), `src/lib/*`, `src/hooks/useDisputeChat.ts`, `src/styles/admin.css` (2482 lines), `src/index.css`.

## Audit Health Score

| # | Dimension | Score | Key Finding |
|---|-----------|-------|-------------|
| 1 | Accessibility | 1 | Modal not a dialog, no focus trap / Escape / reduced-motion; clickable `<tr>`/`<div>` mouse-only; only one `aria-label` in the whole app |
| 2 | Performance | 3 | Lean 3-dep bundle, no polling (SignalR push), server-side paging in 7/12 lists; gaps: 5 un-paginated views, no `React.memo` |
| 3 | Theming | 2 | Comprehensive `--var` token system; 16 inline hex bypasses; no light/dark toggle |
| 4 | Responsive | 1 | Sidebar hidden < 768px with no drawer; touch targets 17-31px; fixed 400px two-pane workspace |
| 5 | Implementation Integrity | 2 | Real API data everywhere, centralized client, zero TODOs; 2 views bypass shared API, pagination boilerplate duplicated 7× |
| **Total** | | **9/20** | **Poor — major overhaul** (but note: integrity verdict passes) |

**Rating bands**: 18-20 Excellent, 14-17 Good, 10-13 Acceptable, 6-9 Poor (major overhaul), 0-5 Critical.

## Implementation Integrity Verdict — PASS (coherent system, scattered duplication)

The React admin **expresses a coherent product-specific system**: a single centralized API client with 401-session-expiry handling (`src/lib/api.ts:15,42-48`), real-time SignalR chat with reconnect backoff (`src/hooks/useDisputeChat.ts:46-52`), a shared XSS-escaping helper (`src/lib/format.ts:104-111`), verified-session auth (`src/lib/auth.ts:26,47`), zero `TODO/FIXME/HACK/STUB` in any `.tsx`, and every view loading real backend data. The weaknesses are **fragmentation** (7 copies of the pagination block, 4 near-identical row helpers, scattered status-badge maps) and **two views bypassing the shared API client** — implementation drift within an otherwise unified system, not absence of a system. The legacy vanilla `admin.js` was removed (2026-11-07) in favor of this surface.

## Executive Summary

- **Audit Health Score: 9/20 (Poor)**
- **Total issues found: 3 P0 / 8 P1 / 8 P2 / 6 P3**
- **Top critical issues:**
  1. **The shared `Modal` is not an accessible dialog** — no `role="dialog"`, no focus trap, no Escape, close button has no `aria-label` (`ui.tsx:13-37`).
  2. **Mobile is a dead-end** — the sidebar is `display:none` below 768px (`admin.css:2057-2058`) with no drawer/hamburger.
  3. **No motion-reduction support** — zero `prefers-reduced-motion` across the admin with 6 animations/7 usages.
- **Recommended next steps:** Harden the modal, add a mobile drawer, add reduced-motion overrides, then centralize the duplicated pagination/badge logic and route the 2 stray views through `api.ts`.

## Detailed Findings by Severity

### P0 — Blocking

**1. Shared `Modal` is not an accessible dialog**
- Location: `src/components/ui.tsx:13-37` — overlay `onMouseDown` close at `:25`, close button `title="Close"` only (`:30`), no `role`/`aria-modal`/`aria-labelledby`, no focus trap, no Escape, no focus-restore; reused by every modal-capable view (`UserDetailModal.tsx`, etc.)
- Category: Accessibility
- Impact: Screen-reader users get no dialog semantics; keyboard users can't trap focus or dismiss via Escape. WCAG 2.1 AA 2.1.1 (Keyboard) / 2.4.3 (Focus Order); WAI-ARIA `dialog`.
- Recommendation: `role="dialog" aria-modal="true" aria-labelledby`, focus trap + initial focus + restore + Escape-to-close, `aria-label="Close"` on the button.
- Suggested command: `$impeccable harden`

**2. Mobile navigation is a dead-end**
- Location: `src/components/Layout.tsx:110-133` (sidebar); `admin.css:2057-2058` `@media (max-width:768px){ .sidebar{display:none} }`; `.sidebar{width:240px}` (`admin.css:194`)
- Category: Responsive
- Impact: Below 768px there is no way to switch views. App unusable on tablets/phones.
- Recommendation: Replace `display:none` with a slide-in drawer + hamburger (`aria-expanded`/`aria-controls`), or a top-bar nav.
- Suggested command: `$impeccable layout`

**3. No motion-reduction support**
- Location: `admin.css` animations at `:2011-2013` (spin), `:2015-2018` (slideIn), `:2020-2023` (fadeIn), `:2025-2028` (slideUp), `:1283-1286` (tl-pulse), `:1385-1388` (tl-fadeIn), `:2042-2048` (auditPulse), `:2104-2107` (envPulse); usages at `:1065,1078,1251,1352,1447,1476,2089`. **Zero `prefers-reduced-motion` matches** in `admin.css` + `index.css`.
- Category: Accessibility
- Impact: All motion runs unconditionally — vestibular-sensitive users get no fallback. WCAG 2.3.3 (AAA) / 2.3.1.
- Recommendation: Add `@media (prefers-reduced-motion: reduce)` disabling slide/fade/pulse.
- Suggested command: `$impeccable quieter`

### P1 — Major

**4. Clickable table rows and taps are mouse-only**
- Location: `src/views/Disputes.tsx:67` (`<tr onClick style={{cursor:'pointer'}}>`), `:77-79` (inner button with `stopPropagation`); `Config.tsx:124-125` (collapsible card `<div onClick>`); `Dashboard.tsx:45` (`<div className="stat-card" onClick>`)
- Category: Accessibility
- Impact: No keyboard/SR path to these row/card actions. WCAG 2.1 AA 2.1.1.
- Recommendation: Use `<button>`/`<a>` or add `role="button"`+`tabIndex`+Enter/Space; keep the explicit row button canonical and drop the row-level cursor affordance.
- Suggested command: `$impeccable harden`

**5. Only one accessible label in the entire app**
- Location: grep of `aria-`/`role=`/`tabIndex` across `.tsx` → 4 matches, only `Adapters.tsx:198` (`aria-label="Edit priority"`) is on an interactive element. Icon-only buttons rely on `title` (`ui.tsx:30`, `Config.tsx:206` eye, `Config.tsx:215` history).
- Category: Accessibility
- Impact: Screen readers get unnamed icon-only controls. WCAG 4.1.2 (Name, Role, Value).
- Recommendation: Add `aria-label` to all icon-only buttons; `aria-hidden` decorative icons.
- Suggested command: `$impeccable harden`

**6. Two views bypass the centralized API client (401 handling lost)**
- Location: `src/views/Rules.tsx:22,37-39` (`fetch` + `sessionStorage` directly); `src/views/Adapters.tsx:21-39,47` (own `token()`/`adapterFetch()`)
- Category: Implementation Integrity
- Impact: These views skip the shared 401 session-expiry event (`api.ts:45`) and error conventions of `api.ts:15` — a dead session yields a generic error instead of logout+redirect.
- Recommendation: Route both through `api.get`/`api.post`.
- Suggested command: `$impeccable harden`

**7. Pagination logic duplicated 7×**
- Location: `Transactions.tsx:102-108`, `AuditLogs.tsx:178-184`, `ErrorEvents.tsx:148-154`, `Payments.tsx:56-62`, `Sessions.tsx:107-112`, `AppUsers.tsx:83-88`, `PaymentOps.tsx:129-136`
- Category: Implementation Integrity
- Impact: Same Prev/Next/page-size block repeated; any fix must land 7 places.
- Recommendation: Extract a shared `<Pagination>`.
- Suggested command: `$impeccable distill`

**8. All rows rendered without virtualization in 5 views**
- Location: `src/views/Disputes.tsx:62` (`.map()`, no server paging — call at `:29` has no page params), `Approvals.tsx:12-21`, `Kyc.tsx:12-20`, `Kyb.tsx:13-22`, `Teams.tsx:23-32`
- Category: Performance
- Impact: Unlike the 7 paginated views (pageSize=20), these render every record at once. Disputes can grow large.
- Recommendation: Add server-side paging (or virtualization); at minimum paginate Disputes.
- Suggested command: `$impeccable optimize`

**9. Duplicate status-badge mapping logic**
- Location: `format.ts:78-88` (disputes) vs `Transactions.tsx:27-33` (`STATUS_BADGE`), `ErrorEvents.tsx:10-15` (`sevBadge`), `Sessions.tsx:18-22` (`sessionBadge`), `PaymentOps.tsx:10-14` (`opStatusClass`)
- Category: Implementation Integrity
- Impact: Color/label drift risk across views.
- Recommendation: Consolidate into one shared status→class module.
- Suggested command: `$impeccable distill`

**10. Four near-identical row/detail helpers**
- Location: `DisputeWorkspace.tsx:32-39` (`wsRow`), `PaymentOps.tsx:219-226` (`Row`), `ErrorEvents.tsx:179-183` (`row`), `UserDetailModal.tsx:38-40` (`stat`)
- Category: Implementation Integrity
- Impact: Same label/value layout copy-pasted with styling deltas.
- Recommendation: Extract a shared `<DetailRow>`/`<StatCard>`.
- Suggested command: `$impeccable distill`

### P2 — Medium

**11. Legacy vanilla SPA was string-injection-heavy — ✅ resolved 2026-11-07**
- Location (historical): `src/PayGuard.AdminApi/wwwroot/admin/admin.js` — 100+ `innerHTML` assignments (`:69`, `:134`, `:539`), `escapeHtml()` (`:372`) applied ~100×
- Category: Implementation Integrity / Security
- Impact: The vanilla SPA was deleted; the React console is the sole admin UI. React escapes text by default via JSX (the only `dangerouslySetInnerHTML` use is static icon markup in `src/lib/icons.tsx`).
- Suggested command: none — resolved by removal.

**12. Login/ChangePassword labels not programmatically associated**
- Location: `src/views/Login.tsx:35,44` (labels) and `:36-42,47-52` (inputs with no `id`/`aria-labelledby`)
- Category: Accessibility
- Impact: Click label ≠ focus input; SR association is order-based. WCAG 1.3.1 / 3.3.2 / 2.5.3.
- Recommendation: `htmlFor` + matching `id`.
- Suggested command: `$impeccable harden`

**13. 16 hard-coded hex values in inline styles bypass tokens**
- Location: `DisputeWorkspace.tsx:23,219,238,374,421` (`#ef4444`, `#f59e0b`, `#a78bfa`, `#16a34a`), `Dashboard.tsx:80`, `ErrorEvents.tsx:86`, `PaymentOps.tsx:184-185`, `Transactions.tsx:167,192`, `Lockdown.tsx:73-74`, `Teams.tsx:118`
- Category: Theming
- Impact: Values duplicate `--danger`/`--warning`/`--success`/`--purple`/`--info` (`admin.css:113-123`); palette changes won't propagate.
- Recommendation: Reference `var(--...)` or a shared color util.
- Suggested command: `$impeccable colorize`

**14. No light/dark theme (single dark palette, no toggle)**
- Location: `admin.css:86-141` (one dark `:root` token set: `--bg:#080c18`, `--bg-surface:#0f1525`)
- Category: Theming
- Impact: No light theme, no `prefers-color-scheme`, no `data-theme` switch.
- Recommendation: If desired, add a `data-theme` light token set + toggle; otherwise document the single-theme decision.
- Suggested command: `$impeccable colorize`

**15. Dispute workspace two-pane breaks on narrow screens**
- Location: `index.css:66` (`.ws-modal{width:1120px;max-width:97vw}`), `index.css:90` (`.ws-pane-right{flex:0 0 400px}`), split at `DisputeWorkspace.tsx:176`
- Category: Responsive
- Impact: Below ~600px the workspace overflows/unreadable; no stacking media query.
- Recommendation: Stack panes + reduce modal width below 768px.
- Suggested command: `$impeccable layout`

**16. Touch targets below the 44px minimum**
- Location: `admin.css:619-623` (`.btn-sm` ≈23px), `:2273-2277` (`.btn-xs` ≈17px), `:511-528` (`.btn` ≈31px), `:2353-2370` (`.action-btn` 28px), `:1622-1628` (`.switch` 24px)
- Category: Responsive
- Impact: Most controls are below the 44px/platform recommendation — poor on touch. WCAG 2.5.5 (AAA).
- Recommendation: Enlarge `.btn-sm`/`.btn-xs`/`.action-btn`/`.switch`.
- Suggested command: `$impeccable layout`

**17. Sub-11px text**
- Location: `admin.css:238` (9px sidebar logo badge), `:257` (9px sidebar section), `index.css:36` (9px nav note), `admin.css:933` (10px `th`), `:975` (11px `.badge`); disabled-button 9px `#666/#333` ≈2.5:1 contrast (`admin.css:550-551`)
- Category: Responsive / Accessibility
- Impact: Very small secondary text; low-contrast disabled controls.
- Recommendation: Raise to 11-12px minimum; fix disabled contrast.
- Suggested command: `$impeccable typeset`

**18. Date formatting inconsistent**
- Location: full timestamps via `format.ts:66-68`; date-only via `toLocaleDateString` (`Transactions.tsx:95`, `Kyb.tsx:48`, `Kyc.tsx:62`, `Approvals.tsx:43`) vs `local(...).slice(0,10)` (`DisputeWorkspace.tsx:57`)
- Category: Implementation Integrity
- Impact: Locale-dependent drift across views.
- Recommendation: Centralize a `date()` helper beside `local()`.
- Suggested command: `$impeccable distill`

### P3 — Polish

- **19. No `:focus-visible` on `.btn`** (`admin.css:511-527`). Suggested: `$impeccable harden`.
- **20. Loading overlays not marked busy** (`DisputeWorkspace.tsx:148-154`) — add `aria-busy="true"`. Suggested: `$impeccable harden`.
- **21. Inline sub-components not memoized** (`DisputeWorkspace.tsx` PartyCard/MessageBubble/PendingRulingCard + 6 modal components). Suggested: `$impeccable optimize`.
- **22. `onNewMessage` re-registered on every chat change** (`DisputeWorkspace.tsx:90-94` dep `[chat]`; `useDisputeChat.ts:197`). Suggested: `$impeccable optimize`.
- **23. Card lists lack list semantics** (Dashboard stat cards, Teams/Approvals) — no `role="list"`/`aria-label`. Suggested: `$impeccable harden`.
- **24. Magic-number DTO enums not co-located** (`types.ts:34,38,39`; `Rules.tsx:8-13` status map) — consolidate into `format.ts`. Suggested: `$impeccable distill`.

## Patterns & Systemic Issues

- **"One modal, no a11y."** The shared `Modal` in `ui.tsx` is used by every view yet has no dialog semantics — the single highest-leverage a11y fix.
- **"Server-side paging is the house pattern — except 5 views."** 7/12 lists paginate server-side (pageSize 20); the 5 that don't (incl. Disputes) are the drift.
- **"The row/detail/badge helpers are copy-pasted."** Same 3 shapes repeated — extraction would pay off immediately.
- **"Two views left the house API client."** `Rules` and `Adapters` bypass the centralized 401 handling — a quiet auth-expiry footgun.

## Positive Findings

- **Extremely lean dependency set** — only `react`, `react-dom`, `@microsoft/signalr` (`package.json:13-16`); self-hosted fonts with `font-display: swap`.
- **No polling anywhere** — real-time chat via SignalR with `withAutomaticReconnect` backoff (`useDisputeChat.ts:46-50`); zero `setInterval` in `.tsx`.
- **Server-side pagination in 7/12 list views** — the right model, in most places.
- **Disciplined data-fetch lifecycle** — consistent `useCallback(load)` + `useEffect(()=>void load(),[load])` across views; `useMemo` used where warranted.
- **Uniform XSS escaping** — `esc()` in `format.ts:104-111` encodes `& < > " '` and is used for all user data; the one `dangerouslySetInnerHTML` (`icons.tsx:98`) renders only static SVG constants.
- **Correct auth race-guard** — `api.ts:45` prevents a stale in-flight 401 from clobbering a fresh login.
- **Comprehensive design-token system** — `admin.css:84-157` defines ~35 semantic variables (bg, text, accent, danger/warning/success/info/purple, radius, shadow, transition).
- **Real data, no fabrication** — every view loads live backend data over `/api/v1/admin`.
- **Zero TODO/FIXME/HACK/STUB/PLACEHOLDER** across all `.tsx`.
- **Security-aware Config** — tier-gated edits, masked secrets, Tier 2/3 changes behind an approval workflow (`Config.tsx:53-67`).
- **Production/Staging/Development environment banner** mitigates accidental prod actions (`Layout.tsx:65-70`).

## Recommended Actions

1. **[P0] `$impeccable harden`** — make the shared `Modal` a real dialog (role, `aria-modal`, focus trap, Escape, focus restore, close `aria-label`); make clickable rows/divs keyboard-operable; label icon-only buttons; associate Login labels with `htmlFor`/`id`.
2. **[P1] `$impeccable layout`** — replace the `<768px` sidebar `display:none` with a slide-in drawer + hamburger; stack the dispute workspace panes on narrow screens.
3. **[P1] `$impeccable distill`** — extract `<Pagination>` (7 copies), `<DetailRow>`/`<StatCard>` (4 copies), and one shared status-badge module; centralize `date()`.
4. **[P1] `$impeccable harden`** — route `Rules.tsx` and `Adapters.tsx` through `api.ts` so 401 handling is centralized.
5. **[P2] `$impeccable optimize`** — add server-side paging (or virtualization) to Disputes/Approvals/Kyc/Kyb/Teams; memoize the inline `DisputeWorkspace` sub-components.
6. **[P2] `$impeccable quieter`** — add `@media (prefers-reduced-motion: reduce)` overrides.
7. **[P2] `$impeccable colorize` + `typeset`** — replace 16 inline hexes with tokens; raise sub-11px text; fix disabled-button contrast.
8. **[P2] `$impeccable polish`** — final pass sweeping the remaining cosmetic/textual inconsistencies.

> You can ask me to run these one at a time, all at once, or in any order you prefer.
>
> Re-run `$impeccable audit` after fixes to see your score improve.