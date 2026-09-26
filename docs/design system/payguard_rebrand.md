# PayGuard — Uniﬁed Brand Guidelines

> **Version:** 1.0
> **Covers:** Web User App, Admin Portal, Mobile App
> **Last updated:** July 29, 2026

---

## 1. Brand Essence

PayGuard is a ﬁntech escrow platform

> **Note:** The mobile app's gold accent (`#d4af37`) and the admin portal's gold
accent (`#F5A623`) are intentionally di
erent shades. The mobile uses a slightly richer, 
deeper gold optimized for OLED displays, while the admin uses a brighter gold for
maximum visibility on dashboard screens. 

PayGuard is a ﬁntech escrow platform that enables secure peer-to-peer transactions
with trust scoring, delivery tracking, and dispute resolution. The brand communicates:

- **Trust** — through deep navy blues and structured visual hierarchy
- **Security** — via gold accents (authority) and indigo accents (trust)
- **Premium** — through intentional spacing, restrained color, and Comfortaa
typography
- **Control** — with admin gold signaling oversight and monitoring

---

## 2. Logo Usage 

### 2.1 Primary Logo Mark

The PayGuard logo consists of the lettermark "PG" rendered in a rounded square:
- Dimensions: 32x32 (sidebar/web), 40x40 (login card), 80x80 (mobile proﬁle)
- Background: accent color (varies by app)
- Text: bold 800 weight, letter-spacing -0.02em
- Text color: white on indigo (web app), `#121212` on gold (admin), black on gold
(mobile)

### 2.2 Logo Placement

| Location    | Web App                  | Admin Portal             | Mobile                  |
|-------------|--------------------------|--------------------------|-------------------------|
| Top-left    | PG icon + "PayGuard"     | Text: "PayGuard Admin"   | None (nav header)       |
| Login page  | PG icon + "PayGuard"     | PG icon (no wordmark)    | App icon (native)       |
| Badge       | "v2" in accent-light     | None                     | None                    |

### 2.3 Clear Space

Minimum clear space around the logo: 8px on all sides. Logo should never be rotated,
recolored, or distorted.

---

## 3. Color

### 3.1 Primary Brand Colors
 
| Token      | Web App      | Admin Portal | Mobile        | Usage                    |
|------------|-------------|--------------|---------------|--------------------------|
| Background | `#080c18`   | `#080c18`    | `#000` / `#080c18` | Page background |
| Accent     | `#818cf8` Indigo | `#F5A623` Gold | `#d4af37` Gold | Primary interactive |
| Surface    | `#0f1525`   | `#0f1525`    | `#0f1525`     | Card backgrounds |

### 3.2 Accent by Platform

| Platform | Hex       | Role                        |
|----------|-----------|-----------------------------|
| Web App  | `#818cf8` | Indigo — ﬁntech trust         |
| Web Admin| `#F5A623` | Gold — authority & oversight   |
| Mobile   | `#d4af37` | Gold — complementary tone to admin `#F5A623` |

### 3.3 Shared Semantic Palette

These colors are identical across all three platforms:

| Token     | Hex       | Usage                              |
|-----------|-----------|------------------------------------|
| Success   | `#22c55e` | Released, Completed, Veriﬁed      |
| Warning   | `#f59e0b` | Pending, InProgress                |
| Danger    | `#f87171` | Cancelled, Rejected, Errors        |
| Info      | `#60a5fa` | Funded, Informational              |
| Purple    | `#a78bfa` | Delivered (web) / Escrow (mobile)  |
| Pink      | `#f472b6` | Special cases, disputes            |

### 3.4 Neutral Palette 

| Token       | Dark Theme  | Light Theme (Mobile only) |
|-------------|-------------|---------------------------|
| Text        | `#f0f4fc`   | `#0f172a`                |
| Text muted  | `#8899b4`   | `#475569`                |
| Text dim    | `#7a8ba8`   | `#6b7280`                |
| Border      | `#1e2a45`   | `#e2e8f0`                |
| Border light| `#2a3a5c`   | `#f1f5f9`                |

### 3.5 Color Usage Rules

1. **Never use pure white** (`#
`) as a background — surfaces should never be ﬂat 
white
2. **Never use pure black** (`#000000`) as text on dark theme — use `#f0f4fc`
3. **Semantic colors** should always use their 10% opacity variant for backgrounds
4. **Accent glow** never exceeds 18% opacity
5. **Text on accent** must maintain WCAG AA contrast — white on indigo, `#121212`
on gold

---

## 4. Typography

### 4.1 Primary Font

**Comfortaa** — Rounded geometric sans-serif, warm and approachable yet premium.

```css
/* Web */ 
font-family: 'Comfortaa', sans-serif;

/* Mobile (React Native) */
regular: 'Comfortaa-Regular'
medium:  'Comfortaa-Medium'
bold:    'Comfortaa-Bold'
```

### 4.2 Monospace Font

**JetBrains Mono** — for code, references, and ﬁnancial amounts.

```css
font-family: 'JetBrains Mono', 'SF Mono', 'Fira Code', monospace;
```

### 4.3 Type Scale

| Name     | Size  | Weight | Letter-spacing | Usage                         |
|----------|-------|--------|----------------|-------------------------------|
| Hero     | 28px  | 700    | -0.03em        | Dashboard greeting (mobile)   |
| H1       | 24px  | 700    | -0.02em        | Screen titles (mobile)        |
| H2       | 20px  | 700    | -0.02em        | Page/section headers (web)    |
| H3       | 18px  | 700    | -0.02em        | Modal titles                  |
| H4       | 16px  | 600    | normal         | Card titles, empty state      |
| Body     | 14px  | 400    | normal         | Default body text             |
| Small    | 13px  | 400-500| normal         | Table cells, descriptions     |
| Caption  | 12px  | 400    | normal         | Meta, subtitles (mobile)      | 
| Label    | 11px  | 600    | 0.4px          | Form labels (uppercase)       |
| Tiny     | 10px  | 600    | 0.5px          | Table headers (uppercase)     |
| Mini     | 9px   | 600-700| 0.8px          | Sidebar sections (uppercase)  |

### 4.4 Typography Rules

1. Uppercase text should use `letter-spacing` for readability
2. Negative `letter-spacing` only for heading weights (700+), never for body text
3. Monospace for: reference IDs, ﬁnancial amounts, conﬁguration keys, code
4. Line-height: 1.5 (web), 1.4-1.6 (mobile native)

---

## 5. Spacing System

### 5.1 Base Unit

The spacing unit is 4px, with common increments at 8, 12, 16, 20, 24, 32, 40, 48, 64.

### 5.2 Container Padding

| Screen size   | Horizontal | Vertical   |
|---------------|------------|------------|
| Web desktop   | 32px       | 28px       |
| Web tablet    | 20px       | 20px       |
| Web mobile    | 16px       | 16px       |
| Mobile native | 16px       | 16px       |
 
### 5.3 Grid Gutters

- Stats grid: 14px
- Form rows: 12px
- Card stacks: 16px
- Button groups: 6px
- Icon + text: 6-10px

---

## 6. Component Design Principles

### 6.1 Cards

- Background: surface color (level 2 in z-stack)
- Border: 1px solid border color
- Border radius: 12px (lg) or 16px (xl)
- Padding: 18-20px
- Hover: slightly brighter border + lighter background
- Never use box-shadow on cards — use border alone for depth

### 6.2 Buttons

- Minimum height: 32px (small), 40px (default), 48px (large)
- Border radius: 8px
- Weight: 600
- Active state: `scale(0.97)` — subtle press feedback
- Disabled: opacity 0.4 
- Icon gap: 6px

### 6.3 Forms

- Labels: uppercase, 11px, 0.4px letter-spacing
- Input backgrounds: one level deeper than surface
- Focus ring: 3px accent glow at 18% opacity
- Error state: danger border + 2px danger glow at 15% opacity

### 6.4 Badges (Status Indicators)

- Shape: pill (12px radius web, 9999px radius mobile)
- Font: 11px, weight 600
- Structure: colored dot + text
- Always use 10% opacity background variant with solid text

### 6.5 Modals

- Overlay: `rgba(0,0,0,0.7)` with `backdrop-ﬁlter: blur(6px)`
- Panel: surface background, 16px border radius, 24px padding
- Width: 560px max (web), 92vw on small screens
- Animation: fade in overlay + slide up panel

### 6.6 Timeline

- Vertical line on left side (2px, border color)
- Circle dots at each status transition (18px, positioned at -24px)
- Colors: green (completed), yellow (active + pulsing), gray (upcoming), red (error) 
- Expandable detail panels on click

---

## 7. Iconography

### 7.1 Style

- Line icons (outline style, no ﬁlls)
- `stroke-width: 2` (default), 1.5 (large/decorative)
- `stroke-linecap: round`
- `stroke-linejoin: round`
- `ﬁll: none`
- Viewbox: standard 24x24

### 7.2 Standard Icon Set

The following icons are shared across platforms (SVG-based on web, emoji or custom
images on mobile):

dashboard, transactions, wallet, disputes, notiﬁcations, settings, logout, kyc, search,
plus-circle, dollar-sign, refresh, eye, check-circle, x-circle, shield, ﬂag, lock, upload,
users, clock, alert-triangle, trending-up, trending-down

### 7.3 Sizing

| Context        | Size     |
|----------------|----------|
| Sidebar nav    | 18x18    | 
| Stat card icons| 16x16    |
| Empty state    | 40x40    |
| Quick actions  | 16x16    |
| Timeline dots  | 10x10    |

---

## 8. Shadows

All shadows use black as the color tint (never colored shadows):

| Elevation | Web                                        | Mobile (React Native)                |
|-----------|--------------------------------------------|---------------------------------------|
| sm        | `0 1px 2px rgba(0,0,0,0.35)`               | opacity 0.15, radius 8, elevation 2   |
| md        | `0 2px 8px rgba(0,0,0,0.40)`               | opacity 0.20, radius 24, elevation 4  |
| lg        | `0 8px 32px rgba(0,0,0,0.50)`              | opacity 0.30, radius 40, elevation 8  |
| xl        | `0 16px 48px rgba(0,0,0,0.60)`             | (not used on mobile)                  |

---

## 9. Motion Guidelines

### 9.1 Duration

| Interaction        | Duration | Easing     |
|--------------------|----------|------------|
| Hover transitions  | 0.15s    | ease       |
| Button press       | 0.1s     | ease       | 
| Modal overlay     | 0.15s    | ease       |
| Modal panel        | 0.2s     | ease       |
| Toast slide in     | 0.25s    | ease       |
| Timeline pulse     | 2s       | ease-in-out|
| Spinner rotation   | 0.6s     | linear     |

### 9.2 Principles

1. **Restraint** — No unnecessary motion. Every animation serves a purpose.
2. **Speed** — Interactions respond in under 200ms. Decorative animations are longer.
3. **Subtlety** — No bouncy or elastic curves. Use `ease` or `ease-in-out`.
4. **Progressive enhancement** — Animations never block functionality.

---

## 10. Layout & Grid

### 10.1 App Shell

All three apps share the same basic layout structure:
- **Sidebar** (240px, sticky) — navigation, branding, user info
- **Main content** — scrollable, max-width 1400px (web)
- **Mobile** switches to bottom tab navigation + stack screens

### 10.2 Z-Index Stack

| Layer       | Web z-index | Mobile elevation |
|-------------|-------------|------------------| 
| Page background | auto    | 0                |
| Cards       | auto        | 0                |
| Sidebar     | auto (sticky)| N/A             |
| Modals      | 100         | N/A              |
| Toasts      | 200         | N/A              |
| Lockdown banner | max   | elevation 10     |

---

## 11. Accessibility

### 11.1 Color Contrast

- Primary text on surface: passes WCAG AAA (>7:1 ratio)
- Muted text on surface: passes WCAG AA (>4.5:1 ratio)
- Accent-colored text on surface: minimum WCAG AA veriﬁed

### 11.2 Touch Targets (Mobile)

- Minimum touch target: 44x44 points (iOS HIG)
- PayGuard minimum: 48px for interactive elements

### 11.3 Focus Indicators

- Web: 3px accent glow ring on focused elements
- Mobile: OS-native focus handling

--- 

## 12. Platform-Speciﬁc Variations

### 12.1 Web User App

- Accent: Indigo `#818cf8`
- Role-adaptive theme (Buyer=blue, Seller=green)
- Dark mode only
- Desktop-ﬁrst with responsive sidebar

### 12.2 Admin Portal

- Accent: Gold `#F5A623`
- Dark mode only
- Environment banner (production/staging/development)
- Chart.js integration for analytics
- Conﬁg management UI

### 12.3 Mobile App

- Accent: Gold `#d4af37`
- Full light/dark theme support
- Pure black background (`#000`) for OLED
- Bottom tab navigation
- Native push notiﬁcations via SignalR

---
 
## 13. Writing Style

### 13.1 Voice

- Professional but approachable
- Clear and direct — no jargon
- Use active voice: "Complete your identity veriﬁcation" not "Identity veriﬁcation should
be completed"

### 13.2 Status Labels

| Internal Status   | Display Label     |
|-------------------|-------------------|
| AwaitingFunding   | Pending           |
| InProgress        | In Progress       |
| DispatchSubmitted | Dispatched        |
| Delivered         | Delivered         |
| Released          | Released          |
| Cancelled         | Cancelled         |
| UnderReview       | Under Review      |

### 13.3 Button Text

- Use verbs: "Create Escrow", "Release Funds", "Submit Dispatch"
- Use "Sign In" not "Login"
- Use "+ New" for creation actions
- Keep under 30 characters
 
---

## 14. File Organization

```
src/
  PayGuard.Web/wwwroot/
    app/
      app.css       — Web app design tokens + component styles
      app.js        — Web app core (icons, helpers, router)
    css/
      site.css      — Shared base styles (deprecated)
  PayGuard.AdminApi/wwwroot/admin/
    admin.css       — Admin design tokens + component styles
    admin.js        — Admin app core logic
  PayGuard.Mobile/src/
    theme/
      index.ts      — Design tokens (Colors, Spacing, Radius, etc.)
    components/     — Reusable React Native components
    screens/        — Screen-level components
    types/          — TypeScript interfaces
    hooks/          — Custom React hooks
    services/       — SignalR, API services
    utils/          — Utility functions
```

---
 
## 15. Design System Regeneration

If any app's design system is lost or corrupted, refer to:

| App      | Design System File                                | Source CSS/TS File        |
|----------|---------------------------------------------------|---------------------------|
| Web      | `design system/PAYGARD_DESIGN_SYSTEM_WEB.md`      | `app.css`                
|
| Admin    | `design system/PAYGARD_DESIGN_SYSTEM_ADMIN.md`    | `admin.css`              
|
| Mobile   | `design system/PAYGARD_DESIGN_SYSTEM_MOBILE.md`   |
`theme/index.ts`          |

Each ﬁle contains complete regeneration instructions and a checklist.

# PayGuard Admin Portal — Design System

> **Version:** 1.1
> **Source:** `src/PayGuard.AdminApi/wwwroot/admin/admin.css`, `admin.js`
> **Last synced:** July 29, 2026
> **Regenerate from this ﬁle if CSS is lost or corrupted.**

---

## 1. Design Philosophy

Admin dashboard with a distinct identity from the user app. Same deep dark ﬁntech
base, but di
erentiated by a **gold accent (#F5A623)** instead of indigo. The admin 
experience signals authority, monitoring, and control through its color choices and
denser information density. 

**Key principle:** Admin should feel powerful and trustworthy — gold communicates
premium oversight. Charts, conﬁg management, and data tables are ﬁrst-class citizens.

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

**Identical to web app** — shared foundation, di
erentiated by accent color only. 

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

**Di
erence from web app:** Selection color uses `var(--accent)` with `color: 
#121212` (dark text on gold) instead of white text.

---

## 3. Typography

Identical to web app — see web design system §3.

---

## 4. Component Patterns

### 4.1 App Shell

Same layout as web app (sidebar 240px + main content), with these di
erences: 
- Sidebar has a **refresh row** below logo (`sidebar-refresh-row`)
- Sidebar has **audit pulse indicator** (gold dot animation)
- Main content has `.main > .loading` with ﬂex: 1 for centering
- Environment banner at very top of sidebar
 
### 4.2 Sidebar Di
erences from Web 

- `.sidebar` uses `overﬂow: hidden` instead of `overﬂow-y: auto`
- Logo: text only "PayGuard Admin" (no icon square with letter)
- Additional `.sidebar-refresh-row` for manual data refresh
- `.sidebar-nav` preserves scroll position across re-renders via
`requestAnimationFrame`
- Nav items organized in labeled sections: MAIN, USERS, SETTINGS

### 4.3 Buttons

Same `.btn` base, with these admin-speciﬁc behaviors:

| Variant | Background | Text | Notes |
|---------|-----------|------|-------|
| Primary | `--accent` (#F5A623) | #121212 | Gold primary — dark text |
| Primary:hover | `--accent-hover` | — | Glow e
ect | 
| Primary:active | `--accent-active` | — | Reduced glow |
| Primary:disabled | #333 | #666 | Muted, no glow |
| Info | `--info-btn` (#3b82f6) | #
f | Blue glow on hover | 
| Purple | `--pink-btn` (#ec4899) | #
f | Pink glow on hover | 
| Outline | transparent + `--border` | text | Hover: `--bg-hover` |
| Ghost | transparent | muted | Hover: `--bg-hover`, `--text` |
| Success | #15803d | #
f | Green glow | 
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

**Clickable stat cards:** Use `[data-onclick]:hover { cursor: pointer; }` attribute
selector.

### 4.5 Redesigned Dashboard Stat Cards

```css
.dash-redesigned-card {
    display: ﬂex; ﬂex-direction: column;
    padding: 20px 16px; min-height: 140px; position: relative;
}
```

- Header row: icon (28x28) + label (10px) — both top-aligned
- Value: ﬂex: 1, centered both axes, **32px** font, 800 weight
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
- Canvas wrapper: `height: 280px`, canvas ﬁlls 100% width/height
- Chart type: line chart with `#F5A623` line, 0.08 opacity ﬁll, tension 0.3
- Axes: grid `rgba(255,255,255,0.04)`, tick labels `#8899b4` at 10px
- Responsive: 2 cols at <=1024px, 1 col at <=768px

### 4.7 Tables

Same base as web app, with these additions:
- `.cell-secondary`: 11px, `--text-dim`, for secondary row info
- Admin-speciﬁc dashboard table: `.admin-dash-txn-table` (preﬁx to avoid conﬂicts)

### 4.8 Modals

Same as web app, with these additions:
- `.modal .close-btn`: dedicated close button (x character), 20px, `--text-muted`,
hover becomes `--text` + `--bg-hover`
- `.modal-detail-grid`: 2-column grid, gap 12px 
- `.modal-detail-item label`: 11px, `--text-dim`
- `.modal-detail-item span`: 14px, font-weight 500
- `.modal-header`: ﬂex row, space-between, align-center, margin-bottom 16px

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
.switch input:checked + .slider::before { transform: translateX(20px); background: #
f; } 
```

**`switch-lg` variant:** width 52px, height 28px, 22px knob, translates 24px.

**`.toggle-switch` + `.toggle-slider` (legacy):** Same dimensions. Kept for backward
compatibility.

### 4.10 Conﬁg Service Grid

```css
.conﬁg-services-grid { 
    display: grid;
    grid-template-columns: repeat(auto-ﬁll, minmax(340px, 1fr));
    gap: 12px;
}
```

Each card: ﬂex row, icon + info (name + description) + action toggle. Hover: `--borderlight`,
`--bg-hover`.



###
4.11
Conﬁg
List
&
Search



-
Items:
ﬂex
row
between
key
(monospace),
value,
description,
action
buttons

-
Key:
11px
JetBrains
Mono,
gold
color,
max
220px,
truncated
with
ellipsis

-
Category
header:
10px
uppercase,
`--text-dim`,
gap
8px,
with
count
badge

-
Search:
icon
inside
input,
36px
left
padding,
`--accent-glow`
on
focus

-
No
results:
centered,
muted
text
with
icon

-
Row
hover:
`--bg-hover`



###
4.12
Badges



Same
badge
system
as
web
app:

-
`.badge-green`,
`.badge-yellow`,
`.badge-red`,
`.badge-blue`,
`.badge-gray`,

`.badge-purple`,
`.badge-pink`

-
`.badge-dot`:
6px
circle,
green/yellow/red/blue
variants



###
4.13
Detail
Sidebar



```css

.detail-sidebar
{
    display: grid; grid-template-columns: 1fr 1fr; gap: 12px;
    padding: 16px; background: var(--bg);
    border: 1px solid var(--border); border-radius: var(--radius);
}
```

### 4.14 Avatar Circles

```css
.avatar-circle { width: 36px; height: 36px; border-radius: 50%; font-weight: 700; fontsize:
13px;
display:
ﬂex;
align-items:
center;
justify-content:
center;
}

.blue


{
background:
var(--info-bg);



color:
var(--info);
}

.green

{
background:
var(--success-bg);
color:
var(--success);
}

.purple
{
background:
var(--purple-bg);

color:
var(--purple);
}

.red



{
background:
var(--danger-bg);

color:
var(--danger);
}

.gold


{
background:
var(--accent-light);
color:
var(--accent);
}

```



###
4.15
User
Row



```css

.user-row
{
display:
ﬂex;
align-items:
center;
gap:
10px;
}

.user-name
{
font-weight:
600;
font-size:
13px;
}

.user-email
{
font-size:
11px;
color:
var(--text-dim);
}

```



###
4.16
File
Link


```css
.ﬁle-link { color: var(--accent); font-size: 12px; max-width: 200px;
    display: inline-block; overﬂow: hidden; text-overﬂow: ellipsis;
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
    grid-template-columns: repeat(auto-ﬁll, minmax(200px, 1fr));
}
.payment-links-stats .stat-value {
    overﬂow: hidden; text-overﬂow: ellipsis; white-space: nowrap;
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

---

## 5. Admin-Speciﬁc Features

### 5.1 Environment Banner

```css
.env-banner { padding: 8px 12px; font-size: 11px; font-weight: 700;
    text-align: center; letter-spacing: 0.5px; text-transform: uppercase; }
.env-production  { background: linear-gradient(90deg, #7f1d1d, #991b1b, #7f1d1d);
color: #fecaca; border-bottom: 2px solid #ef4444; animation: envPulse 2s ease-in-out
inﬁnite; }
.env-staging     { background: linear-gradient(90deg, #713f12, #854d0e, #713f12); color:
#fef9c3; border-bottom: 2px solid #eab308; }
.env-development { background: linear-gradient(90deg, #064e3b, #065f46, #064e3b);
color: #a7f3d0; border-bottom: 2px solid #22c55e; }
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

---

## 6. Layout Patterns

| Pattern            | CSS                                                    |
|--------------------|--------------------------------------------------------|
| Stats grid         | `repeat(auto-ﬁll, minmax(220px, 1fr)); gap: 14px`     |
| Charts row         | `repeat(3, 1fr); gap: 16px`                            |
| Conﬁg grid        | `repeat(auto-ﬁll, minmax(340px, 1fr)); gap: 12px`     |
| Form rows          | `1fr 1fr; gap: 12px`                                   |
| Modal detail grid  | `1fr 1fr; gap: 12px`                                   |
| Payment links stats| `repeat(auto-ﬁll, minmax(200px, 1fr))`                | 
| Pagination         | `ﬂex-between`, border-top, 12px 16px padding          |

---

## 7. Animations

| Name         | Duration | Usage                        |
|--------------|----------|------------------------------|
| `spin`       | 0.6s     | Loading spinners             |
| `slideIn`    | 0.25s    | Toast notiﬁcations          |
| `fadeIn`     | 0.15s    | Modal overlay                |
| `slideUp`    | 0.2s     | Modal panel                  |
| `tl-pulse`   | 2s       | Active timeline dot          |
| `tl-fadeIn`  | 0.2s     | Timeline detail expand       |
| `auditPulse` | 1.5s     | Audit indicator notiﬁcation |
| `envPulse`   | 2s       | Production banner attention  |

---

## 8. Responsive Breakpoints

| Breakpoint | Changes                                                           |
|------------|-------------------------------------------------------------------|
| <=1024px   | `main` padding to 20px, charts to 2 cols, modal-detail-grid to 1 col |
| <=768px    | Sidebar hidden, stats to 2 cols, form-row to 1 col, chart-height to 200px,
pagination to column |
| <=480px    | Stats to 1 col, modal padding to 16px                              |
 
---

## 9. Utility Classes

```css
.text-muted { color: var(--text-muted); }
.text-dim   { color: var(--text-dim); }
.text-center { text-align: center; }
.ﬂex-row   { display: ﬂex; gap: 8px; ﬂex-wrap: wrap; align-items: center; }
.ﬂex-between { display: ﬂex; justify-content: space-between; align-items: center; }
.btn-xs     { font-size: 11px; padding: 2px 8px; border-radius: var(--radius-sm); }
.section-subtitle { font-size: 13px; color: var(--text-muted); margin-bottom: 16px; }
.stat-card--clickable { cursor: pointer; }
.stat-icon--lg svg { width: 20px; height: 20px; }
.form-label { font-size: 11px; color: var(--text-muted); display: block; margin-bottom:
4px; }
.form-label-compact { font-size: 12px; font-weight: 600; color: var(--text-muted); }
.btn-icon-muted { background: none; border: none; cursor: pointer; font-size: 12px;
color: var(--text-muted); }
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
10. Rebuild conﬁg grid, conﬁg list, conﬁg search with inline editing (4.10-4.11)
11. Rebuild badges, pagination, timeline, detail sidebar, avatar circles (4.12-4.18)
12. Rebuild payment links stats grid (4.19)
13. Rebuild environment banners (5.1)
14. Rebuild animations (section 7)
15. Rebuild responsive breakpoints (section 8)
16. Rebuild utility classes (section 9)
17. Rebuild JavaScript API helpers and admin functions (section 10)

---

## 12. Key Visual Di
erences from Web App 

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
| Conﬁg management   | None                     | Full conﬁg CRUD UI       |
| Toggle switches     | None                     | Custom toggle component   |
| Environment banner  | None                     | Full-width env indicator  |
| Logo style          | Icon + text              | Text only "PayGuard Admin"|
| Role switching      | Buyer/Seller toggle      | None                      | 
| Sidebar sections    | 5 sections               | 3 sections (MAIN, USERS, SETTINGS) |
| Navigation views    | 7 views                  | 17 admin views            |

# PayGuard Mobile App — Design System

> **Version:** 1.1
> **Source:** `src/PayGuard.Mobile/src/theme/index.ts`, components, screens
> **Last synced:** July 29, 2026
> **Regenerate from this ﬁle if theme is lost or corrupted.**

---

## 1. Design Philosophy

Mobile companion to the web app, sharing the same ﬁntech dark aesthetic adapted for
native iOS/Android. Deep navy backgrounds (`#080c18`), gold accent (complementary
to admin portal's gold), Comfortaa typography via custom fonts, and React Native's
SafeAreaView for edge-to-edge feel.

**Key di
erences from web:** Gold accent (`#d4af37`) matching the admin portal 
rather than the user web app's indigo. Full light/dark theme support. Touch-optimized
interaction targets (min 48px). 

---

## 2. Color Palette

### 2.1 Brand Colors
 
```typescript
primary:     '#080c18',   // Deep navy base
accent:      '#d4af37',   // Gold (distinct from admin's #F5A623 — slightly richer tone)
accentHover: '#e6c84a',   // Lighter gold for pressed states
accentLight: 'rgba(212, 175, 55, 0.10)',
```

### 2.2 Semantic / Status Colors

```typescript
success:   '#22c55e',   successLight: 'rgba(34, 197, 94, 0.10)'
warning:   '#f59e0b',   warningLight: 'rgba(245, 158, 11, 0.10)'
danger:    '#f87171',   dangerLight: 'rgba(248, 113, 113, 0.10)'
dangerBtn: '#ef4444'
info:      '#60a5fa',   infoLight: 'rgba(96, 165, 250, 0.10)'
infoBtn:   '#3b82f6'
pink:      '#f472b6',   pinkLight: 'rgba(244, 114, 182, 0.10)'
pinkBtn:   '#ec4899'
escrow:    '#7C3AED',   escrowLight: 'rgba(124, 58, 237, 0.10)'
```

### 2.3 Light Theme

```typescript
light: {
    bg: '#f8fafc', bgSecondary: '#f1f5f9', surface: '#
', 
    surfaceHover: '#f8fafc', border: '#e2e8f0', borderLight: '#f1f5f9',
    text: '#0f172a', textSecondary: '#475569', textMuted: '#6b7280', 
    textInverse: '#
', 
}
```

### 2.4 Dark Theme

```typescript
dark: {
    bg: '#080c18', bgSecondary: '#0f1525', surface: '#0f1525',
    surfaceHover: '#161e30', border: '#1e2a45', borderLight: '#2a3a5c',
    text: '#f0f4fc', textSecondary: '#8899b4', textMuted: '#7a8ba8',
    textInverse: '#080c18',
}
```

---

## 3. Spacing Scale

```typescript
xs:4, sm:8, md:12, lg:16, xl:20, '2xl':24, '3xl':32, '4xl':40, '5xl':48, '6xl':64
```

---

## 4. Border Radius

```typescript 
sm:6, md:8, lg:12, xl:16, modal:16, sheet:20, pill:9999
```

---

## 5. Typography

### 5.1 Font Families

```typescript
regular: 'Comfortaa-Regular'
medium:  'Comfortaa-Medium'
bold:    'Comfortaa-Bold'
mono:    'SF Mono, JetBrains Mono, Fira Code, monospace' (system fonts)
```

### 5.2 Font Size Scale

```typescript
xs:12, sm:13, md:14, lg:15, xl:16, '2xl':18, '3xl':20, '4xl':24, '5xl':28, '6xl':32, '7xl':40
```

---

## 6. Shadow Presets

```typescript
sm: { shadowColor: '#080c18', o
set: {0,2}, opacity:0.15, radius:8, elevation:2 } 
md: { shadowColor: '#080c18', o
set: {0,6}, opacity:0.20, radius:24, elevation:4 } 
lg: { shadowColor: '#080c18', o
set: {0,12}, opacity:0.30, radius:40, elevation:8 } 
```

---

## 7. Component Patterns

### 7.1 StatusBadge

File: `src/PayGuard.Mobile/src/components/StatusBadge.tsx`

```typescript
Props: { status: string; size?: 'sm' | 'md' }
```

| Status                          | Background      | Text Color      |
|---------------------------------|-----------------|-----------------|
| Pending, AwaitingFunding        | `warningLight`  | `warning`       |
| Funded, InProgress, RiderArrived| `accentLight`   | `accent` (gold) |
| InTransit, DispatchConﬁrmed    | `accentLight`   | `accent` (gold) |
| Delivered                       | `escrowLight`   | `escrow`        |
| Released, Completed, Veriﬁed   | `successLight`  | `success`       |
| Cancelled, Rejected, Dismissed, DeliveryLocked, DeliveryOverdue | `dangerLight` |
`danger` |
| Open, UnderReview               | `warningLight`  | `warning`       |
| Resolved                        | `successLight`  | `success`       |
| Default                         | `accentLight`   | `dark.textSecondary` | 

Pill shape (`Radius.pill`), font 12px (sm)/11px (xs), weight 700, letter-spacing 0.2.

**Delivery IVR code ﬂow (6+6):** dispatch mints one 12-digit code split 6+6. The seller's
hando
 call announces the ﬁrst 6 digits (seller enters → Dispatch); the buyer's **Rider 
Arrived** call announces the last 6 digits (buyer enters → Package Received). The app
only shows the half for the active leg (`sellerPin` / `buyerPin`); the full code is stored
hashed (`FullCodeHash`) and that hash is never sent to the device. Mock mode ﬁxes both
halves to `111111`. 

### 7.2 LoadingSpinner

File: `src/PayGuard.Mobile/src/components/LoadingSpinner.tsx`

```typescript
Props: { message?: string; size?: 'small' | 'large' }
```

Full-screen centered. ActivityIndicator in `Colors.accent` (gold). Optional message at
14px, `light.textSecondary`.

### 7.3 EmptyState

File: `src/PayGuard.Mobile/src/components/EmptyState.tsx`

```typescript
Props: { icon?: string; title: string; message?: string; actionLabel?: string; onAction?: ()
=> void }
```
 
Centered, full screen. Icon 48px at 0.5 opacity. Title 20px (3xl), weight 600. Action
button: gold bg, `Radius.lg`. 

### 7.4 SkeletonLoader

File: `src/PayGuard.Mobile/src/components/SkeletonLoader.tsx`

Title skeleton: 22px high, 70% width, `#0d1117` bg. Card skeleton: 120px high,
`Radius.xl`, inner lines at `#1c2333`.

### 7.5 ConnectivityBanner

File: `src/PayGuard.Mobile/src/components/ConnectivityBanner.tsx`

Two variants:

**ConnectivityBanner (auto):** Uses `useConnectivity` hook. Returns null when
online.

**O
lineBanner (manual):** Props `{ o
line: boolean; onRetry?: () => void }` 

Styling:
```
ﬂexDirection: 'row', alignItems: 'center'
backgroundColor: 'rgba(210,153,34,0.15)'     // Amber tint at 15%
borderBottomWidth: 1, borderBottomColor: 'rgba(210,153,34,0.3)'
paddingVertical: 8, paddingHorizontal: 16
Empty icon placeholder (14px font size, empty `<Text>` element — placeholder for
future icon) 
Text: ﬂex:1, 13px, colors.warning, fontWeight 500
Retry button: border 1px colors.warning, paddingHorizontal 12, borderRadius sm
```

### 7.6 LockdownBanner

File: `src/PayGuard.Mobile/src/components/LockdownBanner.tsx`

```typescript
Props: none (reads globalLockdownStatus from api/client)
```

**Behavior:**
- Positioned absolute, top:0, zIndex:9999, elevation:10
- Subscribes to `onLockdownChange` callback from API client
- Animated fade-in (300ms) when lockdown activates, fade-out (200ms) on dismiss
- Expandable on tap to show a
ected aspects list 
- Dismiss button (x) in top-right with 200ms fade-out

**Styling:**
```
backgroundColor: '#7C3AED'                    // Purple — signals urgency
borderBottomLeftRadius: 16, borderBottomRightRadius: 16
shadowColor: '#7C3AED', o
set: {0,4}, opacity: 0.3, radius: 8 
Title: 14px, fontWeight 700, color #FFFFFF
Subtitle: 12px, color rgba(255,255,255,0.85)
Icon container: 36x36, borderRadius 18, bg rgba(255,255,255,0.2)
Aspects list: borderTop 1px rgba(255,255,255,0.2), marginTop 8 
Dismiss button: 28x28, borderRadius 14, bg rgba(255,255,255,0.2)
Tap hint: 10px, color rgba(255,255,255,0.5), centered
```

### 7.7 DeadlineTimer

File: `src/PayGuard.Mobile/src/components/DeadlineTimer.tsx`

```typescript
Props: { deliveredAt: string|null; timelineDays?: number; createdAt: string|null; status:
string }
```

**Behavior:**
- Computes deadline based on status:
  - `Delivered` status: deliveredAt + 14 days (auto-release window)
  - Other statuses: createdAt + timelineDays
- Live countdown updating every 1 second
- Three urgency levels with distinct coloring:
  - `normal` (>=48h): `light.textSecondary` text, `#0f1525` bg, `#1e2a45` border
  - `warning` (2-48h): `colors.warning` text, amber 10% bg, amber 25% border
  - `critical` (<2h): `colors.danger` text, red 10% bg, red 25% border
- Expired state: shows "Pending" badge and message instead of timer
- TimeBlock: 56px min width, centered, `rgba(0,0,0,0.3)` bg, 1px border, 24px bold
tabular-nums

**Styling:**
```
Container: borderWidth 1, borderRadius xl, padding lg, marginBottom lg 
Label: 10px, weight 700, letterSpacing 1.5, uppercase
Timer row: ﬂexDirection row, alignItems center, justifyContent center, gap xs
Time values: 24px, fontWeight 800, fontVariant tabular-nums
Time units: 9px, uppercase, textMuted
Separator: 24px, fontWeight 700
Hint: 11px, textMuted, centered
```

### 7.8 Dashboard Screen

File: `src/PayGuard.Mobile/src/screens/home/DashboardScreen.tsx`

**Layout (top-to-bottom):**
```
[KYC Banner]                  — amber warning if kycStatus not submitted
[Greeting]                    — "Welcome back" + Firstname (28px)
[Trust Proﬁle Badge]         — stacked circles + tier info
[+New Escrow] [Create Link]   — gold primary + outlined secondary
[Overview]                    — 4 stat cards in 2x2 grid
[Money in Escrow][Active]
[Pending]     [Completed]
[Recent Escrows]              — list of transaction cards
```

**Transaction card:** `#161b22` bg, `#30363d` border, `Radius.xl`, 16px padding,
reference + badge header row, amount (18px), description, date + timeline.

### 7.9 Transactions Screen 

File: `src/PayGuard.Mobile/src/screens/transactions/TransactionsScreen.tsx`

**Layout:** Back button, title + [+New] button, search bar, horizontal ﬁlter tabs,
transaction list.

Filter tabs: All, Pending, Funded, InProgress, Delivered, Released, Cancelled

Tab styling: pill shape (`Radius.pill`), 1.5px `#30363d` border, gold active bg with white
text.

---

## 8. Screen Navigation Structure

```
RootNavigator
  AuthStack
    - Login
    - Register
    - NotFound
  MainTabs
    - Home (Dashboard)
    - Transactions (List > Detail > Create)
    - Wallet
    - Disputes (List > Detail)
    - More (Contracts, PaymentLinks, Kyc, Notiﬁcations, Settings, Proﬁle, TrustScore,
About)
``` 

---

## 9. TypeScript Types

All types deﬁned in `src/PayGuard.Mobile/src/types/index.ts`:

| Type | Purpose |
|------|---------|
| `UserInfo` | Authenticated user data |
| `LoginResponse` | JWT + user proﬁle from login |
| `RegisterStep1Request` through `RegisterStep4SetupCredentials` | Registration ﬂow
|
| `TransactionResult` | Transaction list item |
| `TransactionDetail` | Full transaction with events |
| `TransactionEvent` | Status change event in timeline |
| `CreateTransactionRequest` | New escrow creation |
| `DisputeResult` | Dispute with evidence + messages |
| `NotiﬁcationResult` | Notiﬁcation record |
| `PaymentLinkResult` | Payment link data |
| `WalletResult` | Wallet with balance info |
| `KycDocument` | KYC document record |
| `DeliveryRecordDetailResult` | Delivery/dispatch tracking |
| `TrustScoreBadgeResponse` | Badge-level trust score |
| `TrustScoreSelfViewResponse` | Full trust score breakdown |
| `TrustScoreFactor`, `TrustScoreChange` | Trust score details |
| `SubmitDispatchRequest` | Delivery dispatch submission |
| `PaymentReceiptResult` | Payment receipt data | 

---

## 10. Theme Context

File: `src/PayGuard.Mobile/src/context/ThemeContext.tsx`

```typescript
Context: { colors: typeof Colors.dark, isDark: boolean }
```

Default: dark theme. Toggle available. Colors returned are either `Colors.dark` or
`Colors.light`.

---

## 11. API Client

File: `src/PayGuard.Mobile/src/api/client.ts`

Conﬁgurable base URL, JWT token from auth context as Bearer header, RESTful
endpoints.

**Modules:**
- `src/PayGuard.Mobile/src/api/auth.ts` — Authentication endpoints
- `src/PayGuard.Mobile/src/api/escrow.ts` — Transaction CRUD
- `src/PayGuard.Mobile/src/api/dispute.ts` — Dispute management
- `src/PayGuard.Mobile/src/api/kyc.ts` — KYC operations
- `src/PayGuard.Mobile/src/api/notiﬁcation.ts` — Notiﬁcation management 
- `src/PayGuard.Mobile/src/api/paymentLink.ts` — Payment links
- `src/PayGuard.Mobile/src/api/trustScore.ts` — Trust score queries

---

## 12. Hooks

### 12.1 useConnectivity

File: `src/PayGuard.Mobile/src/hooks/useConnectivity.ts`

```typescript
function useConnectivity(): boolean
```

Uses `@react-native-community/netinfo` to monitor network state in real-time.
Returns `true` when online. Used by `ConnectivityBanner`.

### 12.2 useToast

File: `src/PayGuard.Mobile/src/hooks/useToast.ts`

Re-exports `useToast` from `src/PayGuard.Mobile/src/context/ToastContext.tsx`.
Provides app-wide toast notiﬁcation functionality.

---

## 13. Utilities
 
### 13.1 parseDescription

File: `src/PayGuard.Mobile/src/utils/transaction.ts`

```typescript
interface ParsedDescription {
    category: string | null;
    text: string;
}
function parseDescription(desc: string | null | undeﬁned): ParsedDescription
```

Extracts `[Category]` preﬁx from transaction descriptions. Format: `"[Electronics]
Used iPhone 14"` returns `{ category: "Electronics", text: "Used iPhone 14" }`.

### 13.2 network

File: `src/PayGuard.Mobile/src/utils/network.ts`

Provides `getDefaultBaseUrl()` used by the API client and SignalR service. Conﬁgures
the server base URL for mobile connections.

### 13.3 storage

File: `src/PayGuard.Mobile/src/utils/storage.ts`

SecureStorage wrapper for persisting tokens and API base URL. Used by SignalR
service.
 
---

## 14. SignalR Service

File: `src/PayGuard.Mobile/src/services/signalrService.ts`

Singleton class `SignalRServiceClass` exported as `signalrService`.

**Channel:**
- Transaction Hub (`/hubs/transaction`) — `TransactionStatusChanged` events,
`ForceDisconnect` events
- Notiﬁcation Hub (`/hubs/notiﬁcation`) — `NotiﬁcationReceived` events

**Callbacks:**
- `onTransactionStatusChanged: (transactionId, newStatus) => void`
- `onNotiﬁcationReceived: () => void`
- `onForceDisconnect: (message) => void`
- `onTransactionConnected / onTransactionDisconnected`
- `onNotiﬁcationConnected / onNotiﬁcationDisconnected`

**Methods:**
- `init()` — Loads stored base URL
- `startTransactionConnection()` — Connects to transaction hub
- `joinTransactionGroup(transactionId)` — Subscribe to speciﬁc txn updates
- `leaveTransactionGroup(transactionId)` — Unsubscribe
- `startNotiﬁcationConnection(accessToken, userId)` — Connects to notiﬁcation hub
with auth
- `dispose()` — Clean up all connections
 
**Reconnect:** Automatic with backo
 [0, 2000, 5000, 10000, 30000] ms. Fallback to 
5s timer.

---

## 15. Key Visual Identity Markers

- Pure black background (`#000`) on mobile vs `#080c18` on web — OLED
optimization
- Gold accent (`#d4af37`) — complementing admin portal's `#F5A623`, distinctly
di
erent from web user app's indigo 
- Card surfaces: `#0d1117` or `#161b22` (transaction cards)
- Borders: `#30363d` (distinct from web's `#1e2a45`)
- Comfortaa font family (custom fonts required)
- Pill-shaped badges
- 48px minimum touch targets
- Full light/dark theme support (web is dark-only)

---

## 16. Regeneration Checklist

1. Rebuild `Colors` object with brand, status, light, dark (section 2)
2. Rebuild `Spacing` scale (section 3)
3. Rebuild `Radius` values (section 4)
4. Rebuild `FontFamily` and `FontSize` (section 5)
5. Rebuild `Shadow` presets (section 6)
6. Rebuild `StatusBadge` component (7.1)
7. Rebuild `LoadingSpinner` component (7.2) 
8. Rebuild `EmptyState` component (7.3)
9. Rebuild `SkeletonLoader` component (7.4)
10. Rebuild `ConnectivityBanner` + `O
lineBanner` components (7.5) 
11. Rebuild `LockdownBanner` component with animated fade (7.6)
12. Rebuild `DeadlineTimer` component with live countdown and urgency (7.7)
13. Rebuild `DashboardScreen` (7.8)
14. Rebuild `TransactionsScreen` (7.9)
15. Rebuild navigation structure (section 8)
16. Rebuild TypeScript types (section 9)
17. Rebuild theme context (section 10)
18. Rebuild API client modules (section 11)
19. Rebuild hooks: `useConnectivity`, `useToast` (section 12)
20. Rebuild utilities: `parseDescription`, `network`, `storage` (section 13)
21. Rebuild `signalrService` with connect, subscribe, reconnect, cleanup (section 14)

---

## 17. Dark/Light Theme Equivalence

| Role          | Dark          | Light         |
|---------------|---------------|---------------|
| Background    | `#080c18`     | `#f8fafc`     |
| Card surface  | `#0f1525`     | `#
`     | 
| Primary text  | `#f0f4fc`     | `#0f172a`     |
| Secondary text| `#8899b4`     | `#475569`     |
| Muted text    | `#7a8ba8`     | `#6b7280`     |
| Border        | `#1e2a45`     | `#e2e8f0`     |
| Light border  | `#2a3a5c`     | `#f1f5f9`     | 
| Inverse text  | `#080c18`     | `#
`     | 
| Accent (gold) | `#d4af37`     | `#d4af37`     |

Semantic colors remain unchanged between themes.

# PayGuard Web App — Design System

> **Version:** 1.0  
> **Source:** `src/PayGuard.Web/wwwroot/app/app.css`  
> **Last synced:** July 29, 2026  
> **Regenerate from this ﬁle if CSS is lost or corrupted.**

---

## 1. Design Philosophy

Dark ﬁntech escrow platform. Deep navy backgrounds, indigo accent (role-adaptive),
Comfortaa typography, restrained motion, premium feel. Never ﬂat — intentional depth
through layered backgrounds, tinted shadows, and subtle borders.

**Key principle:** Every surface sits on a deﬁned z-layer. No pure blacks, no harsh
contrasts.

---

## 2. Design Tokens (CSS Custom Properties)

### 2.1 Background Layers
 
```css
--bg:            #080c18;   /* Page background — deepest layer */
--bg-surface:    #0f1525;   /* Cards, modals, elevated panels */
--bg-elevated:   #161e30;   /* Hover state / raised surfaces */
--bg-hover:      #1a2338;   /* Row/button hover */
--bg-input:      #0a0f1e;   /* Form input backgrounds */
--bg-sidebar:    #060a14;   /* Navigation sidebar */
--bg-card:       #0f1525;   /* Card background (same as surface) */
--bg-card-hover: #161e30;   /* Card hover state */
```

**Layer stacking order:** `bg` → `bg-input` → `bg-surface` / `bg-card` → `bgelevated`
/
`bg-card-hover`
→
`bg-hover`



###
2.2
Borders



```css

--border:






#1e2a45;


/*
Default
border
—
visible
but
subtle
*/

--border-light:
#2a3a5c;


/*
Hover/focus
border
—
slightly
brighter
*/

```



Borders
are
always
1px
solid.
Never
use
pure
white
or
pure
black
borders.



###
2.3
Text
Colors



```css

--text:







#f0f4fc;


/*
Primary
text
—
high
contrast
on
dark
*/

--text-muted:

#8899b4;


/*
Secondary
text,
meta
info
*/
--text-dim:    #7a8ba8;   /* Lowest emphasis — placeholders, labels */
```

Text hierarchy: `--text` (headings/body) > `--text-muted` (descriptions) > `--text-dim`
(labels/captions)

### 2.4 Accent (Brand) — Indigo

```css
--accent:       #818cf8;   /* Primary brand color */
--accent-hover: #6d7df4;   /* Hover state */
--accent-light: rgba(129, 140, 248, 0.10);  /* 10% tint backgrounds */
--accent-glow:  rgba(129, 140, 248, 0.18);  /* Focus ring glow */
```

### 2.5 Role-Adaptive Theme Tokens

The app supports Buyer / Seller role switching, which overrides these `--theme-*` vars:

**Default (neutral):**
```css
--theme-primary:     #6366f1;
--theme-accent:      #6366f1;
--theme-accent-dark: #5b5fd7;
--theme-accent-light: rgba(99, 102, 241, 0.10);
--theme-glow:        rgba(99, 102, 241, 0.18);
```
 
**Buyer mode (`.theme-buyer`):**
```css
--theme-primary:     #3b82f6;   /* Blue */
--theme-accent:      #3b82f6;
--theme-accent-dark: #2563eb;
--theme-accent-light: rgba(59, 130, 246, 0.10);
--theme-glow:        rgba(59, 130, 246, 0.18);
```

**Seller mode (`.theme-seller`):**
```css
--theme-primary:     #10b981;   /* Green */
--theme-accent:      #10b981;
--theme-accent-dark: #047857;
--theme-accent-light: rgba(16, 185, 129, 0.10);
--theme-glow:        rgba(16, 185, 129, 0.18);
```

### 2.6 Semantic Colors

| Token         | Hex       | Background (10% opacity) | Usage                   |
|---------------|-----------|--------------------------|-------------------------|
| `--success`   | `#22c55e` | `--success-bg`           | Released, Completed     |
| `--warning`   | `#f59e0b` | `--warning-bg`           | InProgress, Pending     |
| `--danger`    | `#f87171` | `--danger-bg`            | Cancelled, Rejected     |
| `--info`      | `#60a5fa` | `--info-bg`              | Funded, Informational   |
| `--purple`    | `#a78bfa` | `--purple-bg`            | Delivered               |
| `--pink`      | `#f472b6` | `--pink-bg`              | Disputed, Special cases | 

Each semantic color has a `*-btn` variant for button ﬁlls:
- `--danger-btn: #ef4444`
- `--info-btn: #3b82f6`
- `--pink-btn: #ec4899`

### 2.7 Radius Scale

```css
--radius-sm: 6px;    /* Small buttons, badges */
--radius:    8px;    /* Default — inputs, buttons, cards */
--radius-lg: 12px;   /* Cards, modals, containers */
--radius-xl: 16px;   /* Modals, login card, top-level containers */
```

### 2.8 Shadows

```css
--shadow-sm: 0 1px 2px rgba(0,0,0,0.35);    /* Subtle surface */
--shadow:    0 2px 8px rgba(0,0,0,0.40);     /* Default elevation */
--shadow-lg: 0 8px 32px rgba(0,0,0,0.50);    /* Modals, dropdowns */
--shadow-xl: 0 16px 48px rgba(0,0,0,0.60);   /* Login card, top modal */
```

All shadows are tinted black, never colored. Opacity increases with elevation.

### 2.9 Motion
 
```css
--transition: 0.15s ease;   /* Default transition for all interactive elements */
```

---

## 3. Typography

### 3.1 Font Stack

```css
font-family: 'Comfortaa', sans-serif;
```

Comfortaa is the primary font. System fonts as fallback.

**Monospace:**
```css
font-family: 'JetBrains Mono', 'SF Mono', 'Fira Code', monospace;
```

### 3.2 Type Scale

| Context    | Size  | Weight | Letter-spacing | Usage                              |
|------------|-------|--------|----------------|------------------------------------|
| H1         | 20px  | 700    | -0.02em        | Page titles, section headers       |
| H2         | 18px  | 700    | -0.02em        | Modal titles                       |
| H3         | 16px  | 600    | normal         | Card titles, empty state headings  | 
| Body       | 14px  | 400    | normal         | Default body text                  |
| Body small | 13px  | 400-500| normal         | Table cells, descriptions          |
| Caption    | 12px  | 400    | normal         | Meta text, subtitles               |
| Label      | 11px  | 600    | 0.4px          | Form labels (uppercase)            |
| Tiny       | 10px  | 600    | 0.5px          | Table headers (uppercase), badges  |
| Mini       | 9px   | 600-700| 0.8px          | Sidebar sections (uppercase)       |

### 3.3 Text Rendering

```css
-webkit-font-smoothing: antialiased;
-moz-osx-font-smoothing: grayscale;
```

Selection color: `--accent` background, white text.

---

## 4. Spacing System

Use increments of 2-4px. No strict 8px grid — spacing is intentional and contextdependent.



|
Context









|
Padding














|
Gap









|

|------------------|-----------------------|--------------|

|
Page
main
area


|
28px
32px












|
—











|

|
Cards











|
20px

















|
—











|

|
Form
groups





|
margin-bottom:
16px


|
—











|
| Stats grid       | —                     | 14px (gap)   |
| Sidebar nav      | 4px 8px / padding 8px 10px | 1px (gap) |
| Buttons          | 9px 18px              | 6px (icon gap)|
| Form inputs      | 9px 12px              | —            |

---

## 5. Component Patterns

### 5.1 App Shell

```
┌─────────────────────────────────────┐
│  Sidebar (240px, sticky) │ Main     │
│  ┌──────────────────────┐ │ Content  │
│  │ Logo + Badge         │ │ 28px 32px│
│  ├──────────────────────┤ │ padding  │
│  │ User avatar + info   │ │          │
│  ├──────────────────────┤ │ max-width│
│  │ Nav sections         │ │ 1400px   │
│  │   - Sidebar links    │ │          │
│  │   - Active indicator │ │          │
│  ├──────────────────────┤ │          │
│  │ Footer (logout)      │ │          │
│  └──────────────────────┘ │          │
└─────────────────────────────────────┘
```
 
### 5.2 Sidebar

- Width: 240px
- Background: `--bg-sidebar` (#060a14)
- Border-right: 1px `--border`
- Sticky, full viewport height
- Logo: 32×32 accent square with letter, plus text + badge
- Nav links: 13px, `--text-muted`, 8px 10px padding, `--radius` rounded
- Active state: `--accent-light` background, `--accent` color, font-weight 600
- Badge count: `--danger` background, white text, pill shape
- Section labels: 9px uppercase, `--text-dim`, 0.8px letter-spacing

### 5.3 Buttons

Base class: `.btn`

| Variant       | Background                  | Text  | Hover e
ect                        | 
|---------------|-----------------------------|-------|-------------------------------------|
| Primary       | `--theme-accent-dark`       | #
f  | `--theme-accent` + glow            | 
| Danger        | `--danger-btn` (#ef4444)    | #
f  | Red glow                            | 
| Success       | #15803d                     | #
f  | Green glow                          | 
| Warning       | `--warning` (#f59e0b)       | #000  | —                                   |
| Info          | `--info-btn` (#3b82f6)      | #
f  | Blue glow                           | 
| Outline       | transparent + border        | text  | `--bg-hover`, brighter border       |
| Ghost         | transparent                 | muted | `--bg-hover`, `--text`             |
| Purple        | `--purple` (#a78bfa)        | #
f  | Purple glow                         | 

Sizes: `.btn-sm` (5px 10px, 11px), `.btn-lg` (12px 24px, 15px), `.btn-full` (width 100%) 

Active state: `transform: scale(0.97)`  
Disabled state: `opacity: 0.4`, no pointer events

### 5.4 Cards

```css
.card {
    background: var(--bg-card);    /* #0f1525 */
    border: 1px solid var(--border); /* #1e2a45 */
    border-radius: var(--radius-lg); /* 12px */
    padding: 20px;
    margin-bottom: 16px;
}
```

### 5.5 Stat Cards

```css
.stat-card {
    display: ﬂex;
    ﬂex-direction: column;
    text-align: center;
    background: var(--bg-card);
    border: 1px solid var(--border);
    border-radius: var(--radius-lg);
    padding: 18px;
    transition: border-color, background; 
}
```

Hover: `--border-light`, `--bg-card-hover`

**Redesigned variant (`.dash-redesigned-card`):**
- Icon + label in a header row (ﬂex row, top-aligned)
- Value centered and vertically middle in the card (ﬂex: 1, ﬂex-centering)
- Subtitle at bottom-center
- min-height: 140px

**Stat icon colors:**
```css
.blue   → bg: var(--info-bg),    stroke: var(--info)
.green  → bg: var(--success-bg), stroke: var(--success)
.yellow → bg: var(--warning-bg), stroke: var(--warning)
.red    → bg: var(--danger-bg),  stroke: var(--danger)
.purple → bg: var(--purple-bg),  stroke: var(--purple)
```

### 5.6 Badges (Status)

```css
.badge {
    display: inline-ﬂex;
    align-items: center;
    gap: 4px;
    padding: 2px 8px; 
    border-radius: 12px;     /* Pill shape */
    font-size: 11px;
    font-weight: 600;
    white-space: nowrap;
}
```

| Class          | Background          | Text Color      |
|----------------|---------------------|-----------------|
| `.badge-green` | `--success-bg`      | `--success`     |
| `.badge-yellow`| `--warning-bg`      | `--warning`     |
| `.badge-red`   | `--danger-bg`       | `--danger-text` |
| `.badge-blue`  | `--info-bg`         | `--info-text`   |
| `.badge-gray`  | rgba(148,163,184,0.10)| `--text-muted` |
| `.badge-purple`| `--purple-bg`       | `--purple`      |
| `.badge-pink`  | `--pink-bg`         | `--pink`        |

Status → Badge mapping:
- Pending/AwaitingFunding → yellow
- Funded/InProgress → blue (buyer) / green (seller)
- Delivery sub-states →
DispatchPinIssued/DispatchCallInProgress/RiderArrived/DeliveryCallInProgress →
yellow; InTransit/DispatchConﬁrmed → green
- Delivered → purple
- Released/Completed → green
- Cancelled/Rejected → red
- Delivery lock/overdue → red (DispatchLocked/DeliveryLocked/DeliveryOverdue)
- Dispatched → blue
 
#### Delivery IVR code ﬂow (6+6 split)

Every physical-delivery escrow mints a single random **12-digit code** split 6+6 —
each party only ever sees their own half:

- **Seller hando
 (dispatch leg):** after the delivery form is completed, the app places 
an outbound call to the dispatch (rider/bus) announcing the **ﬁrst 6 digits**. The seller
enters that code in the app → veriﬁed → the **Dispatch** action completes dispatch and
the item moves to InTransit. 
- **Buyer arrival (delivery leg):** when the dispatch arrives, the buyer taps **Rider
Arrived**, placing an outbound call that announces the **last 6 digits**. The buyer
enters that code in the app → veriﬁed → **Package Received** completes delivery and
releases funds. 

The UI only reveals the half for the active leg (`sellerPin` at DispatchPinIssued,
`buyerPin` at RiderArrived); the full code is stored solely as a SHA-256 hash
(`FullCodeHash`), which is never returned by any client-facing API. With the Mock IVR
gateway both halves are the ﬁxed code `111111`
so the whole ﬂow is exercisable end-to-end in dev.

### 5.7 Forms

- Labels: 11px, uppercase, 0.4px letter-spacing, `--text-muted`
- Inputs: `--bg-input`, `--border`, `--radius`, 13px text
- Focus: border → `--theme-accent`, 3px `--theme-glow` ring
- Error state: `--danger` border + 2px red glow ring
- `.ﬁeld-error`: 11px danger text, hidden by default, `.visible` to show

**Select dropdown:** Custom chevron via `::after` pseudo-element (CSS triangle).
Select has `appearance: none`, padding-right 30px for chevron space.

**Password strength meter:** Dot indicators (8px circles) with green (met) / red (unmet)
coloring and matching glow. 

### 5.8 Tables

```css
.table-container {
    border: 1px solid var(--border);
    border-radius: var(--radius-lg);
    overﬂow-x: auto;
    background: var(--bg-card);
}
```

- Header row: `--bg` background, 10px uppercase labels
- Cells: 10px 12px padding, `--border` bottom borders
- Hover: `--bg-hover` on row
- Monospace cells: `.cell-mono` — JetBrains Mono, 12px

### 5.9 Modals

- Overlay: ﬁxed, `rgba(0,0,0,0.7)`, `backdrop-ﬁlter: blur(6px)`
- Modal panel: `--bg-surface`, `--border`, `--radius-xl`, `--shadow-xl`
- Width: 560px, max-width: 92vw, max-height: 85vh
- Animation: `fadeIn` 0.15s (overlay), `slideUp` 0.2s (panel)
- Sections: section title (10px uppercase, centered, `--border` bottom divider)
- Actions: ﬂex-end, `--border` top divider

### 5.10 Timeline Chain (Transaction Status)
 
- Outer: padding-left 32px, vertical line via `::before` (2px `--border`)
- Dots: 18px circle, positioned at -24px left
  - Green (completed): `--success` bg + 3px green glow ring
  - Yellow (active): `--warning` bg, pulsing glow animation (2s)
  - Gray (upcoming): `--bg-card` bg, `--border` ring
  - Red (cancelled/error): `--danger` bg + red glow ring
- Connecting lines: 2px wide, green for completed items, gradient for active
- Detail panel: toggleable, `--bg` background, `tl-fadeIn` animation
- Hover on dots: `scale(1.2)`, enhanced glow

### 5.11 Pagination

- Flex row between page info and buttons
- Buttons: `--bg-card`, `--border`, `--radius-sm`, 11px
- Active page: `--theme-accent-dark` bg, white text
- Disabled: opacity 0.3

### 5.12 Empty State

- Centered, 48px padding
- Icon: 48×48, 0.4 opacity, SVG stroke
- Title: 16px, `--text`
- Description: 13px, `--text-muted`, max-width 360px

### 5.13 Toasts

- Fixed top-right, z-index 200
- `slideIn` animation (0.25s) 
- Variants: success (green), error (red), info (blue), warning (amber)
- Font-weight: 500, `--shadow-lg`

### 5.14 Quick Actions

- Flex wrap, gap 8px
- Each: ﬂex: 1, min-width 160px, `--bg-card`, `--radius-lg`
- Hover: `--theme-accent-light` bg, accent border, translateY(-2px)
- Active: translateY(0)

### 5.15 Alerts

- Centered text, ﬂex alignment
- Background: 10% opacity semantic colors + matching border (20% opacity)
- Variants: info, success, warning, danger

### 5.16 Party Proﬁle Card (Transaction Detail)

```
┌──────────────────────────────┐
│    [Avatar]  [Trust Ring]    │
│         Buyer Name           │
│        +234 XXX XXXX         │
│       Trust Score: XX        │
└──────────────────────────────┘
```

- Display: ﬂex column, centered 
- Background: `--bg-card`, border: 1px `--border`, `--radius-lg`
- Avatar circle: 52×52, `--theme-accent-light` bg, `--theme-accent` text, 18px font,
weight 700, `--border-light` border
- Trust ring: 50×50, SVG progress circle with centered score value (12px, weight 700)
- Name: 15px, weight 600, letter-spacing -0.01em
- Phone: 12px, `--text-muted`
- Trust label: 9px, uppercase, 0.5px letter-spacing
- Content badge row: ﬂex row, gap 18px

### 5.17 Role Switch Button

```css
.switch-role-btn {
    display: inline-ﬂex; align-items: center; gap: 5px;
    padding: 3px 10px; border-radius: 20px;
    font-size: 10px; font-weight: 600; cursor: pointer;
    border: none; transition: opacity var(--transition);
}
.switch-role-btn.buyer  { background: var(--info-bg); color: var(--info); }
.switch-role-btn.seller { background: var(--success-bg); color: var(--success); }
```

Placed in the sidebar user section. Shows current role and toggles on click.

### 5.18 Payment Link Preview

```
┌──────────────────────────────────────┐ 
│ [img][img]  │ Title                  │
│              │ Description text       │
│              │ Meta: Category · Qty   │
│              │ Price: NGN 50,000.00   │
└──────────────────────────────────────┘
```

- Container: `--bg`, `--border`, `--radius-lg`, ﬂex row, gap 16px
- Images: 64×64, `--radius`, object-ﬁt cover
- Info block: ﬂex 1
- Title: 15px, weight 600
- Description: 12px, `--text-muted`
- Price: 18px, weight 700, `--theme-accent`

### 5.19 Verify Link Area (Buyer Veriﬁcation)

- Container: `--bg`, `--border`, `--radius-lg`, centered text, margin-bottom 20px
- Input: max-width 400px, centered via auto margin
- Hint: 11px, `--text-dim`, margin-top 8px

### 5.20 Proﬁle Page

- max-width: 600px, auto horizontal margin
- Proﬁle header: centered, 32px padding
- Avatar: 80×80 circle, `--theme-accent-light` bg, `--theme-accent` text, 28px font
- Sections: `margin-bottom: 20px`

### 5.21 Registration Step Header 

```css
.reg-step-header h3 {
    font-size: 18px; font-weight: 700;
    letter-spacing: -0.02em; margin: 0 0 4px;
}
.reg-step-header p {
    color: var(--text-muted); font-size: 12px;
    margin: 0 0 16px;
}
```

### 5.22 KYC Score Card

- Container: `--bg`, `--border`, `--radius`, padding 16px
- Items: ﬂex column, gap 6px
- Each item: ﬂex row, 13px, transition background
- Done items: `--success-bg`, `--success` text, checkmark in `--success` ﬁlled circle
- Pending items: `--bg-card`, `--text-muted`, circle with `--bg` ﬁll + `--text-dim`
border
- Points: 12px, weight 600, 0.8 opacity

### 5.23 Image Upload Area

- Dashed border: 2px `--border`, `--radius-lg`, padding 20px
- Hover: accent border + `--theme-accent-light` bg
- Has images state: solid `--success` border
- Preview grid: `repeat(auto-ﬁll, minmax(80px, 1fr))`, gap 8px 
- Each preview: 80×80, `--radius`, `--border`, relative position with remove button (red
18px circle) 

---

## 6. Login Page

- Full viewport centered
- Background gradient: radial ellipse at top center (accent at 6% opacity → transparent)
- Card: `--bg-surface`, `--border`, `--radius-xl`, 420px wide, `--shadow-xl`
- Logo icon: 40px, rounded, accent background
- Login tabs: `--border` bottom, active tab has accent-colored 2px bottom border

---

## 7. Layout Patterns

### 7.1 Stats Grid

```css
display: grid;
grid-template-columns: repeat(auto-ﬁll, minmax(220px, 1fr));
gap: 14px;
```

### 7.2 Form Grids

| Class          | Columns       | Gap   | 
|----------------|---------------|-------|
| `.form-row`    | 1fr 1fr       | 12px  |
| `.form-row-3`  | 1fr 1fr 1fr   | 12px  |
| `.form-row-4`  | 1fr 1fr 1fr 1fr| 12px  |
| `.detail-grid` | 1fr 1fr       | 10px  |

### 7.3 Search / Filter Bar

```css
.search-bar {
    display: ﬂex;
    gap: 8px;
    margin-bottom: 14px;
}
.ﬁlter-bar {
    display: ﬂex;
    gap: 10px;
    margin-bottom: 14px;
    ﬂex-wrap: wrap;
    align-items: center;
}
```

---

## 8. Animations

| Name       | Duration | Easing  | Usage                  | 
|------------|----------|---------|------------------------|
| `spin`     | 0.6s     | linear  | Loading spinners       |
| `slideIn`  | 0.25s    | ease    | Toast notiﬁcations    |
| `fadeIn`   | 0.15s    | ease    | Modal overlay          |
| `slideUp`  | 0.2s     | ease    | Modal panel            |
| `tl-pulse` | 2s       | ease-in-out | Active timeline dot |
| `tl-fadeIn`| 0.2s     | ease    | Timeline detail toggle |

---

## 9. Responsive Breakpoints

| Breakpoint | Changes                                                                 |
|------------|-------------------------------------------------------------------------|
| ≤1024px    | `main` padding → 20px, `detail-grid` → 1 column                         |
| ≤768px     | Sidebar hidden, `main` padding → 16px, stats → 2 cols, `form-row` → 1 col,
section-header → column |
| ≤480px     | Stats → 1 column, modal padding → 16px                                  |

---

## 10. Scrollbar

```css
::-webkit-scrollbar { width: 5px; height: 5px; }
::-webkit-scrollbar-track { background: transparent; }
::-webkit-scrollbar-thumb { background: var(--border-light); border-radius: 3px; }
::-webkit-scrollbar-thumb:hover { background: var(--text-dim); } 
```

---

## 11. Icons

All icons are inline SVGs with:
- `ﬁll: none`
- `stroke: currentColor` (except when colored)
- `stroke-width: 2` (1.5 for empty state icons)
- `stroke-linecap: round; stroke-linejoin: round`

Icon size conventions:
- Sidebar nav icons: 18×18
- Stat card icons: 16×16
- Empty state icons: 40×40
- Timeline dot checkmark: 10×10
- Quick action icons: 16×16

---

## 12. SVG Icon Inventory

The app deﬁnes these icon SVGs (used in `app.js`):

| Icon Name      | Visual                     | Usage                    |
|----------------|----------------------------|--------------------------|
| `dashboard`    | 4-grid squares             | Dashboard nav            | 
| `transactions` | arrow-left/right swap      | Transactions nav         |
| `wallet`       | card/wallet                | Wallet nav               |
| `disputes`     | balance-scale               | Disputes nav             |
| `notiﬁcations`| bell                       | Notiﬁcations nav        |
| `settings`     | gear                       | Settings nav             |
| `logout`       | arrow-left from box        | Logout button            |
| `kyc`          | checkmark shield           | KYC section              |
| `plus`         | + circle                   | Create actions           |
| `edit`         | pencil                     | Edit actions             |
| `trash`        | trash can                  | Delete actions           |
| `close`        | X                          | Close modals             |
| `arrowLeft`    | ← arrow                    | Back navigation          |
| `arrowRight`   | → arrow                    | Forward navigation       |
| `search`       | magnifying glass           | Search bars              |
| `eye`          | open eye                   | Password reveal          |
| `eyeO
`       | eye with slash             | Password hide            | 
| `check`        | checkmark                  | Conﬁrmations            |
| `copy`         | two overlapping squares    | Copy to clipboard        |
| `external`     | arrow out of box           | External links           |
| `menu`         | hamburger                  | Mobile menu              |

---

## 13. Regeneration Checklist

If the CSS is lost or corrupted, use this ﬁle to:

1. 
 Rebuild all `:root` CSS custom properties from §2 
2. 
 Rebuild base reset and typography from §2-3 
3. 
 Rebuild component classes for: buttons, cards, stat cards, badges, tables, 
modals, forms, toasts, pagination, timeline, empty states, alerts, search/ﬁlter bars, tabs 
4. 
 Rebuild layout patterns: sidebar, main content, login page, stats grid, form grids 
5. 
 Rebuild animations from §8 
6. 
 Rebuild responsive breakpoints from §9 
7. 
 Rebuild scrollbar from §10 
8. 
 Rebuild icon SVGs from §12 
9. 
 Rebuild special components: Party Proﬁle Card (§5.16), Role Switch Button 
(§5.17), Payment Link Preview (§5.18), Verify Link Area (§5.19), Proﬁle Page (§5.20),
Registration Step Header (§5.21), KYC Score Card (§5.22), Image Upload Area (§5.23) 
10. 
 Rebuild JavaScript helpers from §15 (statusBadge, friendlyStatus, 
displayTxnStatus, parseDescription, modal helpers)

---

## 14. Key Visual Identity Markers

- Dark background: `#080c18` not pure black
- Indigo accent (role-adaptive to blue/green)
- Gold accent variants used only in admin (see admin design system)
- No gradients on surface backgrounds — use ﬂat colors with tinted shadows
- Comfortaa font family throughout
- Pill-shaped badges (12px radius)
- Consistent 8-12px corner radius on all containers
- Thin 1px borders, never 0px
- Scale-down press e
ect on buttons 
- Blur backdrop on modals 

---

## 15. JavaScript Helpers (from app.js)

These function signatures and behaviors must be preserved for the app to function:

| Function | Signature | Purpose |
|----------|-----------|---------|
| `statusBadge(s, label?)` | `(string, string?) => string` | Returns HTML badge `<span>`
with color and dot |
| `friendlyStatus(s)` | `(string) => string` | Maps internal statuses to user-friendly labels
|
| `displayTxnStatus(t, delivery)` | `(txn, delivery) => string` | Returns 'Dispatched' for
Funded/InProgress txns with delivery |
| `parseDescription(desc)` | `(string) => {category, text, shortText}` | Parses `[Category]
Description — short` format |
| `formatMoney(amount, currency)` | `(number, string) => string` | Formats as `NGN
50,000.00` |
| `formatDate(d)` | `(string) => string` | Formats as `Jul 29, 2026` |
| `formatDateTime(d)` | `(string) => string` | Formats as `Jul 29, 2:30 PM` |
| `openModal(width, content)` | `(number, string) => void` | Creates modal overlay +
panel |
| `closeModal()` | `() => void` | Removes modal overlay |
| `goPage(p)` | `(number) => void` | Sets state.page and refreshes |
| `toast(msg, type)` | `(string, string) => void` | Shows auto-dismissing notiﬁcation |

---

## 16. Di
erences from Admin Portal 

| Feature | Web App | Admin Portal |
|---------|---------|--------------|
| Accent color | Indigo `#818cf8` | Gold `#F5A623` |
| Accent adaptivity | Buyer/Seller role-responsive | Fixed (gold) |
| Primary button bg | `--theme-accent-dark` | `--accent` (gold) |
| Selection text color | White on accent | Dark (#121212) on gold |
| Login glow | Indigo radial gradient | Gold radial gradient |
| Sidebar style | User avatar + switch role | Environment banner + refresh row |
| Charts support | None | Canvas charts with tabs |
| Conﬁg management | None | Full conﬁg CRUD UI |
| Toggle switches | None | Custom toggle component |
| Loader top color | `--theme-accent` (indigo/blue/green) | `--accent` (gold) |

---

## 17. Di
erences from Mobile App 

| Feature | Web App | Mobile App |
|---------|---------|------------|
| Accent color | Indigo `#818cf8` | Gold `#d4af37` (matches admin) |
| Background | `#080c18` | `#000` (pure black for OLED) |
| Card surfaces | `--bg-card` (#0f1525) | `#0d1117` / `#161b22` |
| Borders | `#1e2a45` | `#30363d` |
| Typography | Comfortaa | Comfortaa (custom RN fonts) |
| Theme support | Dark only (adaptive accent) | Full light/dark toggle |
| Role switching | Buyer/Seller in sidebar | No role switching |
 
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="UTF-8">
<meta name="viewport" content="width=device-width, initial-scale=1.0">
<title>PayGuard Design System — Living Style Guide</title>
<link rel="preconnect" href="https://fonts.googleapis.com">
<link rel="preconnect" href="https://fonts.gstatic.com" crossorigin>
<link
href="https://fonts.googleapis.com/css2?family=Comfortaa:wght@300;400;500;600;70
0&family=JetBrains+Mono:wght@400;500;600&display=swap" rel="stylesheet">
<style>
/* PayGuard Design System — Style Guide Styles */
:root {
    --bg: #080c18;
    --bg-surface: #0f1525;
    --bg-elevated: #161e30;
    --bg-hover: #1a2338;
    --bg-card: #0f1525;
    --border: #1e2a45;
    --border-light: #2a3a5c;
    --text: #f0f4fc;
    --text-muted: #8899b4;
    --text-dim: #7a8ba8;
    --accent-indigo: #818cf8;
    --accent-gold: #F5A623;
    --accent-gold-hover: #d4941f;
    --success: #22c55e;
    --success-bg: rgba(34,197,94,0.10); 
    --warning: #f59e0b;
    --warning-bg: rgba(245,158,11,0.10);
    --danger: #f87171;
    --danger-bg: rgba(248,113,113,0.10);
    --info: #60a5fa;
    --info-bg: rgba(96,165,250,0.10);
    --purple: #a78bfa;
    --purple-bg: rgba(167,139,250,0.10);
    --pink: #f472b6;
    --pink-bg: rgba(244,114,182,0.10);
    --radius-sm: 6px;
    --radius: 8px;
    --radius-lg: 12px;
    --radius-xl: 16px;
    --transition: 0.15s ease;
    --shadow-xl: 0 16px 48px rgba(0,0,0,0.60);
}

* { margin: 0; padding: 0; box-sizing: border-box; }

body {
    font-family: 'Comfortaa', 'Comfortaa Local', sans-serif;
    background: var(--bg);
    color: var(--text);
    line-height: 1.5;
    font-size: 14px;
    -webkit-font-smoothing: antialiased;
} 

/* Layout */
.sg-header {
    background: var(--bg-surface);
    border-bottom: 1px solid var(--border);
    padding: 32px 40px;
    position: sticky;
    top: 0;
    z-index: 100;
}
.sg-header h1 { font-size: 24px; font-weight: 700; letter-spacing: -0.02em; }
.sg-header .subtitle { color: var(--text-muted); font-size: 14px; margin-top: 4px; }
.sg-header .badge-row { display: ﬂex; gap: 8px; margin-top: 12px; ﬂex-wrap: wrap; }

.sg-container {
    max-width: 1200px;
    margin: 0 auto;
    padding: 32px 40px;
}

.sg-section {
    margin-bottom: 48px;
}
.sg-section-title {
    font-size: 18px;
    font-weight: 700;
    letter-spacing: -0.02em;
    margin-bottom: 4px; 
    padding-bottom: 8px;
    border-bottom: 1px solid var(--border);
}
.sg-section-desc {
    font-size: 13px;
    color: var(--text-muted);
    margin-bottom: 20px;
    margin-top: 4px;
}

/* Color Swatches */
.sg-color-grid {
    display: grid;
    grid-template-columns: repeat(auto-ﬁll, minmax(180px, 1fr));
    gap: 12px;
}
.sg-color-card {
    background: var(--bg-card);
    border: 1px solid var(--border);
    border-radius: var(--radius-lg);
    overﬂow: hidden;
    transition: border-color var(--transition);
}
.sg-color-card:hover { border-color: var(--border-light); }
.sg-color-swatch {
    height: 80px;
    display: ﬂex;
    align-items: ﬂex-end; 
    padding: 8px;
}
.sg-color-hex {
    font-size: 11px;
    font-weight: 700;
    font-family: 'JetBrains Mono', 'SF Mono', 'Fira Code', monospace;
    background: rgba(0,0,0,0.5);
    padding: 2px 6px;
    border-radius: 4px;
    backdrop-ﬁlter: blur(4px);
}
.sg-color-info {
    padding: 8px 10px;
}
.sg-color-name {
    font-size: 12px;
    font-weight: 600;
}
.sg-color-usage {
    font-size: 10px;
    color: var(--text-dim);
    margin-top: 2px;
}

/* Typography */
.sg-type-grid { display: ﬂex; ﬂex-direction: column; gap: 12px; }
.sg-type-item {
    display: ﬂex; 
    align-items: baseline;
    gap: 16px;
    padding: 12px 16px;
    background: var(--bg-card);
    border: 1px solid var(--border);
    border-radius: var(--radius);
}
.sg-type-label {
    min-width: 80px;
    font-size: 10px;
    font-weight: 600;
    color: var(--text-dim);
    text-transform: uppercase;
    letter-spacing: 0.5px;
}
.sg-type-sample {
    ﬂex: 1;
}
.sg-type-meta {
    text-align: right;
    font-size: 10px;
    color: var(--text-dim);
    font-family: 'JetBrains Mono', 'SF Mono', 'Fira Code', monospace;
    white-space: nowrap;
}

/* Component Showcase */
.sg-component-grid { 
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 16px;
}
.sg-component-card {
    background: var(--bg-card);
    border: 1px solid var(--border);
    border-radius: var(--radius-lg);
    padding: 24px;
}
.sg-component-card.full { grid-column: 1 / -1; }
.sg-component-card h4 {
    font-size: 13px;
    font-weight: 600;
    color: var(--text-muted);
    margin-bottom: 14px;
}

/* Demo styles for showing components */
.btn {
    display: inline-ﬂex;
    align-items: center;
    justify-content: center;
    gap: 6px;
    padding: 9px 18px;
    border-radius: var(--radius);
    font-size: 13px;
    font-weight: 600; 
    cursor: pointer;
    border: none;
    transition: background var(--transition), transform var(--transition), box-shadow var(-transition);





font-family:
inherit;

}

.btn:active
{
transform:
scale(0.97);
}

.btn-primary
{
background:
var(--accent-indigo);
color:
#
f; } 
.btn-primary:hover { box-shadow: 0 0 20px rgba(129,140,248,0.18); }
.btn-gold { background: var(--accent-gold); color: #121212; }
.btn-gold:hover { background: var(--accent-gold-hover); box-shadow: 0 0 20px
rgba(245,166,35,0.18); }
.btn-danger { background: #ef4444; color: #
f; } 
.btn-success { background: #15803d; color: #
f; } 
.btn-outline { background: transparent; border: 1px solid var(--border); color: var(--text);
} 
.btn-outline:hover { background: var(--bg-hover); border-color: var(--border-light); }
.btn-ghost { background: transparent; color: var(--text-muted); }
.btn-ghost:hover { background: var(--bg-hover); color: var(--text); }
.btn-sm { padding: 5px 10px; font-size: 11px; border-radius: var(--radius-sm); }
.btn-lg { padding: 12px 24px; font-size: 15px; }

/* Badges */
.badge {
    display: inline-ﬂex;
    align-items: center;
    gap: 4px;
    padding: 2px 8px;
    border-radius: 12px; 
    font-size: 11px;
    font-weight: 600;
    white-space: nowrap;
}
.badge-dot { width: 6px; height: 6px; border-radius: 50%; display: inline-block; }
.badge-green { background: var(--success-bg); color: var(--success); }
.badge-green .badge-dot { background: var(--success); }
.badge-yellow { background: var(--warning-bg); color: var(--warning); }
.badge-yellow .badge-dot { background: var(--warning); }
.badge-red { background: var(--danger-bg); color: var(--danger); }
.badge-red .badge-dot { background: var(--danger); }
.badge-blue { background: var(--info-bg); color: var(--info); }
.badge-blue .badge-dot { background: var(--info); }
.badge-purple { background: var(--purple-bg); color: var(--purple); }
.badge-purple .badge-dot { background: var(--purple); }
.badge-gray { background: rgba(148,163,184,0.10); color: var(--text-muted); }
.badge-gray .badge-dot { background: var(--text-dim); }

/* Cards / Stat Cards */
.demo-card {
    background: var(--bg-card);
    border: 1px solid var(--border);
    border-radius: var(--radius-lg);
    padding: 20px;
    margin-bottom: 12px;
}
.demo-stat-grid {
    display: grid; 
    grid-template-columns: repeat(3, 1fr);
    gap: 12px;
}
.demo-stat-card {
    background: var(--bg-card);
    border: 1px solid var(--border);
    border-radius: var(--radius-lg);
    padding: 18px;
    text-align: center;
    display: ﬂex;
    ﬂex-direction: column;
}
.demo-stat-icon {
    width: 32px; height: 32px;
    border-radius: var(--radius);
    display: ﬂex; align-items: center; justify-content: center;
    margin: 0 auto 10px;
}
.demo-stat-icon.blue { background: var(--info-bg); }
.demo-stat-icon.green { background: var(--success-bg); }
.demo-stat-icon.yellow { background: var(--warning-bg); }
.demo-stat-icon.purple { background: var(--purple-bg); }
.demo-stat-icon svg { width: 16px; height: 16px; stroke: currentColor; ﬁll: none; strokewidth:
2;
stroke-linecap:
round;
stroke-linejoin:
round;
}

.demo-stat-icon.blue
svg
{
stroke:
var(--info);
}

.demo-stat-icon.green
svg
{
stroke:
var(--success);
}

.demo-stat-icon.yellow
svg
{
stroke:
var(--warning);
}

.demo-stat-icon.purple
svg
{
stroke:
var(--purple);
}
.demo-stat-label { font-size: 11px; color: var(--text-muted); text-transform: uppercase;
letter-spacing: 0.5px; margin-bottom: 4px; font-weight: 600; } 
.demo-stat-value { font-size: 22px; font-weight: 700; letter-spacing: -0.02em; }
.demo-stat-value.green { color: var(--success); }
.demo-stat-value.blue { color: var(--info); }
.demo-stat-value.yellow { color: var(--warning); }
.demo-stat-value.purple { color: var(--purple); }

/* Spacing demo */
.sg-spacing-grid { display: ﬂex; ﬂex-direction: column; gap: 4px; }
.sg-spacing-bar { display: ﬂex; align-items: center; gap: 8px; }
.sg-spacing-block { background: var(--accent-indigo); border-radius: 3px; ﬂex-shrink: 0;
opacity: 0.5; }
.sg-spacing-label { font-size: 11px; color: var(--text-muted); font-family: 'JetBrains
Mono', 'SF Mono', monospace; }

/* Shadow demo */
.sg-shadow-grid { display: grid; grid-template-columns: repeat(4, 1fr); gap: 16px; }
.sg-shadow-box {
    background: var(--bg-surface);
    border: 1px solid var(--border);
    border-radius: var(--radius-lg);
    padding: 32px 16px;
    text-align: center;
    font-size: 12px;
    color: var(--text-dim);
}
.sg-shadow-box span { display: block; margin-top: 8px; font-family: 'JetBrains Mono', 'SF
Mono', monospace; font-size: 10px; } 

/* Form demo */
.demo-form-group { margin-bottom: 14px; }
.demo-form-group label { display: block; font-size: 11px; font-weight: 600; marginbottom:
5px;
color:
var(--text-muted);
text-transform:
uppercase;
letter-spacing:
0.4px;
}

.demo-input
{





width:
100%;
padding:
9px
12px;
background:
#0a0f1e;





border:
1px
solid
var(--border);
border-radius:
var(--radius);





color:
var(--text);
font-size:
13px;
outline:
none;
font-family:
inherit;





transition:
border-color
var(--transition),
box-shadow
var(--transition);

}

.demo-input:focus
{
border-color:
var(--accent-indigo);
box-shadow:
0
0
0
3px

rgba(129,140,248,0.18);
}



/*
Toggle
demo
*/

.toggle-switch
{





position:
relative;
display:
inline-block;
width:
44px;
height:
24px;

}

.toggle-switch
input
{
opacity:
0;
width:
0;
height:
0;
position:
absolute;
}

.toggle-slider
{





position:
absolute;
top:
0;
left:
0;
right:
0;
bottom:
0;





background:
var(--border);
border-radius:
24px;
transition:
background
var(-transition);

}

.toggle-slider::before
{





content:
'';
position:
absolute;
height:
18px;
width:
18px;





left:
3px;
bottom:
3px;
background:
var(--text);
border-radius:
50%;





transition:
transform
0.2s
ease;

}
.toggle-switch input:checked + .toggle-slider { background: var(--success); }
.toggle-switch input:checked + .toggle-slider::before { transform: translateX(20px);
background: #
f; } 

/* Timeline demo */
.tl-chain { position: relative; padding: 4px 0 4px 32px; }
.tl-chain::before {
    content: ''; position: absolute; left: 14px; top: 4px; bottom: 4px;
    width: 2px; background: var(--border); border-radius: 1px;
}
.tl-chain-item { position: relative; padding-bottom: 20px; }
.tl-chain-item:last-child { padding-bottom: 0; }
.tl-chain-dot {
    position: absolute; left: -24px; top: 2px; width: 18px; height: 18px;
    border-radius: 50%; display: ﬂex; align-items: center; justify-content: center;
    z-index: 2;
}
.tl-chain-dot.green { background: var(--success); border: 2px solid var(--success); boxshadow:
0
0
0
3px
rgba(34,197,94,0.20);
}

.tl-chain-dot.yellow
{
background:
var(--warning);
border:
2px
solid
var(--warning);
boxshadow:
0
0
0
3px
rgba(245,158,11,0.25);
}

.tl-chain-dot.gray
{
background:
var(--bg-card);
border:
2px
solid
var(--border);
}

.tl-chain-dot
svg
{
width:
10px;
height:
10px;
stroke:
currentColor;
ﬁll:
none;
strokewidth:
3;
}

.tl-chain-dot.green
svg
{
stroke:
#
f; } 
.tl-chain-dot.yellow svg { stroke: #000; }
.tl-chain-dot.gray svg { stroke: var(--text-dim); }
.tl-chain-title { font-size: 13px; font-weight: 600; }
.tl-chain-item:nth-child(1) .tl-chain-title { color: var(--success); } 
.tl-chain-item:nth-child(2) .tl-chain-title { color: var(--warning); }
.tl-chain-item:nth-child(3) .tl-chain-title { color: var(--text-dim); }
.tl-chain-meta { font-size: 11px; color: var(--text-dim); margin: 1px 0 2px; }
.tl-chain-desc { font-size: 12px; color: var(--text-muted); }

/* Tab demo */
.demo-tabs {
    display: ﬂex; gap: 2px; border-bottom: 1px solid var(--border); margin-bottom: 14px;
}
.demo-tab {
    padding: 8px 16px; font-size: 13px; font-weight: 500; cursor: pointer;
    border: none; background: transparent; color: var(--text-muted);
    border-bottom: 2px solid transparent; transition: color var(--transition), border-color
var(--transition);
    margin-bottom: -1px; font-family: inherit;
}
.demo-tab:hover { color: var(--text); }
.demo-tab.active { color: var(--accent-indigo); border-bottom-color: var(--accentindigo);
font-weight:
600;
}



/*
Alert
demo
*/

.demo-alert
{





padding:
10px
14px;
border-radius:
var(--radius);
font-size:
13px;





display:
ﬂex;
align-items:
center;
justify-content:
center;
gap:
8px;





margin-bottom:
8px;

}

.demo-alert.info
{
background:
var(--info-bg);
border:
1px
solid
rgba(96,165,250,0.20);

color:
var(--info);
}
.demo-alert.success { background: var(--success-bg); border: 1px solid
rgba(34,197,94,0.20); color: var(--success); } 
.demo-alert.warning { background: var(--warning-bg); border: 1px solid
rgba(245,158,11,0.20); color: var(--warning); } 
.demo-alert.danger { background: var(--danger-bg); border: 1px solid
rgba(248,113,113,0.20); color: var(--danger); } 

/* Platform Toggle */
.sg-platform-tabs {
    display: ﬂex; gap: 0; margin-bottom: 24px; border-bottom: 1px solid var(--border);
}
.sg-platform-tab {
    padding: 10px 24px; font-size: 13px; font-weight: 500; cursor: pointer;
    border: none; background: transparent; color: var(--text-muted);
    border-bottom: 2px solid transparent; transition: all var(--transition);
    margin-bottom: -1px; font-family: inherit;
}
.sg-platform-tab:hover { color: var(--text); }
.sg-platform-tab.active { color: var(--accent-gold); border-bottom-color: var(--accentgold);
font-weight:
600;
}

.sg-platform-content
{
display:
none;
}

.sg-platform-content.active
{
display:
block;
}



/*
Accordion
*/

.sg-token-table
{





width:
100%;
border-collapse:
collapse;
font-size:
13px;





background:
var(--bg-card);
border:
1px
solid
var(--border);
border-radius:
var(-radius-lg);
overﬂow:
hidden;

}
.sg-token-table th {
    padding: 8px 12px; text-align: left; font-weight: 600; font-size: 10px;
    text-transform: uppercase; letter-spacing: 0.5px; color: var(--text-dim);
    background: var(--bg); border-bottom: 1px solid var(--border);
}
.sg-token-table td { padding: 8px 12px; border-bottom: 1px solid var(--border); }
.sg-token-table tr:last-child td { border-bottom: none; }
.sg-token-table .mono { font-family: 'JetBrains Mono', 'SF Mono', 'Fira Code', monospace;
font-size: 11px; }
.sg-token-table .swatch { display: inline-block; width: 14px; height: 14px; border-radius:
3px; vertical-align: middle; margin-right: 6px; border: 1px solid rgba(255,255,255,0.1); }

/* Responsive */
@media (max-width: 768px) {
    .sg-container { padding: 20px; }
    .sg-header { padding: 20px; }
    .sg-component-grid { grid-template-columns: 1fr; }
    .sg-color-grid { grid-template-columns: repeat(auto-ﬁll, minmax(140px, 1fr)); }
    .sg-shadow-grid { grid-template-columns: 1fr 1fr; }
    .demo-stat-grid { grid-template-columns: 1fr 1fr; }
}
</style>
</head>
<body>

<!-- HEADER -->
<header class="sg-header">
    <h1>PayGuard Design System</h1> 
    <p class="subtitle">Living style guide — design tokens, components, and patterns for
Web, Admin, and Mobile apps</p> 
    <div class="badge-row">
        <span class="badge badge-purple"><span class="badge-dot"></span> v1.0</span>
        <span class="badge badge-blue"><span class="badge-dot"></span> July
2026</span>
        <span class="badge badge-green"><span class="badge-dot"></span> 3
Platforms</span>
    </div>
</header>

<div class="sg-container">

    <!-- Platform Toggle -->
    <div class="sg-platform-tabs">
        <button class="sg-platform-tab active" onclick="switchPlatform('web', this)">Web
App</button>
        <button class="sg-platform-tab" onclick="switchPlatform('admin', this)">Admin
Portal</button>
        <button class="sg-platform-tab" onclick="switchPlatform('mobile', this)">Mobile
App</button>
    </div>

    <!-- ============================================ -->
    <!-- SECTION: Color Palette -->
    <!-- ============================================ -->
    <div class="sg-section">
        <h2 class="sg-section-title">Color Palette</h2>
        <p class="sg-section-desc">Design tokens for the currently selected platform.
Swatches show the exact hex values used in production.</p> 

        <div id="sg-color-content">
            <!-- Filled dynamically by JS -->
        </div>
    </div>

    <!-- ============================================ -->
    <!-- SECTION: Typography -->
    <!-- ============================================ -->
    <div class="sg-section">
        <h2 class="sg-section-title">Typography</h2>
        <p class="sg-section-desc">Comfortaa type scale with precise sizing, weight, and
letter-spacing values.</p>
        <div class="sg-type-grid">
            <div class="sg-type-item"><span class="sg-type-label">Hero</span><span
class="sg-type-sample" style="font-size:28px;font-weight:700;letter-spacing:0.03em">PayGuard
Escrow</span><span
class="sg-type-meta">28px
/
700
/
0.03em</span></div>













<div
class="sg-type-item"><span
class="sg-type-label">H1</span><span

class="sg-type-sample"
style="font-size:24px;font-weight:700;letter-spacing:0.02em">Dashboard
Overview</span><span
class="sg-type-meta">24px
/
700
/
0.02em</span></div>













<div
class="sg-type-item"><span
class="sg-type-label">H2</span><span

class="sg-type-sample"
style="font-size:20px;font-weight:700;letter-spacing:0.02em">Recent
Transactions</span><span
class="sg-type-meta">20px
/
700
/
0.02em</span></div>













<div
class="sg-type-item"><span
class="sg-type-label">H3</span><span

class="sg-type-sample"
style="font-size:18px;font-weight:700;letter-spacing:0.02em">Transaction
Details</span><span
class="sg-type-meta">18px
/
700
/
0.02em</span></div>













<div
class="sg-type-item"><span
class="sg-type-label">H4</span><span

class="sg-type-sample"
style="font-size:16px;font-weight:600">Card
Title

Here</span><span
class="sg-type-meta">16px
/
600</span></div>
            <div class="sg-type-item"><span class="sg-type-label">Body</span><span
class="sg-type-sample" style="font-size:14px">The escrow transaction will be released
upon delivery conﬁrmation.</span><span class="sg-type-meta">14px /
400</span></div> 
            <div class="sg-type-item"><span class="sg-type-label">Small</span><span
class="sg-type-sample" style="font-size:13px;font-weight:500">REF: PG-2026-07-29A3B2C1</span><span
class="sg-type-meta">13px
/
500</span></div>
            <div class="sg-type-item"><span class="sg-type-label">Caption</span><span
class="sg-type-sample" style="font-size:12px;color:var(--text-muted)">Created 29 Jul
2026 • 3 days timeline</span><span class="sg-type-meta">12px / 400</span></div> 
            <div class="sg-type-item"><span class="sg-type-label">Label</span><span
class="sg-type-sample" style="font-size:11px;font-weight:600;letter-spacing:0.4px;texttransform:uppercase;color:var(--text-muted)">Email
Address</span><span
class="sgtype-meta">11px
/
600
/
0.4px</span></div>
            <div class="sg-type-item"><span class="sg-type-label">Tiny</span><span
class="sg-type-sample" style="font-size:10px;font-weight:600;letter-spacing:0.5px;texttransform:uppercase;color:var(--text-dim)">Reference
•
Amount
•
Status</span><span

class="sg-type-meta">10px
/
600
/
0.5px</span></div>
            <div class="sg-type-item"><span class="sg-type-label">Mini</span><span
class="sg-type-sample" style="font-size:9px;font-weight:600;letter-spacing:0.8px;texttransform:uppercase;color:var(--text-dim)">Main
•
Transactions
•

Account</span><span
class="sg-type-meta">9px
/
600
/
0.8px</span></div>
        </div>
    </div>

    <!-- ============================================ -->
    <!-- SECTION: Spacing -->
    <!-- ============================================ -->
    <div class="sg-section">
        <h2 class="sg-section-title">Spacing Scale</h2>
        <p class="sg-section-desc">Base unit of 4px with common increments. Visual
representation of each spacing value.</p>
        <div class="sg-spacing-grid"> 
            <div class="sg-spacing-bar"><div class="sg-spacing-block"
style="width:4px;height:16px"></div><span class="sg-spacing-label">4px
(xs)</span></div> 
            <div class="sg-spacing-bar"><div class="sg-spacing-block"
style="width:8px;height:16px"></div><span class="sg-spacing-label">8px
(sm)</span></div> 
            <div class="sg-spacing-bar"><div class="sg-spacing-block"
style="width:12px;height:16px"></div><span class="sg-spacing-label">12px
(md)</span></div> 
            <div class="sg-spacing-bar"><div class="sg-spacing-block"
style="width:16px;height:16px"></div><span class="sg-spacing-label">16px
(lg)</span></div> 
            <div class="sg-spacing-bar"><div class="sg-spacing-block"
style="width:20px;height:16px"></div><span class="sg-spacing-label">20px
(xl)</span></div> 
            <div class="sg-spacing-bar"><div class="sg-spacing-block"
style="width:24px;height:16px"></div><span class="sg-spacing-label">24px
(2xl)</span></div> 
            <div class="sg-spacing-bar"><div class="sg-spacing-block"
style="width:32px;height:16px"></div><span class="sg-spacing-label">32px
(3xl)</span></div> 
            <div class="sg-spacing-bar"><div class="sg-spacing-block"
style="width:40px;height:16px"></div><span class="sg-spacing-label">40px
(4xl)</span></div> 
            <div class="sg-spacing-bar"><div class="sg-spacing-block"
style="width:48px;height:16px"></div><span class="sg-spacing-label">48px
(5xl)</span></div> 
            <div class="sg-spacing-bar"><div class="sg-spacing-block"
style="width:64px;height:16px"></div><span class="sg-spacing-label">64px
(6xl)</span></div> 
        </div>
    </div>

    <!-- ============================================ --> 
    <!-- SECTION: Shadows -->
    <!-- ============================================ -->
    <div class="sg-section">
        <h2 class="sg-section-title">Shadows</h2>
        <p class="sg-section-desc">Black-tinted shadows with increasing opacity for
elevation depth.</p>
        <div class="sg-shadow-grid">
            <div class="sg-shadow-box" style="box-shadow:0 1px 2px
rgba(0,0,0,0.35)"><span>Shadow SM</span><span>0 1px 2px / 0.35</span></div>
            <div class="sg-shadow-box" style="box-shadow:0 2px 8px
rgba(0,0,0,0.40)"><span>Shadow MD</span><span>0 2px 8px / 0.40</span></div>
            <div class="sg-shadow-box" style="box-shadow:0 8px 32px
rgba(0,0,0,0.50)"><span>Shadow LG</span><span>0 8px 32px / 0.50</span></div>
            <div class="sg-shadow-box" style="box-shadow:0 16px 48px
rgba(0,0,0,0.60)"><span>Shadow XL</span><span>0 16px 48px / 0.60</span></div>
        </div>
    </div>

    <!-- ============================================ -->
    <!-- SECTION: Components -->
    <!-- ============================================ -->
    <div class="sg-section">
        <h2 class="sg-section-title">Components</h2>
        <p class="sg-section-desc">Interactive component examples with all variants.</p>

        <div class="sg-component-grid">

            <!-- Buttons -->
            <div class="sg-component-card full"> 
                <h4>Buttons</h4>
                <div style="display:ﬂex;gap:8px;ﬂex-wrap:wrap;margin-bottom:12px">
                    <button class="btn btn-primary">Primary</button>
                    <button class="btn btn-gold">Gold (Admin)</button>
                    <button class="btn btn-success">Success</button>
                    <button class="btn btn-danger">Danger</button>
                    <button class="btn btn-outline">Outline</button>
                    <button class="btn btn-ghost">Ghost</button>
                </div>
                <div style="display:ﬂex;gap:8px;ﬂex-wrap:wrap;align-items:center">
                    <button class="btn btn-sm btn-primary">Small</button>
                    <button class="btn btn-primary">Default</button>
                    <button class="btn btn-lg btn-primary">Large</button>
                    <button class="btn btn-primary" disabled>Disabled</button>
                    <button class="btn btn-primary btn-full" style="max-width:200px">Full
Width</button>
                </div>
            </div>

            <!-- Badges -->
            <div class="sg-component-card full">
                <h4>Status Badges</h4>
                <div style="display:ﬂex;gap:8px;ﬂex-wrap:wrap">
                    <span class="badge badge-green"><span class="badgedot"></span>Released</span>





















<span
class="badge
badge-green"><span
class="badgedot"></span>Completed</span>





















<span
class="badge
badge-yellow"><span
class="badgedot"></span>Pending</span>
                    <span class="badge badge-yellow"><span class="badge-dot"></span>In
Progress</span> 
                    <span class="badge badge-blue"><span class="badgedot"></span>Funded</span>
                    <span class="badge badge-blue"><span class="badgedot"></span>Dispatched</span>
                    <span class="badge badge-purple"><span class="badgedot"></span>Delivered</span>
                    <span class="badge badge-red"><span class="badgedot"></span>Cancelled</span>
                    <span class="badge badge-red"><span class="badgedot"></span>Rejected</span>
                    <span class="badge badge-gray"><span class="badge-dot"></span>Awaiting
Dispatch</span> 
                    <span class="badge badge-yellow"><span class="badge-dot"></span>Under
Review</span> 
                    <span class="badge badge-green"><span class="badgedot"></span>Veriﬁed</span>
                </div>
            </div>

            <!-- Stat Cards -->
            <div class="sg-component-card full">
                <h4>Stat Cards</h4>
                <div class="demo-stat-grid">
                    <div class="demo-stat-card">
                        <div class="demo-stat-icon blue"><svg viewBox="0 0 24 24"><line x1="12"
y1="1" x2="12" y2="23"/><path d="M17 5H9.5a3.5 3.5 0 0 0 0 7h5a3.5 3.5 0 0 1 0
7H6"/></svg></div>
                        <div class="demo-stat-label">Revenue</div>
                        <div class="demo-stat-value blue">NGN 0.00</div> 
                    </div>
                    <div class="demo-stat-card">
                        <div class="demo-stat-icon green"><svg viewBox="0 0 24 24"><path d="M22
12h-4l-3 9L9 3l-3 9H2"/></svg></div>
                        <div class="demo-stat-label">Active Escrows</div>
                        <div class="demo-stat-value green">12</div>
                    </div>
                    <div class="demo-stat-card">
                        <div class="demo-stat-icon yellow"><svg viewBox="0 0 24 24"><circle
cx="12" cy="12" r="10"/><polyline points="12 6 12 12 16 14"/></svg></div>
                        <div class="demo-stat-label">Pending</div>
                        <div class="demo-stat-value yellow">5</div>
                    </div>
                    <div class="demo-stat-card">
                        <div class="demo-stat-icon purple"><svg viewBox="0 0 24 24"><path
d="M22 11.08V12a10 10 0 1 1-5.93-9.14"/><polyline points="22 4 12 14.01 9
11.01"/></svg></div>
                        <div class="demo-stat-label">Completed</div>
                        <div class="demo-stat-value purple">48</div>
                    </div>
                </div>
            </div>

            <!-- Cards / Modals -->
            <div class="sg-component-card">
                <h4>Cards</h4>
                <div class="demo-card">
                    <div style="font-size:15px;font-weight:600;margin-bottom:8px">Transaction
Summary</div> 
                    <div style="font-size:13px;color:var(--text-muted)">Reference: PG-2026-0729-A1B2<br>Amount:
NGN
50,000.00<br>Status:
Funded</div>
                </div>
                <div class="demo-card" style="border-color:var(--borderlight);background:var(--bg-elevated)">





















<div
style="font-size:15px;font-weight:600;margin-bottom:8px">Hover

State</div>





















<div
style="font-size:13px;color:var(--text-muted)">Cards
brighten
on
hover

with
lighter
border
and
background.</div>

















</div>













</div>















<div
class="sg-component-card">

















<h4>Modal
Preview</h4>

















<div
style="background:var(--bg-surface);border:1px
solid
var(--border);borderradius:var(--radius-xl);padding:20px;max-width:100%">





















<div
style="display:ﬂex;justify-content:space-between;alignitems:center;margin-bottom:12px">

























<div
style="font-size:17px;font-weight:700;letter-spacing:-0.02em">Conﬁrm

Release</div>

























<div
style="width:24px;height:24px;border-radius:50%;background:var(--bghover);display:ﬂex;align-items:center;justify-content:center;color:var(--textmuted);font-size:14px;cursor:pointer">x</div>





















</div>





















<div
style="font-size:13px;color:var(--text-muted);marginbottom:16px">Release
NGN
50,000.00
to
the
seller?</div>





















<div
class="modal-detail-grid"
style="display:grid;grid-template-columns:1fr

1fr;gap:8px;margin-bottom:16px">

























<div><div
style="font-size:11px;color:var(--text-dim)">Buyer</div><div

style="font-size:14px;font-weight:500">John
Doe</div></div>

























<div><div
style="font-size:11px;color:var(--text-dim)">Seller</div><div

style="font-size:14px;font-weight:500">Jane
Smith</div></div>
                        <div><div style="font-size:11px;color:var(--text-dim)">Amount</div><div
style="font-size:14px;font-weight:500">NGN 50,000</div></div> 
                        <div><div style="font-size:11px;color:var(--text-dim)">Reference</div><div
style="font-size:14px;font-weight:500;font-family:'JetBrains Mono','SF
Mono',monospace">PG-A1B2</div></div> 
                    </div>
                    <div style="display:ﬂex;gap:8px;justify-content:ﬂex-end;border-top:1px solid
var(--border);padding-top:12px">
                        <button class="btn btn-outline">Cancel</button>
                        <button class="btn btn-primary">Release Funds</button>
                    </div>
                </div>
            </div>

            <!-- Forms -->
            <div class="sg-component-card">
                <h4>Forms</h4>
                <div class="demo-form-group">
                    <label>Email</label>
                    <input class="demo-input" type="email" placeholder="you@example.com"
value="user@payguard.com">
                </div>
                <div class="demo-form-group">
                    <label>Password</label>
                    <input class="demo-input" type="password" placeholder="Enter password">
                </div>
                <div class="demo-form-group" style="position:relative">
                    <label>Select Option</label>
                    <div class="select-wrapper" style="position:relative"> 
                        <select class="demo-input" style="appearance:none;padding-right:30px">
                            <option>Buyer</option>
                            <option>Seller</option>
                        </select>
                        <div style="position:absolute;right:12px;top:50%;transform:translateY(50%);width:0;height:0;border-left:4px
solid
transparent;border-right:4px
solid

transparent;border-top:5px
solid
var(--text-dim);pointer-events:none"></div>





















</div>

















</div>

















<div
class="demo-form-group
input-error">





















<label>Amount
(with
error)</label>





















<input
class="demo-input"
style="border-color:var(--danger);box-shadow:0
0

0
2px
rgba(248,113,113,0.15)"
type="text"
value="-100">





















<div
style="font-size:11px;color:var(--danger);margin-top:4px">Amount
must

be
greater
than
0</div>

















</div>













</div>















<!--
Toggle
Switch
-->













<div
class="sg-component-card">

















<h4>Toggle
Switch</h4>

















<div
style="display:ﬂex;gap:24px;ﬂex-wrap:wrap;align-items:center">





















<label
class="toggle-switch">

























<input
type="checkbox"
checked>

























<span
class="toggle-slider"></span>





















</label>





















<label
class="toggle-switch">

























<input
type="checkbox">

























<span
class="toggle-slider"></span>
                    </label>
                    <label class="toggle-switch">
                        <input type="checkbox" checked disabled>
                        <span class="toggle-slider"></span>
                    </label>
                    <label style="font-size:12px;color:var(--text-muted)">
                        <span style="display:block;margin-bottom:4px;font-size:10px;color:var(-text-dim)">STATES</span>

























Enabled
&bull;
Disabled
&bull;
Disabled+Checked





















</label>

















</div>













</div>















<!--
Alerts
-->













<div
class="sg-component-card">

















<h4>Alerts</h4>

















<div
class="demo-alert
info">Information:
KYC
veriﬁcation
is
pending</div>

















<div
class="demo-alert
success">Success:
Transaction
completed</div>

















<div
class="demo-alert
warning">Warning:
Delivery
overdue</div>

















<div
class="demo-alert
danger">Error:
Payment
failed</div>













</div>















<!--
Tabs
-->













<div
class="sg-component-card">

















<h4>Tabs</h4>

















<div
class="demo-tabs">





















<button
class="demo-tab
active">All</button>





















<button
class="demo-tab">Pending</button>
                    <button class="demo-tab">Funded</button>
                    <button class="demo-tab">Delivered</button>
                    <button class="demo-tab">Released</button>
                </div>
                <div style="padding:16px 0;text-align:center;color:var(--text-muted);fontsize:13px">





















Tab
content
panel
—
switches
based
on
active
tab

















</div>













</div>















<!--
Timeline
-->













<div
class="sg-component-card
full">

















<h4>Transaction
Timeline
Chain</h4>

















<div
style="display:grid;grid-template-columns:1fr
1fr;gap:24px">





















<div
class="tl-chain">

























<div
class="tl-chain-item
completed">





























<div
class="tl-chain-dot
green"><svg
viewBox="0
0
24
24"><polyline

points="20
6
9
17
4
12"/></svg></div>





























<div
class="tl-chain-title">Funded</div>





























<div
class="tl-chain-meta">Jul
28,
2026</div>





























<div
class="tl-chain-desc">Buyer
deposited
NGN
50,000</div>

























</div>

























<div
class="tl-chain-item
active">





























<div
class="tl-chain-dot
yellow"><svg
viewBox="0
0
24
24"><circle
cx="12"

cy="12"
r="10"
style="stroke:currentColor;ﬁll:none;stroke-width:2"/></svg></div>





























<div
class="tl-chain-title">Dispatched</div>





























<div
class="tl-chain-meta">Jul
29,
2026</div>





























<div
class="tl-chain-desc">Item
sent
via
rider</div>

























</div>
                        <div class="tl-chain-item upcoming">
                            <div class="tl-chain-dot gray"><svg viewBox="0 0 24 24"><circle cx="12"
cy="12" r="10" style="stroke:currentColor;ﬁll:none;stroke-width:2"/></svg></div>
                            <div class="tl-chain-title">Delivered</div>
                            <div class="tl-chain-meta">Pending</div>
                            <div class="tl-chain-desc">Awaiting buyer conﬁrmation</div>
                        </div>
                    </div>
                    <div style="padding:8px 0">
                        <div style="font-size:11px;color:var(--text-dim);margin-bottom:8px">STATUS
LEGEND</div>
                        <div style="display:ﬂex;ﬂex-direction:column;gap:6px;font-size:12px">
                            <div style="display:ﬂex;align-items:center;gap:8px"><span
style="width:10px;height:10px;border-radius:50%;background:var(--success)"></span>
Completed</div>
                            <div style="display:ﬂex;align-items:center;gap:8px"><span
style="width:10px;height:10px;border-radius:50%;background:var(--warning)"></span>
Active (pulsing)</div>
                            <div style="display:ﬂex;align-items:center;gap:8px"><span
style="width:10px;height:10px;border-radius:50%;background:var(--bgcard);border:2px
solid
var(--border)"></span>
Upcoming</div>





























<div
style="display:ﬂex;align-items:center;gap:8px"><span

style="width:10px;height:10px;border-radius:50%;background:var(--danger)"></span>

Cancelled/Error</div>

























</div>

























<div
style="margin-top:16px;padding:8px
10px;background:var(-bg);border:1px
solid
var(--border);border-radius:var(--radius);font-size:11px;color:var(-text-muted)">





























Dots
have
hover
scale(1.2)
animation
with
enhanced
glow
e
ect. 
                        </div>
                    </div>
                </div> 
            </div>

            <!-- Pagination -->
            <div class="sg-component-card full">
                <h4>Pagination</h4>
                <div style="display:ﬂex;align-items:center;justify-content:spacebetween;padding:12px
16px;border:1px
solid
var(--border);border-radius:var(--radiuslg);background:var(--bg)">





















<div
style="color:var(--text-muted);font-size:13px">Page
1
of
5
(98
total)</div>





















<div
style="display:ﬂex;gap:4px">

























<button
style="padding:5px
10px;border:1px
solid
var(--border);borderradius:var(--radius-sm);background:var(--bg-card);color:var(--text);cursor:pointer;fontsize:11px;opacity:0.3;font-family:inherit"
disabled>Previous</button>

























<button
style="padding:5px
10px;border:1px
solid
var(--accent-gold);borderradius:var(--radius-sm);background:var(--accentgold);color:#121212;cursor:pointer;font-size:11px;font-weight:600;fontfamily:inherit">1</button>

























<button
style="padding:5px
10px;border:1px
solid
var(--border);borderradius:var(--radius-sm);background:var(--bg-card);color:var(--text);cursor:pointer;fontsize:11px;font-family:inherit">2</button>

























<button
style="padding:5px
10px;border:1px
solid
var(--border);borderradius:var(--radius-sm);background:var(--bg-card);color:var(--text);cursor:pointer;fontsize:11px;font-family:inherit">3</button>

























<button
style="padding:5px
10px;border:1px
solid
var(--border);borderradius:var(--radius-sm);background:var(--bg-card);color:var(--text);cursor:pointer;fontsize:11px;font-family:inherit">Next</button>





















</div>

















</div>













</div>











</div>





</div>

    <!-- ============================================ -->
    <!-- SECTION: Radius -->
    <!-- ============================================ -->
    <div class="sg-section">
        <h2 class="sg-section-title">Border Radius Scale</h2>
        <p class="sg-section-desc">Uniﬁed radius values used across all components.</p>
        <div style="display:ﬂex;gap:16px;ﬂex-wrap:wrap">
            <div style="width:80px;height:80px;background:var(--bg-card);border:1px solid
var(--border);border-radius:6px;display:ﬂex;align-items:center;justifycontent:center;font-size:10px;color:var(--text-dim);ﬂexdirection:column"><span>sm</span><span>6px</span></div>













<div
style="width:80px;height:80px;background:var(--bg-card);border:1px
solid

var(--border);border-radius:8px;display:ﬂex;align-items:center;justifycontent:center;font-size:10px;color:var(--text-dim);ﬂexdirection:column"><span>md</span><span>8px</span></div>













<div
style="width:80px;height:80px;background:var(--bg-card);border:1px
solid

var(--border);border-radius:12px;display:ﬂex;align-items:center;justifycontent:center;font-size:10px;color:var(--text-dim);ﬂexdirection:column"><span>lg</span><span>12px</span></div>













<div
style="width:80px;height:80px;background:var(--bg-card);border:1px
solid

var(--border);border-radius:16px;display:ﬂex;align-items:center;justifycontent:center;font-size:10px;color:var(--text-dim);ﬂexdirection:column"><span>xl</span><span>16px</span></div>













<div
style="width:80px;height:80px;background:transparent;border:1px
solid
var(-border);border-radius:9999px;display:ﬂex;align-items:center;justifycontent:center;font-size:10px;color:var(--text-dim);ﬂexdirection:column"><span>pill</span><span>9999px</span></div>









</div>





</div>







<!--
============================================
-->





<!--
SECTION:
Design
Tokens
Table
-->
    <!-- ============================================ -->
    <div class="sg-section">
        <h2 class="sg-section-title">CSS Custom Properties</h2>
        <p class="sg-section-desc">Complete list of design tokens as CSS custom
properties.</p>
        <table class="sg-token-table">
            <thead>
                <tr><th>Token</th><th>Value</th><th>Usage</th></tr>
            </thead>
            <tbody>
                <tr><td class="mono">--bg</td><td><span class="swatch"
style="background:#080c18"></span>#080c18</td><td>Page background</td></tr>
                <tr><td class="mono">--bg-surface</td><td><span class="swatch"
style="background:#0f1525"></span>#0f1525</td><td>Cards, modals</td></tr>
                <tr><td class="mono">--bg-elevated</td><td><span class="swatch"
style="background:#161e30"></span>#161e30</td><td>Hover state</td></tr>
                <tr><td class="mono">--bg-hover</td><td><span class="swatch"
style="background:#1a2338"></span>#1a2338</td><td>Row hover</td></tr>
                <tr><td class="mono">--bg-input</td><td><span class="swatch"
style="background:#0a0f1e"></span>#0a0f1e</td><td>Form inputs</td></tr>
                <tr><td class="mono">--bg-sidebar</td><td><span class="swatch"
style="background:#060a14"></span>#060a14</td><td>Sidebar nav</td></tr>
                <tr><td class="mono">--border</td><td><span class="swatch"
style="background:#1e2a45"></span>#1e2a45</td><td>Default border</td></tr>
                <tr><td class="mono">--border-light</td><td><span class="swatch"
style="background:#2a3a5c"></span>#2a3a5c</td><td>Hover border</td></tr>
                <tr><td class="mono">--text</td><td><span class="swatch"
style="background:#f0f4fc;bordercolor:rgba(255,255,255,0.2)"></span>#f0f4fc</td><td>Primary
text</td></tr>

















<tr><td
class="mono">--text-muted</td><td><span
class="swatch"

style="background:#8899b4;bordercolor:rgba(255,255,255,0.2)"></span>#8899b4</td><td>Secondary
text</td></tr>
                <tr><td class="mono">--text-dim</td><td><span class="swatch"
style="background:#7a8ba8;bordercolor:rgba(255,255,255,0.2)"></span>#7a8ba8</td><td>Low
emphasis</td></tr>
                <tr><td class="mono">--accent (Web)</td><td><span class="swatch"
style="background:#818cf8"></span>#818cf8</td><td>Indigo — web primary</td></tr> 
                <tr><td class="mono">--accent (Admin)</td><td><span class="swatch"
style="background:#F5A623"></span>#F5A623</td><td>Gold — admin
primary</td></tr> 
                <tr><td class="mono">--success</td><td><span class="swatch"
style="background:#22c55e"></span>#22c55e</td><td>Released,
Completed</td></tr> 
                <tr><td class="mono">--warning</td><td><span class="swatch"
style="background:#f59e0b"></span>#f59e0b</td><td>Pending, InProgress</td></tr> 
                <tr><td class="mono">--danger</td><td><span class="swatch"
style="background:#f87171"></span>#f87171</td><td>Cancelled, Errors</td></tr> 
                <tr><td class="mono">--info</td><td><span class="swatch"
style="background:#60a5fa"></span>#60a5fa</td><td>Funded,
Informational</td></tr> 
                <tr><td class="mono">--purple</td><td><span class="swatch"
style="background:#a78bfa"></span>#a78bfa</td><td>Delivered, Escrow</td></tr> 
                <tr><td class="mono">--pink</td><td><span class="swatch"
style="background:#f472b6"></span>#f472b6</td><td>Disputed, Special</td></tr> 
            </tbody>
        </table>
    </div>

    <!-- ============================================ -->
    <!-- SECTION: Accessibility -->
    <!-- ============================================ -->
    <div class="sg-section">
        <h2 class="sg-section-title">Accessibility</h2>
        <p class="sg-section-desc">Color contrast ratios and accessibility guidelines.</p> 
        <table class="sg-token-table">
            <thead>
                <tr><th>Foreground</th><th>Background</th><th>Contrast
Ratio</th><th>WCAG Level</th></tr>
            </thead>
            <tbody>
                <tr><td class="mono">#f0f4fc (text)</td><td class="mono">#080c18
(bg)</td><td>15.4:1</td><td>AAA ✓</td></tr>
                <tr><td class="mono">#8899b4 (muted)</td><td class="mono">#080c18
(bg)</td><td>7.2:1</td><td>AAA ✓</td></tr>
                <tr><td class="mono">#7a8ba8 (dim)</td><td class="mono">#080c18
(bg)</td><td>5.8:1</td><td>AA ✓</td></tr>
                <tr><td class="mono">#818cf8 (accent)</td><td class="mono">#080c18
(bg)</td><td>5.5:1</td><td>AA ✓</td></tr>
                <tr><td class="mono">#F5A623 (gold)</td><td class="mono">#080c18
(bg)</td><td>6.8:1</td><td>AA ✓</td></tr>
                <tr><td class="mono">#
 (white)</td><td class="mono">#818cf8 
(accent)</td><td>5.2:1</td><td>AA ✓</td></tr>
                <tr><td class="mono">#121212</td><td class="mono">#F5A623
(gold)</td><td>6.1:1</td><td>AA ✓</td></tr>
                <tr><td class="mono">#22c55e (success)</td><td class="mono">#080c18
(bg)</td><td>6.5:1</td><td>AA ✓</td></tr>
                <tr><td class="mono">#f87171 (danger)</td><td class="mono">#080c18
(bg)</td><td>5.0:1</td><td>AA ✓</td></tr>
            </tbody>
        </table>
    </div>

</div>

<script> 
// Platform toggle
function switchPlatform(platform, btn) {
    document.querySelectorAll('.sg-platform-tab').forEach(t =>
t.classList.remove('active'));
    btn.classList.add('active');
    renderColors(platform);
}

// Color data
var colorData = {
    web: [
        { hex: '#080c18', name: '--bg', usage: 'Page background' },
        { hex: '#0f1525', name: '--bg-surface / --bg-card', usage: 'Cards, elevated panels' },
        { hex: '#161e30', name: '--bg-elevated / --bg-card-hover', usage: 'Hover state' },
        { hex: '#1a2338', name: '--bg-hover', usage: 'Row/button hover' },
        { hex: '#0a0f1e', name: '--bg-input', usage: 'Form inputs' },
        { hex: '#060a14', name: '--bg-sidebar', usage: 'Sidebar background' },
        { hex: '#1e2a45', name: '--border', usage: 'Default border' },
        { hex: '#2a3a5c', name: '--border-light', usage: 'Hover/focus border' },
        { hex: '#f0f4fc', name: '--text', usage: 'Primary text' },
        { hex: '#8899b4', name: '--text-muted', usage: 'Secondary text' },
        { hex: '#7a8ba8', name: '--text-dim', usage: 'Low emphasis' },
        { hex: '#818cf8', name: '--accent (Indigo)', usage: 'Brand primary (web)' },
        { hex: '#6366f1', name: '--theme-primary', usage: 'Default theme' },
        { hex: '#3b82f6', name: '--theme-accent (Buyer)', usage: 'Buyer mode' },
        { hex: '#10b981', name: '--theme-accent (Seller)', usage: 'Seller mode' },
    ],
    admin: [ 
        { hex: '#080c18', name: '--bg', usage: 'Page background' },
        { hex: '#0f1525', name: '--bg-surface / --bg-card', usage: 'Cards, elevated panels' },
        { hex: '#161e30', name: '--bg-elevated', usage: 'Hover state' },
        { hex: '#1a2338', name: '--bg-hover', usage: 'Row/button hover' },
        { hex: '#0a0f1e', name: '--bg-input', usage: 'Form inputs' },
        { hex: '#060a14', name: '--bg-sidebar', usage: 'Sidebar background' },
        { hex: '#1e2a45', name: '--border', usage: 'Default border' },
        { hex: '#2a3a5c', name: '--border-light', usage: 'Hover/focus border' },
        { hex: '#f0f4fc', name: '--text', usage: 'Primary text' },
        { hex: '#8899b4', name: '--text-muted', usage: 'Secondary text' },
        { hex: '#7a8ba8', name: '--text-dim', usage: 'Low emphasis' },
        { hex: '#F5A623', name: '--accent (Gold)', usage: 'Brand primary (admin)' },
        { hex: '#d4941f', name: '--accent-hover', usage: 'Gold hover state' },
        { hex: '#b8831a', name: '--accent-active', usage: 'Gold active state' },
    ],
    mobile: [
        { hex: '#080c18', name: 'Colors.dark.bg', usage: 'Dark page background' },
        { hex: '#f8fafc', name: 'Colors.light.bg', usage: 'Light page background' },
        { hex: '#0f1525', name: 'Colors.dark.surface', usage: 'Dark card surface' },
        { hex: '#
', name: 'Colors.light.surface', usage: 'Light card surface' }, 
        { hex: '#1e2a45', name: 'Colors.dark.border', usage: 'Dark border' },
        { hex: '#e2e8f0', name: 'Colors.light.border', usage: 'Light border' },
        { hex: '#f0f4fc', name: 'Colors.dark.text', usage: 'Dark primary text' },
        { hex: '#0f172a', name: 'Colors.light.text', usage: 'Light primary text' },
        { hex: '#8899b4', name: 'Colors.dark.textSecondary', usage: 'Dark secondary text' },
        { hex: '#475569', name: 'Colors.light.textSecondary', usage: 'Light secondary text' },
        { hex: '#d4af37', name: 'Colors.accent (Gold)', usage: 'Brand primary (mobile)' },
        { hex: '#000000', name: 'Background (OLED)', usage: 'True black for mobile' }, 
        { hex: '#0d1117', name: 'Stat card bg', usage: 'Dashboard stats' },
        { hex: '#161b22', name: 'Transaction card bg', usage: 'Transaction list' },
        { hex: '#30363d', name: 'Card border', usage: 'Mobile card borders' },
    ]
};

function renderColors(platform) {
    var colors = colorData[platform] || colorData.web;
    var html = '<div class="sg-color-grid">';
    colors.forEach(function(c) {
        var textColor = (c.hex === '#f0f4fc' || c.hex === '#
') ? '#000' : '#
f'; 
        var borderStyle = (c.hex === '#f0f4fc' || c.hex === '#
' || c.hex === '#8899b4' || 
c.hex === '#7a8ba8')
            ? 'border:1px solid rgba(0,0,0,0.15)' : '';
        html += '<div class="sg-color-card">' +
            '<div class="sg-color-swatch" style="background:' + c.hex + ';' + borderStyle + '">'
+
                '<span class="sg-color-hex" style="color:' + textColor + '">' + c.hex + '</span>' +
            '</div>' +
            '<div class="sg-color-info">' +
                '<div class="sg-color-name">' + c.name + '</div>' +
                '<div class="sg-color-usage">' + c.usage + '</div>' +
            '</div>' +
        '</div>';
    });
    html += '</div>';
    document.getElementById('sg-color-content').innerHTML = html;
}
 
// Init with web
renderColors('web');
</script>
</body>
</html> 