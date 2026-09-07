# PayGuard Web — Impeccable Technical Audit

- **Target:** `src/PayGuard.Web/wwwroot/app` (vanilla JS/HTML/CSS customer SPA) + `index.html` (landing page, repo root)
- **Date:** 2026-09-06
- **Method:** Static source-level audit per the Impeccable `audit` playbook (web). No running browser; findings verified by reading the shipped files.
- **Scope:** landing page (`index.html` 2444 lines), app shell (`app/index.html`, `app.js`, `app.css` 2770 lines), view modules (`auth.js`, `dashboard.js`, `transactions.js`, `escrow.js`, `kyc.js`, `disputes.js`, `profile.js`, `notifications.js`, `mock-flow.js`, `transaction-row-actions.js`, `webrtc-rider.html`).

## Audit Health Score

| # | Dimension | Score | Key Finding |
|---|-----------|-------|-------------|
| 1 | Accessibility | 1 | Labels not associated, no landmarks/h1, click-only elements, modals not dialogs, no `:focus-visible` |
| 2 | Performance | 1 | Render-blocking boot (11 scripts incl. unused SignalR), `innerHTML` rebuilds, perpetual animations, CDNs without SRI |
| 3 | Theming | 2 | Solid `--var` token system; hard-coded hex bypass + duplicated landing/app palettes |
| 4 | Responsive | 1 | Landing is genuinely responsive; the app SPA's sidebar **vanishes** below 768px with no mobile nav |
| 5 | Implementation Integrity | 1 | Dev/test artifacts shipped in production `wwwroot`; "Test App" branding; inline-script + `prompt()` auth patterns |
| **Total** | | **6/20** | **Poor — major overhaul** |

**Rating bands**: 18-20 Excellent, 14-17 Good, 10-13 Acceptable, 6-9 Poor (major overhaul), 0-5 Critical.

## Implementation Integrity Verdict — FAIL (drift between landing and app)

The **landing page is polished, responsive, accessible, and brand-consistent** — genuinely good work. The **customer app SPA under `wwwroot/app` is in a different, much rougher state**: dev/test artifacts shipped in the production-adjacent `wwwroot`, a `title` of "PayGuard — Test App", click-only interactive elements, modal-vs-dialog inconsistencies, and two separate brand palettes with the same family but different values. Two products at two quality levels.

## Executive Summary

- **Audit Health Score: 6/20 (Poor)**
- **Total issues found: 2 P0 / 7 P1 / 8 P2 / 3 P3**
- **Top critical issues:**
  1. **Mobile navigation is missing in the app SPA** — sidebar is hidden below 768px, no hamburger/menu, so a logged-in phone user cannot navigate.
  2. **Test/dev artifacts ship in the app bundle** — `mock-flow.js` (a runnable mock wizard) loads on every `/api` page; `webrtc-rider.html` ships hard-coded dev credentials; `edit_add_fns.txt` sits in `wwwroot`; title/branding say "Test App".
  3. **Keyboard/a11y gaps at scale** — `onclick` on div/tr/td with no `role`/`tabindex`; `openModal` has no dialog semantics, no Escape, no focus trap; unlabeled inputs (placeholder-is-not-a-label).
  4. **Perf boot is render-blocking** — 11 scripts with no `defer`/`async`, including a SignalR client the customer UI never uses; perpetual `animation: ... infinite` in CSS with no `prefers-reduced-motion` in the app.
- **Recommended next steps:** strip dev/test artifacts, add a mobile nav, defer scripts, wire `openModal` as an accessible dialog, then sweep tokens.

## Detailed Findings by Severity

### P0 — Blocking

**1. App SPA has no mobile navigation (sidebar hidden)**
- Location: `app.css:2444-2448` `@media (max-width:768px){ .sidebar{display:none} ... }`; no hamburger/mobile-nav equivalent anywhere in `app/index.html` or `app.js`
- Category: Responsive
- Impact: Logged-in phone/tablet users lose **all** navigation (sidebar, switch-role, Sign Out). App becomes un-navigable below 768px. (Contrast: the landing page has a correct hamburger + `role="dialog"` menu — `index.html:1663,1672`.)
- Guideline: WCAG 2.1 AA 1.3.2 (meaningful sequence); mobile-first responsive design
- Recommendation: Add a hamburger + slide-in drawer (with focus management), or auto-collapse the sidebar into a top bar.
- Suggested command: `$impeccable layout`

**2. Dev/test artifacts shipped in the app bundle**
- Location: `app/index.html:30` loads `mock-flow.js` (529-line runnable mock wizard with hard-coded phone/laptop product and ₦50,000 amounts — `mock-flow.js:53-56`); `webrtc-rider.html:34-38` hard-codes `ws://localhost:5061/ws` + `webrtc-rider`/`testpassword`; `edit_add_fns.txt` (6 KB) sits in `wwwroot/app`; `app/index.html:6` `<title>PayGuard — Test App</title>`; `auth.js:11` `<h1>PayGuard Test App</h1>`
- Category: Implementation Integrity
- Impact: Mock endpoints and dev credentials are served from the same URL space as the real API. Petty test branding and leftover scratch files signal an unfinished deploy.
- Recommendation: Remove `mock-flow.js` from the bundle (mock UI is `src/PayGuard.AdminApi`/MIDDLEWARE territory, not the customer app), delete `webrtc-rider.html` (or gate it behind a dev flag), delete the scratch `.txt`, and fix the title/branding.
- Suggested command: `$impeccable clarify` (copy) + `$impeccable optimize` (bundle)

### P1 — Major

**3. Click-only interactive elements are not keyboard-operable**
- Location: `notifications.js:22` `<div onclick="markRead(...)">`; `dashboard.js:105-120` `.quick-action` divs, `:141` `<tr onclick=...>`, `:150` `<td onclick=...>`; `transactions.js:575` timeline `<div onclick=...>`
- Category: Accessibility
- Impact: Keyboard/SR users can't activate money-moving/notification actions. WCAG 2.1.1 (Keyboard).
- Recommendation: Add real `<button>` semantics or `role="button"`+`tabindex=0`+Enter/Space handling; keep the affordance honest.
- Suggested command: `$impeccable harden`

**4. Modals are not accessible dialogs**
- Location: `app.js:566-576` `openModal` — overlay-click close, no `role="dialog"`, no `aria-modal`, no `aria-labelledby`, no Escape, no focus trap/restore
- Category: Accessibility
- Impact: Screen readers can't detect the dialog; keyboard-only users can tab out behind it. WCAG 4.1.2 + best practice.
- Recommendation: Adopt `<dialog>` or proper `role="dialog" aria-modal="true"` + focus trap + Escape + focus restore.
- Suggested command: `$impeccable harden`

**5. Labels are not programmatically associated with inputs**
- Location: `auth.js:19-20`, `auth.js:586`, `app.js:626` — `<label>` never has `for`; inputs carry `id` but no `aria-labelledby`; `transactions.js`/`escrow.js`/`kyc.js` forms repeat this
- Category: Accessibility
- Impact: SRs get placeholder-as-label; tapping the label does not focus the input. WCAG 1.3.1 / 3.3.2.
- Recommendation: `for` ↔ `id` (or `aria-labelledby`) on every label/input pair; keep placeholders as hints.
- Suggested command: `$impeccable harden`

**6. Render-blocking boot + unused 3rd-party script**
- Location: `app/index.html:17-30` — SignalR 8.0.0 from jsdelivr (no `defer`, and SignalR is unused by the customer UI) + 10 local `<script>`s, all parser-blocking; Google Fonts `<link>` at `:10`
- Category: Performance
- Impact: First paint blocks on every script including a CDN dependency the app never uses; no SRI on external CDNs (supply-chain).
- Recommendation: `defer` all non-critical scripts, remove SignalR from this shell, add `integrity=` to retained CDNs (or self-host).
- Suggested command: `$impeccable optimize`

**7. Perpetual infinite CSS animations, no reduced-motion in app**
- Location: `app.css:1180` `spin 0.6s linear infinite`, `app.css:2087/2097`, `app.css:1928` `tl-pulse 2s ease-in-out infinite`, `app.css:2106` `dispatchPulse 2.4s infinite`; **no `prefers-reduced-motion` anywhere in `app.css`** (landing has it at `index.html:77-92` and JS `2272-2290`)
- Category: Accessibility
- Impact: Vestibular-sensitive users get unguarded motion in a money app; battery/GPU on mid-range phones.
- Recommendation: Add `@media (prefers-reduced-motion: reduce)` overrides; drop the always-on pulse on status pills/rows.
- Suggested command: `$impeccable quieter`

**8. Hard-coded hexes bypass the token system**
- Location: `app.css:1101` `#dc2626`, `:1107` `#b91c1c`, `:1111` `#15803d`, `:655` `rgba(248,113,113,0.15)`, `:874/948/961` `#0f1620`, `:921` `#141b27`, `:939` `#cbd5e1` (all duplicating tokens like `--danger`/`--success`)
- Category: Theming
- Impact: Buy/Sell theme-switch (CSS var overrides at `app.css:148-154`) won't propagate; palette drift.
- Recommendation: Replace with `var(--...)` references.
- Suggested command: `$impeccable extract`

**9. Duplicated brand palette between landing and app**
- Location: `index.html:36-75` landing tokens (`--navy:#0A254A; --indigo:#635BFF; --emerald:#10B981; ...`) vs app `--accent:#818cf8; --theme-primary:#6366f1` (`app.css:84-155`)
- Category: Theming / Implementation Integrity
- Impact: Same family, different values, no single source of truth — drift risk and a visible mismatch if both surfaces are on the same domain.
- Recommendation: Unify tokens (single `tokens.json` / shared CSS custom-property file).
- Suggested command: `$impeccable extract`

### P2 — Minor

- **10. No `:focus-visible`** — repo-wide grep: zero matches. Focus only on form controls (`app.css:803-808`). Buttons/links rely on the UA ring. Suggested: `$impeccable harden`.
- **11. Sub-12px text.** `dashboard.js:213` `font-size:10px` Appeal button; `notifications.js:25` 12px body; `app.css:2010` `.tl-chain-meta` 11px; `auth.js:352` 10px "No photo". Suggested: `$impeccable typeset`.
- **12. No SPA landmarks / h1 hierarchy.** `app/index.html:14` single `<div id="app">`; top-level views start at `<h2>` (`dashboard.js:55`, `transactions.js:14`), only login has `<h1>`. Suggested: `$impeccable harden`.
- **13. `window.confirm`/`prompt` for sensitive actions.** `transactions.js:693-706` step-up via `window.prompt('Confirm your password…')` sent as `X-Step-Up-Password`; `window.confirm` approve/release dialogs elsewhere. Prompt-based credential capture is a UX/security anti-pattern. Suggested: `$impeccable harden` (+ real modal).
- **14. Inline-script string-built into `innerHTML`.** `transactions.js:395` builds `<script>setTimeout(...)</script>` in dynamic HTML — fragile and CSP-hostile. Suggested: `$impeccable optimize`.
- **15. Every view rebuilt via `innerHTML`.** `apiGet`→string→`innerHTML` in `dashboard.js:10-14`, `transactions.js`, etc. No DOM persistence, re-queries on navigation. Suggested: `$impeccable optimize`.
- **16. CDNs without SRI.** SignalR (jsdelivr), sip.js from unpkg (`webrtc-rider.html:53`). Suggested: add `integrity` or self-host.
- **17. Password toggles are `tabindex="-1"` (mouse-only).** `auth.js:20/72/586`, `app.js:626` (they *do* have `aria-label="Toggle password visibility"` — positive).
- **18. Token-based auth anti-patterns.** Manual base64 JWT decode + client-side role parsing, `activeRole='Buyer'` forced post-login (`auth.js:39-49`); tokens in `localStorage`. (Verify JWT secret handling server-side before launch.)

### P3 — Polish

- **19. Title-only affordance.** `app.js:496` switch-role button uses `title="Switch role"` with no `aria-label`.
- **20. Product images are data-URL simulations.** `escrow.js:317/492` — placeholders served as real product images. (Verify real CDN asset pipeline before launch.)
- **21. Server returns unused bundle.** `microsoft/signalr` never referenced from customer JS — dead weight.

## Patterns & Systemic Issues

- **"The landing page and the app SPA are two different quality tiers."** Landing: fluid `clamp()`, hamburger dialog menu, `prefers-reduced-motion`, real `aria-invalid` validation, toast `role="alert"`. App: hidden sidebar, click-only elements, no dialog semantics, no reduced-motion, "Test App" branding.
- **"HTML-as-DOM-string everywhere."** Everything is `innerHTML` with `onclick="fn('id')"` inline handlers (100+ matches repo-wide); the entire UI depends on globals, and strict CSP would break it. Escaping is applied consistently (`esc()`, `textContent` toasts) — the risk is construction fragility, not an obvious current XSS.
- **"Tokens exist but are bypassed and duplicated."** Two palettes (landing/app), plus hex hard-codes in the app's own CSS.

## Positive Findings

- **Alt text is complete** — all shipped `<img>` have `alt` (`escrow.js:317,492-493`, `auth.js:352`).
- **Escape discipline** — user-provided values are consistently `esc()`-escaped in dynamic HTML (`notifications.js:24`, rows, `profile.js:31-32`); `toast()` uses `textContent` (`app.js:148-152`).
- **Landing page is exemplary** — responsive `clamp()` type, accessible hamburger dialog, `prefers-reduced-motion` CSS + JS, `aria-invalid` real-time validation (`index.html:2326-2333`), toast `role="alert"`.
- **Server re-validates the client**: consent `kyc.js:168` "never trust the DOM alone"; `api()` has a 20s AbortController + 401 handling (`app.js:256-320`); `apiUpload` 60s timeout (`disputes.js:7-28`).
- **Consent region is keyboard-accessible** with visible outline (`auth.js:198`, `app.css:592-594`).
- **Theming foundation is solid** — the `--var` token block in `app.css:84-155` is genuinely good.

## Recommended Actions

1. **[P0] `$impeccable layout`** — add mobile drawer/nav so the app SPA is usable below 768px.
2. **[P0] `$impeccable clarify` + `optimize`** — strip dev/test artifacts (`mock-flow.js`, `webrtc-rider.html`, `edit_add_fns.txt`), fix "Test App" branding; drop unused SignalR, add `defer` + SRI.
3. **[P1] `$impeccable harden`** — `openModal` → accessible dialog; `role`/`tabindex` + keyboard handling for click-only elements; `for`/`id` label association; `:focus-visible`; step-up via modal (no `prompt()`).
4. **[P1] `$impeccable quieter`** — `prefers-reduced-motion` overrides for the perpetual pulse/spin animations.
5. **[P1] `$impeccable extract`** — unify landing/app tokens; replace hard-coded hex with `var(--...)`.
6. **[P2] `$impeccable typeset`** — raise the sub-12px floor; enforce an 11px minimum.
7. **[P2] `$impeccable polish`** — final pass once the above land.

> You can ask me to run these one at a time, all at once, or in any order you prefer.
>
> Re-run `$impeccable audit` after fixes to see your score improve.