# PayGuard Admin Portal — Design System

> **Version:** 1.1
> **Source:** `src/PayGuard.AdminApi/wwwroot/admin/admin.css`, `admin.js`
> **Last synced:** July 29, 2026
> **Regenerate from this file if CSS is lost or corrupted.**

---

## 1. Design Philosophy

Admin dashboard with a distinct identity from the user app. Same deep dark fintech base, but differentiated by a **gold accent (#F5A623)** instead of indigo. The admin experience signals authority, monitoring, and control through its color choices and denser information density.

**Key principle:** Admin should feel powerful and trustworthy — gold communicates premium oversight. Charts, config management, and data tables are first-class citizens.

---

## 2. Design Tokens (CSS Custom Properties)

### 2.1 Background Layers

```css
--bg:            #080c18;   /* Page background */
--bg-surface:    #0f1525;   /* Elevated panels, modals */
--bg-elevated:   #161e30;   /* Hover states */
--bg-hover:      #1a2338;   /* Row/button hover */
--bg-input:      #0a0f1e;   /* Form inputs */
--bg-sidebar:    #060a14;   /* Left navigation */
--bg-card:       #0f1525;   /* Cards */
--bg-card-hover: #161e30;   /* Card hover */
```

**Identical to web app** — shared foundation, differentiated by accent color only.

### 2.2 Borders

```css
--border:       #1e2a45;
--border-light: #2a3a5c;
```

### 2.3 Text Colors

```css
--text:        #f0f4fc;
--text-muted:  #8899b4;
--text-dim:    #7a8ba8;
```

### 2.4 Accent — Gold (Admin Distinction)

```css
--accent:        #F5A623;   /* Gold */
--accent-hover:  #d4941f;
--accent-active: #b8831a;
--accent-light:  rgba(245, 166, 35, 0.10);
--accent-glow:   rgba(245, 166, 35, 0.18);
--accent-text:   #F5A623;
```

### 2.5 Theme Tokens (Mapped to Gold)

```css
--theme-primary:       #F5A623;
--theme-accent:        #F5A623;
--theme-accent-dark:   #d4941f;
--theme-accent-light:  rgba(245, 166, 35, 0.10);
--theme-glow:          rgba(245, 166, 35, 0.18);
```

### 2.6 Semantic Colors, Radius, Shadows, Motion

Identical to web app — see web design system §2.6-2.9.

**Difference from web app:** Selection color uses `var(--accent)` with `color: #121212` (dark text on gold) instead of white text.

---

## 3. Typography

Identical to web app — see web design system §3 — with one addition:

**Brand font (logo only):** Gibed, self-hosted at `fonts/gibed.otf`. Renders the lowercase `pg` mark and `payguard` wordmark in the sidebar brand and login card. Weight 400 only (single-weight display face — never synthesize bold), lowercase, letter-spacing 0.01em.

```css
.sidebar-brand .logo-icon,
.sidebar-brand .brand-word,
.login-card .logo-icon,
.login-card .brand-word {
    font-family: 'Gibed', 'Comfortaa', 'Comfortaa Local', sans-serif;
    font-weight: 400;
    text-transform: lowercase;
    letter-spacing: 0.01em;
}
```

The React admin (`PayGuard.AdminWeb`) bundles the same font via Vite from `src/styles/fonts/gibed.otf`.

---

## 4. Component Patterns

### 4.1 App Shell

Same layout as web app (sidebar 240px + main content), with these differences:
- Sidebar has a **refresh row** below logo (`sidebar-refresh-row`)
- Sidebar has **audit pulse indicator** (gold dot animation)
- Main content has `.main > .loading` with flex: 1 for centering
- Environment banner at very top of sidebar

### 4.2 Sidebar Differences from Web

- `.sidebar` uses `overflow: hidden` instead of `overflow-y: auto`
- Logo: `pg` mark + lowercase "payguard" wordmark in Gibed (React admin); vanilla SPA uses "pg · payguard admin" text
- Additional `.sidebar-refresh-row` for manual data refresh
- `.sidebar-nav` preserves scroll position across re-renders via `requestAnimationFrame`
- Nav items organized in labeled sections: MAIN, USERS, SETTINGS

### 4.3 Buttons

Same `.btn` base, with these admin-specific behaviors:

| Variant | Background | Text | Notes |
|---------|-----------|------|-------|
| Primary | `--accent` (#F5A623) | #121212 | Gold primary — dark text |
| Primary:hover | `--accent-hover` | — | Glow effect |
| Primary:active | `--accent-active` | — | Reduced glow |
| Primary:disabled | #333 | #666 | Muted, no glow |
| Info | `--info-btn` (#3b82f6) | #fff | Blue glow on hover |
| Purple | `--pink-btn` (#ec4899) | #fff | Pink glow on hover |
| Outline | transparent + `--border` | text | Hover: `--bg-hover` |
| Ghost | transparent | muted | Hover: `--bg-hover`, `--text` |
| Success | #15803d | #fff | Green glow |
| Warning | `--warning` (#f59e0b) | #000 | — |

Note: Admin primary uses the accent directly (`--accent`), not `--theme-accent-dark`.

### 4.4 Stats Grid & Stat Cards

Same grid and card structure as web app, plus:

**Progress bars within stat cards:**
```css
.stat-progress { height: 4px; background: var(--border); border-radius: 2px; }
.stat-progress-bar { height: 100%; border-radius: 2px; transition: width 0.5s ease; }
```
Colors: `.green` / `.yellow` / `.red` — matching semantic colors.

**Clickable stat cards:** Use `[data-onclick]:hover { cursor: pointer; }` attribute selector.

### 4.5 Redesigned Dashboard Stat Cards

```css
.dash-redesigned-card {
    display: flex; flex-direction: column;
    padding: 20px 16px; min-height: 140px; position: relative;
}
```

- Header row: icon (28x28) + label (10px) — both top-aligned
- Value: flex: 1, centered both axes, **32px** font, 800 weight
- Subtitle: bottom-center, 11px, `--text-dim`
- Admin stat value is larger (32px) than web (28px)

### 4.6 Charts

```css
.charts-row {
    display: grid;
    grid-template-columns: repeat(3, 1fr);
    gap: 16px;
}
```

- Chart tabs (7-day / 30-day / 90-day): pill tabs with gold active state
- Canvas wrapper: `height: 280px`, canvas fills 100% width/height
- Chart type: line chart with `#F5A623` line, 0.08 opacity fill, tension 0.3
- Axes: grid `rgba(255,255,255,0.04)`, tick labels `#8899b4` at 10px
- Responsive: 2 cols at <=1024px, 1 col at <=768px

### 4.7 Tables

Same base as web app, with these additions:
- `.cell-secondary`: 11px, `--text-dim`, for secondary row info
- Admin-specific dashboard table: `.admin-dash-txn-table` (prefix to avoid conflicts)

### 4.8 Modals

Same as web app, with these additions:
- `.modal .close-btn`: dedicated close button (x character), 20px, `--text-muted`, hover becomes `--text` + `--bg-hover`
- `.modal-detail-grid`: 2-column grid, gap 12px
- `.modal-detail-item label`: 11px, `--text-dim`
- `.modal-detail-item span`: 14px, font-weight 500
- `.modal-header`: flex row, space-between, align-center, margin-bottom 16px

### 4.9 Toggle Switch

Two variants (functionally identical):

**`.switch` + `.slider` (modern):**
```css
.switch { width: 44px; height: 24px; }
.switch .slider { background: var(--border); border-radius: 24px; }
.switch .slider::before { content: ''; height: 18px; width: 18px;
    left: 3px; bottom: 3px; background: var(--text); border-radius: 50%;
    transition: transform 0.2s ease; }
.switch input:checked + .slider { background: var(--success); }
.switch input:checked + .slider::before { transform: translateX(20px); background: #fff; }
```

**`switch-lg` variant:** width 52px, height 28px, 22px knob, translates 24px.

**`.toggle-switch` + `.toggle-slider` (legacy):** Same dimensions. Kept for backward compatibility.

### 4.10 Config Service Grid

```css
.config-services-grid {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(340px, 1fr));
    gap: 12px;
}
```

Each card: flex row, icon + info (name + description) + action toggle. Hover: `--border-light`, `--bg-hover`.

### 4.11 Config List & Search

- Items: flex row between key (monospace), value, description, action buttons
- Key: 11px JetBrains Mono, gold color, max 220px, truncated with ellipsis
- Category header: 10px uppercase, `--text-dim`, gap 8px, with count badge
- Search: icon inside input, 36px left padding, `--accent-glow` on focus
- No results: centered, muted text with icon
- Row hover: `--bg-hover`

### 4.12 Badges

Same badge system as web app:
- `.badge-green`, `.badge-yellow`, `.badge-red`, `.badge-blue`, `.badge-gray`, `.badge-purple`, `.badge-pink`
- `.badge-dot`: 6px circle, green/yellow/red/blue variants

### 4.13 Detail Sidebar

```css
.detail-sidebar {
    display: grid; grid-template-columns: 1fr 1fr; gap: 12px;
    padding: 16px; background: var(--bg);
    border: 1px solid var(--border); border-radius: var(--radius);
}
```

### 4.14 Avatar Circles

```css
.avatar-circle { width: 36px; height: 36px; border-radius: 50%; font-weight: 700; font-size: 13px; display: flex; align-items: center; justify-content: center; }
.blue   { background: var(--info-bg);    color: var(--info); }
.green  { background: var(--success-bg); color: var(--success); }
.purple { background: var(--purple-bg);  color: var(--purple); }
.red    { background: var(--danger-bg);  color: var(--danger); }
.gold   { background: var(--accent-light); color: var(--accent); }
```

### 4.15 User Row

```css
.user-row { display: flex; align-items: center; gap: 10px; }
.user-name { font-weight: 600; font-size: 13px; }
.user-email { font-size: 11px; color: var(--text-dim); }
```

### 4.16 File Link

```css
.file-link { color: var(--accent); font-size: 12px; max-width: 200px;
    display: inline-block; overflow: hidden; text-overflow: ellipsis;
    white-space: nowrap; }
```

### 4.17 Tier Badge

```css
.tier-badge { font-size: 10px; padding: 2px 8px; border-radius: 10px; }
```

### 4.18 Timeline Chain

Identical to web app. See web design system section 5.10.

### 4.19 Payment Links Stats Grid

```css
.payment-links-stats {
    grid-template-columns: repeat(auto-fill, minmax(200px, 1fr));
}
.payment-links-stats .stat-value {
    overflow: hidden; text-overflow: ellipsis; white-space: nowrap;
}
```

### 4.20 Button Icon Muted

```css
.btn-icon-muted {
    background: none; border: none; cursor: pointer; font-size: 12px;
    margin-left: 4px; color: var(--text-muted);
    transition: color var(--transition);
}
.btn-icon-muted:hover { color: var(--text); }
```

### 4.21 Toast with Action (Audit Deep-Link)

Toasts may carry one optional **action** — a small underlined button rendered
after the message (same color as the toast text; inherits `font: inherit`).
The canonical action is **"View audit log"**: it deep-links into the Audit Logs
view with the search box pre-filled so the just-written audit entry is the top
result. Uses the `auditInitialSearch` state in `App.tsx` (keyed remount via
`<AuditLogs key=…>`) and the `onOpenAudit(search)` prop chain.

```tsx
// components/ui.tsx
export function toast(message: string, kind: ToastKind = 'info',
                      action?: { label: string; onClick: () => void }) { … }

// View wiring (App.tsx)
case 'appusers': return <AppUsers isSenior={isSenior}
    onOpenAudit={(s) => { setAuditInitialSearch(s); setView('audit'); }} />;

// Usage — the search key MUST match the audit record's EntityId
// (see §4.22 for the server-side contract)
toast('User disabled', 'success',
    { label: 'View audit log', onClick: () => onOpenAudit(user.id) });
```

Rules:
- One action per toast, maximum — a toast is a glanceable confirmation, not a menu.
- Actions are ephemeral (toast lifetime ≈ 3.2 s); never put navigation that
  cannot be missed inside a toast action — repeat it in the target view.
- Destructive-action confirmations SHOULD always carry the audit deep-link.

### 4.22 Modal-Only Destructive Actions

Destructive, irreversible, or account-terminating operations (delete user,
revoke all tokens, clear device binding, lockdown toggles) MUST NOT be exposed
as one-click buttons in table rows — the click target is too small and the
context (which user? what state?) is invisible. They live inside the **detail
modal** (`UserDetailModal`), where the full record (email, roles, KYC, status)
is on screen before the operator acts, and confirmation requires typing the
exact verb (e.g. `DELETE`) rather than clicking through a generic dialog.

```tsx
// The ONLY delete entry point (App Users + Teams share UserDetailModal):
{isSenior && (
  <button className="btn btn-sm btn-danger" onClick={() => void deleteUser(u)}>
    Delete User
  </button>
)}
// deleteUser() prompts: Type DELETE to confirm. — row buttons never delete.
```

Rules:
- Permission-gate visibility (`isSenior` / role check) — a hidden control, not a disabled one.
- The success toast carries the audit deep-link (§4.21).
- Server-side authorization is the real gate (e.g. `Users.Delete` is
  SuperAdmin-only in `RolePermissions`); the UI gating is defense-in-depth.

---

## 5. Admin-Specific Features

### 5.1 Environment Banner

```css
.env-banner { padding: 8px 12px; font-size: 11px; font-weight: 700;
    text-align: center; letter-spacing: 0.5px; text-transform: uppercase; }
.env-production  { background: linear-gradient(90deg, #7f1d1d, #991b1b, #7f1d1d); color: #fecaca; border-bottom: 2px solid #ef4444; animation: envPulse 2s ease-in-out infinite; }
.env-staging     { background: linear-gradient(90deg, #713f12, #854d0e, #713f12); color: #fef9c3; border-bottom: 2px solid #eab308; }
.env-development { background: linear-gradient(90deg, #064e3b, #065f46, #064e3b); color: #a7f3d0; border-bottom: 2px solid #22c55e; }
```

### 5.2 Audit Pulse

```css
.sidebar-audit-pulse {
    display: inline-block; width: 8px; height: 8px; border-radius: 50%;
    background: var(--accent); margin-left: auto;
    animation: auditPulse 1.5s ease-out; box-shadow: 0 0 6px var(--accent);
}
```

### 5.3 Lockdown State

```css
.restricted-state { text-align: center; padding: 32px; }
.restricted-state .lock-icon { font-size: 40px; margin-bottom: 8px; }
```

### 5.4 Audit Deep-Link Search Keys (server contract)

The "View audit log" toast action (§4.21) only works if the search key matches
what the backend actually wrote. Contract (all searchable via the audit
`search` filter, which matches `AdminId`, `Action`, `EntityType`, `EntityId`,
and `Details`):

| Operation | Audit Action | EntityId (search key) | Deep-link wired |
|---|---|---|---|
| Delete user (hard or soft) | `DeleteUser` | user GUID | ✅ React + vanilla |
| Disable / enable user | `DisableUser` / `EnableUser` | user GUID | ✅ React + vanilla |
| Revoke all tokens | `RevokeUserTokens` | user GUID | ✅ React + vanilla |
| Clear device binding | `ClearDeviceBinding` | user GUID | ✅ React + vanilla |
| Revoke one session | `RevokeUserSession` | session id | ✅ React + vanilla |
| Lockdown aspect toggle | `ToggleLockdown` | `lockdown.{aspect}` | ✅ React + vanilla |
| Global lockdown | `GlobalLockdown` | `lockdown.global` | n/a — API-only endpoint (no admin UI caller); row reachable via manual audit search |
| Break-glass activate | `ActivateBreakGlass` | **aspect** (string, not the session id) | ✅ React + vanilla |
| Break-glass revoke | `RevokeBreakGlass` | access (session) id | ✅ React + vanilla |
| KYC approve / reject | `ApproveKycDocument` / `RejectKycDocument` | document GUID | ✅ React + vanilla |
| Ruling proposed / approved / rejected | `DisputeResolutionProposed` / `Approved` / `Rejected` | dispute GUID | ✅ React + vanilla |
| Dispute escalate / dismiss | `EscalateDispute` / `DismissDispute` | dispute GUID | ✅ React + vanilla |

All destructive/admin-action toasts in both UIs now carry the deep-link; there
are no known wiring gaps left.

When adding a new destructive action: log the entity's stable ID as `EntityId`
so the deep-link key is predictable, then pass that same key to
`onOpenAudit(...)` (React) or `auditToastAction(...)` (vanilla SPA). If the
audit write is missing or the EntityId shape is wrong, the deep-link silently
searches to an empty result — treat that as a bug in the action, not in the
audit view.

### 5.5 Mobile App Coverage (PayGuard.Mobile submodule)

The mobile app (React Native, `src/PayGuard.Mobile` submodule) has no admin
UI and no in-app audit viewer — its audit coverage is **server-side**: every
mutating call it makes flows through `PayGuard.Web`, where
`UserAuditLoggingMiddleware` writes one row per mutating `/api/v1/` request
(`ActorType='User'`, `Action = "METHOD path-shape"`, `EntityId` = first GUID
path segment, link tokens redacted per §29 of the hardening spec). Admins
deep-link into those rows from this UI using the same audit search box.

Mobile action → audit row mapping (from `src/PayGuard.Mobile/src/api/*`):

| Mobile action | Route (shape) | Audit EntityId | Deep-linkable |
|---|---|---|---|
| Revoke delegation (`DelegationsScreen`) | `DELETE /api/v1/delegations/{id}` | delegation GUID | ✅ search the GUID |
| Issue delegation (incl. step-up) | `POST /api/v1/delegations` | delegation GUID via explicit `CreateDelegation` row (§5.4 contract) | ✅ search the GUID |
| Create escrow / transitions | `POST /api/v1/escrow/…` | transaction GUID (when in path) | ✅ |
| Create / redeem payment link | `POST /api/v1/payment-links/…` | link GUID; 64-hex token redacted | ✅ |
| Dispute open / messages | `POST /api/v1/disputes/…` | dispute GUID (when in path) | ✅ |
| KYC upload | `POST /api/v1/kyc/…` | document GUID (when in path) | ✅ |

**Former server-side gaps — both closed:**

1. ~~`POST /api/v1/delegations` writes a row with an empty `EntityId`~~ —
   closed: `DelegationService.CreateAsync` now writes an explicit
   `CreateDelegation` audit row through the hash-chained `AdminRepository`
   with `EntityId` = the new delegation's id (`RevokeDelegation` likewise on
   revoke). Best-effort, mirroring `RulingsController`; the middleware row
   (empty `EntityId`, HTTP transport facts) still accompanies it.
2. ~~`UserAuditLoggingMiddleware` has no dedicated unit tests~~ — closed:
   `tests/PayGuard.Web.Tests/Middleware/UserAuditLoggingMiddlewareTests.cs`
   covers redaction (§29), GUID/`EntityId` extraction, route filtering
   (skip prefixes + audited GETs), empty-actor fallback, and the
   "audit-write failure never fails the request" guarantee.

Rule for future mobile features: if the action is mutating, the middleware
row comes for free — but if admins will need to *find* it, make sure the
route carries the entity's GUID (or add an explicit audit row server-side),
and add the mapping to this table.

Mobile E2E hooks live in `scripts/qa-mobile-e2e.cjs` and
`scripts/e2e-mobile-flow-test.js`; the staging smoke test
(`scripts/staging-admin-smoke-test.sh`) covers the admin-side consumption of
these rows.

**Staging verification (2026-09-16).** The delegation mapping above was
verified end-to-end against staging by
`scripts/staging-delegation-e2e.sh`: two fresh users complete the full
register → email/phone OTP → credentials → BVN/bank KYC flow (OTP codes read
from Redis because staging's email adapter is misrouted — see the script
header), the delegator issues a `CreateEscrowLink` delegation to the
delegate's escrow id, revokes it, and the admin audit search on the
delegation GUID returns all three rows: the middleware transport row,
`CreateDelegation`, and `RevokeDelegation` — exactly the contract in §5.4.
Operational notes baked into the script: `AuthRegister` is limited to
3/min (the script retries 429s with a 65s backoff) and KYC field lengths
are enforced server-side (BVN 11 digits, account number 10).

**Follow-up verification (2026-09-17).** Three findings from that run were
resolved and re-verified by the mobile-contract harness
`scripts/mobile-delegation-e2e.cjs` (pure HTTP; uses the mock OTP `111111`,
so no Redis access needed):

1. **Staging email adapter fixed** — staging compose now runs its own
   Mailpit (`MAILPIT__HOST` env on both api containers, host port 8026),
   and registration OTP emails are confirmed arriving via Mailpit's REST
   API. The Redis OTP workaround in the bash script is no longer required
   on fresh deployments.
2. **Spurious 409 on `GET /delegations/granted` fixed** —
   `DelegationService.RecordExpiredDelegations` abandoned its
   `GetRecentlyExpiredDelegations` query fire-and-forget (the
   `IsCompletedSuccessfully` early-return never fires against a real
   database), so the next awaited EF call raced it on the shared scoped
   context and the exception middleware mapped the
   `InvalidOperationException` to 409. It is now a properly awaited
   `RecordExpiredDelegationsAsync` (InMemory-based tests completed
   synchronously, which is why the suite never caught it). Also asserted
   live: re-revoke stays idempotent per spec §14 — HTTP 200 and exactly
   one `RevokeDelegation` audit row.
3. **Mobile contract coverage** — the harness drives the app's exact
   `delegationApi` contract (create → granted → revoke → re-revoke →
   audit deep-link → SuperAdmin cleanup) and cleans up its test users,
   each deletion audited.

---

## 6. Layout Patterns

| Pattern            | CSS                                                    |
|--------------------|--------------------------------------------------------|
| Stats grid         | `repeat(auto-fill, minmax(220px, 1fr)); gap: 14px`     |
| Charts row         | `repeat(3, 1fr); gap: 16px`                            |
| Config grid        | `repeat(auto-fill, minmax(340px, 1fr)); gap: 12px`     |
| Form rows          | `1fr 1fr; gap: 12px`                                   |
| Modal detail grid  | `1fr 1fr; gap: 12px`                                   |
| Payment links stats| `repeat(auto-fill, minmax(200px, 1fr))`                |
| Pagination         | `flex-between`, border-top, 12px 16px padding          |

---

## 7. Animations

| Name         | Duration | Usage                        |
|--------------|----------|------------------------------|
| `spin`       | 0.6s     | Loading spinners             |
| `slideIn`    | 0.25s    | Toast notifications          |
| `fadeIn`     | 0.15s    | Modal overlay                |
| `slideUp`    | 0.2s     | Modal panel                  |
| `tl-pulse`   | 2s       | Active timeline dot          |
| `tl-fadeIn`  | 0.2s     | Timeline detail expand       |
| `auditPulse` | 1.5s     | Audit indicator notification |
| `envPulse`   | 2s       | Production banner attention  |

---

## 8. Responsive Breakpoints

| Breakpoint | Changes                                                           |
|------------|-------------------------------------------------------------------|
| <=1024px   | `main` padding to 20px, charts to 2 cols, modal-detail-grid to 1 col |
| <=768px    | Sidebar hidden, stats to 2 cols, form-row to 1 col, chart-height to 200px, pagination to column |
| <=480px    | Stats to 1 col, modal padding to 16px                              |

---

## 9. Utility Classes

```css
.text-muted { color: var(--text-muted); }
.text-dim   { color: var(--text-dim); }
.text-center { text-align: center; }
.flex-row   { display: flex; gap: 8px; flex-wrap: wrap; align-items: center; }
.flex-between { display: flex; justify-content: space-between; align-items: center; }
.btn-xs     { font-size: 11px; padding: 2px 8px; border-radius: var(--radius-sm); }
.section-subtitle { font-size: 13px; color: var(--text-muted); margin-bottom: 16px; }
.stat-card--clickable { cursor: pointer; }
.stat-icon--lg svg { width: 20px; height: 20px; }
.form-label { font-size: 11px; color: var(--text-muted); display: block; margin-bottom: 4px; }
.form-label-compact { font-size: 12px; font-weight: 600; color: var(--text-muted); }
.btn-icon-muted { background: none; border: none; cursor: pointer; font-size: 12px; color: var(--text-muted); }
```

---

## 10. JavaScript API Functions (from admin.js)

| Function | Purpose |
|----------|---------|
| `apiGet(path)` | GET request to admin API |
| `apiPost(path, body)` | POST request to admin API |
| `apiPut(path, body)` | PUT request to admin API |
| `apiDel(path)` | DELETE request to admin API |
| `authPost(path, body)` | POST to auth endpoint |
| `escapeHtml(str)` | HTML entity escaping |
| `renderPagination()` | Renders Previous/Next pagination |
| `sidebarIcon(svgContent)` | Wraps SVG in icon span |
| `prevPage()` / `nextPage()` | Pagination navigation |
| `doSearch()` | Trigger search from input |
| `handleLogout()` | Clears token and renders login |
| `loadTrendChart(days, btn)` | Renders Chart.js trend line |
| `toggleAdapter(type, name, enable)` | Toggle adapter provider |
| `setActiveAdapterProvider(type)` | Set active adapter provider |
| `setAdapterRoutingMode(type)` | Set adapter routing mode |
| `editAdapterPriority(type, name)` | Edit adapter priority |

---

## 11. Regeneration Checklist

1. Rebuild `:root` custom properties (section 2)
2. Rebuild base reset and typography (section 3)
3. Rebuild sidebar with environment banner, logo, refresh row, nav groups (4.1-4.2)
4. Rebuild buttons with gold primary, danger, success, info, outline, ghost variants (4.3)
5. Rebuild stat cards with progress bars (4.4-4.5)
6. Rebuild chart containers with tabs and Chart.js integration (4.6)
7. Rebuild tables with header/cell styles (4.7)
8. Rebuild modals with detail grid and close button (4.8)
9. Rebuild toggle switches — both modern `.switch` and legacy `.toggle-switch` (4.9)
10. Rebuild config grid, config list, config search with inline editing (4.10-4.11)
11. Rebuild badges, pagination, timeline, detail sidebar, avatar circles (4.12-4.18)
12. Rebuild payment links stats grid (4.19)
13. Rebuild environment banners (5.1)
14. Rebuild animations (section 7)
15. Rebuild responsive breakpoints (section 8)
16. Rebuild utility classes (section 9)
17. Rebuild JavaScript API helpers and admin functions (section 10)

---

## 12. Key Visual Differences from Web App

| Feature             | Web App                  | Admin Portal              |
|---------------------|--------------------------|---------------------------|
| Accent color        | Indigo `#818cf8`         | Gold `#F5A623`            |
| Primary button      | `--theme-accent-dark`    | `--accent` (gold)         |
| Selection color     | White text on accent     | Dark text (#121212) on gold |
| Login glow          | Indigo radial gradient   | Gold radial gradient      |
| Tab active          | `--theme-accent`         | `--accent`                |
| Spinner top color   | `--theme-accent`         | `--accent` (gold)         |
| Disabled primary    | Inherited opacity        | Explicit: #333 / #666     |
| Chart support       | None                     | Canvas charts with tabs   |
| Config management   | None                     | Full config CRUD UI       |
| Toggle switches     | None                     | Custom toggle component   |
| Environment banner  | None                     | Full-width env indicator  |
| Logo style          | Icon + text              | Text only "PayGuard Admin"|
| Role switching      | Buyer/Seller toggle      | None                      |
| Sidebar sections    | 5 sections               | 3 sections (MAIN, USERS, SETTINGS) |
| Navigation views    | 7 views                  | 17 admin views            |
