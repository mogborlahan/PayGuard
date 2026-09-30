# PayGuard Web App — Design System

> **Version:** 1.0  
> **Source:** `src/PayGuard.Web/wwwroot/app/app.css`  
> **Last synced:** July 29, 2026  
> **Regenerate from this file if CSS is lost or corrupted.**

---

## 1. Design Philosophy

Dark fintech escrow platform. Deep navy backgrounds, indigo accent (role-adaptive), Comfortaa typography, restrained motion, premium feel. Never flat — intentional depth through layered backgrounds, tinted shadows, and subtle borders.

**Key principle:** Every surface sits on a defined z-layer. No pure blacks, no harsh contrasts.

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

**Layer stacking order:** `bg` → `bg-input` → `bg-surface` / `bg-card` → `bg-elevated` / `bg-card-hover` → `bg-hover`

### 2.2 Borders

```css
--border:       #1e2a45;   /* Default border — visible but subtle */
--border-light: #2a3a5c;   /* Hover/focus border — slightly brighter */
```

Borders are always 1px solid. Never use pure white or pure black borders.

### 2.3 Text Colors

```css
--text:        #f0f4fc;   /* Primary text — high contrast on dark */
--text-muted:  #8899b4;   /* Secondary text, meta info */
--text-dim:    #7a8ba8;   /* Lowest emphasis — placeholders, labels */
```

Text hierarchy: `--text` (headings/body) > `--text-muted` (descriptions) > `--text-dim` (labels/captions)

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

Each semantic color has a `*-btn` variant for button fills:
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

**Brand font (logo only):**

```css
@font-face {
    font-family: 'Gibed';
    font-style: normal;
    font-weight: 400;
    font-display: swap;
    src: url('fonts/gibed.otf') format('opentype');
}

/* logo mark + wordmark surfaces */
.sidebar-logo-icon,
.sidebar-logo-text,
.login-card .brand-word {
    font-family: 'Gibed', 'Comfortaa', sans-serif;
    font-weight: 400;              /* single weight — never synthesize bold */
    text-transform: lowercase;
    letter-spacing: 0.01em;
}
```

Gibed is self-hosted at `fonts/gibed.otf` (master copy: `design system/gibed-font/`). It renders the lowercase `pg` mark and `payguard` wordmark only — never use it for UI text, and never pair it with a weight above 400 or negative letter-spacing.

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

Use increments of 2-4px. No strict 8px grid — spacing is intentional and context-dependent.

| Context          | Padding               | Gap          |
|------------------|-----------------------|--------------|
| Page main area   | 28px 32px             | —            |
| Cards            | 20px                  | —            |
| Form groups      | margin-bottom: 16px   | —            |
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

| Variant       | Background                  | Text  | Hover effect                        |
|---------------|-----------------------------|-------|-------------------------------------|
| Primary       | `--theme-accent-dark`       | #fff  | `--theme-accent` + glow            |
| Danger        | `--danger-btn` (#ef4444)    | #fff  | Red glow                            |
| Success       | #15803d                     | #fff  | Green glow                          |
| Warning       | `--warning` (#f59e0b)       | #000  | —                                   |
| Info          | `--info-btn` (#3b82f6)      | #fff  | Blue glow                           |
| Outline       | transparent + border        | text  | `--bg-hover`, brighter border       |
| Ghost         | transparent                 | muted | `--bg-hover`, `--text`             |
| Purple        | `--purple` (#a78bfa)        | #fff  | Purple glow                         |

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
    display: flex;
    flex-direction: column;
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
- Icon + label in a header row (flex row, top-aligned)
- Value centered and vertically middle in the card (flex: 1, flex-centering)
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
    display: inline-flex;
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
- Delivery sub-states → DispatchPinIssued/DispatchCallInProgress/RiderArrived/DeliveryCallInProgress → yellow; InTransit/DispatchConfirmed → blue
- Delivered → yellow
- Released/Completed → green
- Cancelled/Rejected → grey
- Delivery lock/overdue → red (DispatchLocked/DeliveryLocked/DeliveryOverdue)
- Dispatched → blue
- Refunded → blue

**This list is a summary, not the source of truth.** The canonical mapping is
`config/delivery-status-tones.json` (every state, with the rule that turns a tone into a
colour), and the badge classes in this table are generated from it. Two entries were
corrected in DD-T07 and the reasoning is worth keeping, because the old values were not
arbitrary — they encoded a plausible-looking assumption that the mobile app got right:

- **`Delivered` was purple, now yellow.** Delivered means the item arrived but the buyer
  must still confirm and release, so an action is outstanding. Anything in the "finished"
  range reads as though there is nothing left to do, which is precisely the wrong message
  at the one moment the buyer is being asked to do something.
- **`Cancelled` was red, now grey.** A cancellation is a stop, not a failure. Red on a
  cancelled row reads as "this went wrong", and greys it alongside the genuinely
  inactive states, which is what it is.

`InTransit`/`Dispatched` moving from green to blue follows the same rule: green is
reserved for `done`, and an item on its way is not finished.

#### Delivery IVR code flow (6+6 split)

Every physical-delivery escrow mints a single random **12-digit code** split 6+6 — each party only ever sees their own half:

- **Seller handoff (dispatch leg):** after the delivery form is completed, the app places an outbound call to the dispatch (rider/bus) announcing the **first 6 digits**. The seller enters that code in the app → verified → the **Dispatch** action completes dispatch and the item moves to InTransit.
- **Buyer arrival (delivery leg):** the buyer's **Rider Arrived** tap does **not** place a call. It only *arms* the leg (`IN_TRANSIT → DELIVERY_CALL_IN_PROGRESS`). The rider/bus then calls PayGuard **inbound** from the number declared at dispatch; an exact caller-ID match against that number is what records `RIDER_ARRIVED`, and only a bound webhook announces the **last 6 digits**. The buyer enters those digits in the app → verified → **Package Received** completes delivery and releases funds. There is no outbound call to the rider on this leg. `[needs runtime check]` — the Asterisk context has never been dialled end to end, so the `${CALLERID(num)}` shape and the header-driven announce are assumptions, not verified behaviour. (Rewritten 2026-09-27, `DD-T28` / DEC-2 & DEC-6.)

The UI only reveals the half for the active leg (`sellerPin` at DispatchPinIssued, `buyerPin` at RiderArrived); the full code is stored solely as a SHA-256 hash (`delivery_records.full_code_hash`), which is **never returned by any client-facing API** — the hash is evidence-grade material kept server-side for audit and dispute review, and `DeliveryRecordDetailResult` does not project it. With the Mock IVR gateway both halves are the fixed code `111111` so the whole flow is exercisable end-to-end in dev.

> **Do not render the expected code next to its input.** Both code cards previously displayed `Expected code: <pin>` directly above the field the user had to type it into, which made the verification a formality and meant the attempt counters, the 3-strike lockout and the caller-ID binding could never trigger from the UI. The code is never shown on the entry screen; each card states that PayGuard does not show it and asks for the digits the rider read aloud. (Removed 2026-09-26, `DD-T02`.)

> **A handoff photo is required for every dispatch type, `FormalCourier` included.** The dispatch form used to skip the requirement for formal courier, on the reasoning that the courier's own tracking record made the photo redundant. It does not: a tracking number proves a parcel moved between sorting hubs, not that the person who received it is holding the item that was sold. A courier dispatch filed without a photo left *"this buyer received this item"* as the one claim in the record that nothing independent could contradict, and the confirmation step trusts exactly that claim. The field is now unconditionally required and its help text says so; do not re-gate it on dispatch type. `FormalCourier` additionally requires the tracking code, so the record carries two independent evidence items rather than one. Enforced fail-closed in `DeliveryRecord.SubmitDispatch` and `DeliveryService.SubmitDispatchAsync`; the form validates locally first. (2026-09-28, `DD-T29` / DEC-4.)

### 5.7 Forms

- Labels: 11px, uppercase, 0.4px letter-spacing, `--text-muted`
- Inputs: `--bg-input`, `--border`, `--radius`, 13px text
- Focus: border → `--theme-accent`, 3px `--theme-glow` ring
- Error state: `--danger` border + 2px red glow ring
- `.field-error`: 11px danger text, hidden by default, `.visible` to show

**Select dropdown:** Custom chevron via `::after` pseudo-element (CSS triangle). Select has `appearance: none`, padding-right 30px for chevron space.

**Password strength meter:** Dot indicators (8px circles) with green (met) / red (unmet) coloring and matching glow.

### 5.8 Tables

```css
.table-container {
    border: 1px solid var(--border);
    border-radius: var(--radius-lg);
    overflow-x: auto;
    background: var(--bg-card);
}
```

- Header row: `--bg` background, 10px uppercase labels
- Cells: 10px 12px padding, `--border` bottom borders
- Hover: `--bg-hover` on row
- Monospace cells: `.cell-mono` — JetBrains Mono, 12px

### 5.9 Modals

- Overlay: fixed, `rgba(0,0,0,0.7)`, `backdrop-filter: blur(6px)`
- Modal panel: `--bg-surface`, `--border`, `--radius-xl`, `--shadow-xl`
- Width: 560px, max-width: 92vw, max-height: 85vh
- Animation: `fadeIn` 0.15s (overlay), `slideUp` 0.2s (panel)
- Sections: section title (10px uppercase, centered, `--border` bottom divider)
- Actions: flex-end, `--border` top divider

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
- Each: flex: 1, min-width 160px, `--bg-card`, `--radius-lg`
- Hover: `--theme-accent-light` bg, accent border, translateY(-2px)
- Active: translateY(0)

### 5.15 Alerts

- Centered text, flex alignment
- Background: 10% opacity semantic colors + matching border (20% opacity)
- Variants: info, success, warning, danger

### 5.16 Party Profile Card (Transaction Detail)

```
┌──────────────────────────────┐
│    [Avatar]  [Trust Ring]    │
│         Buyer Name           │
│        +234 XXX XXXX         │
│       Trust Score: XX        │
└──────────────────────────────┘
```

- Display: flex column, centered
- Background: `--bg-card`, border: 1px `--border`, `--radius-lg`
- Avatar circle: 52×52, `--theme-accent-light` bg, `--theme-accent` text, 18px font, weight 700, `--border-light` border
- Trust ring: 50×50, SVG progress circle with centered score value (12px, weight 700)
- Name: 15px, weight 600, letter-spacing -0.01em
- Phone: 12px, `--text-muted`
- Trust label: 9px, uppercase, 0.5px letter-spacing
- Content badge row: flex row, gap 18px

### 5.17 Role Switch Button

```css
.switch-role-btn {
    display: inline-flex; align-items: center; gap: 5px;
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

- Container: `--bg`, `--border`, `--radius-lg`, flex row, gap 16px
- Images: 64×64, `--radius`, object-fit cover
- Info block: flex 1
- Title: 15px, weight 600
- Description: 12px, `--text-muted`
- Price: 18px, weight 700, `--theme-accent`

### 5.19 Verify Link Area (Buyer Verification)

- Container: `--bg`, `--border`, `--radius-lg`, centered text, margin-bottom 20px
- Input: max-width 400px, centered via auto margin
- Hint: 11px, `--text-dim`, margin-top 8px

### 5.20 Profile Page

- max-width: 600px, auto horizontal margin
- Profile header: centered, 32px padding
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
- Items: flex column, gap 6px
- Each item: flex row, 13px, transition background
- Done items: `--success-bg`, `--success` text, checkmark in `--success` filled circle
- Pending items: `--bg-card`, `--text-muted`, circle with `--bg` fill + `--text-dim` border
- Points: 12px, weight 600, 0.8 opacity

### 5.23 Image Upload Area

- Dashed border: 2px `--border`, `--radius-lg`, padding 20px
- Hover: accent border + `--theme-accent-light` bg
- Has images state: solid `--success` border
- Preview grid: `repeat(auto-fill, minmax(80px, 1fr))`, gap 8px
- Each preview: 80×80, `--radius`, `--border`, relative position with remove button (red 18px circle)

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
grid-template-columns: repeat(auto-fill, minmax(220px, 1fr));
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
    display: flex;
    gap: 8px;
    margin-bottom: 14px;
}
.filter-bar {
    display: flex;
    gap: 10px;
    margin-bottom: 14px;
    flex-wrap: wrap;
    align-items: center;
}
```

---

## 8. Animations

| Name       | Duration | Easing  | Usage                  |
|------------|----------|---------|------------------------|
| `spin`     | 0.6s     | linear  | Loading spinners       |
| `slideIn`  | 0.25s    | ease    | Toast notifications    |
| `fadeIn`   | 0.15s    | ease    | Modal overlay          |
| `slideUp`  | 0.2s     | ease    | Modal panel            |
| `tl-pulse` | 2s       | ease-in-out | Active timeline dot |
| `tl-fadeIn`| 0.2s     | ease    | Timeline detail toggle |

---

## 9. Responsive Breakpoints

| Breakpoint | Changes                                                                 |
|------------|-------------------------------------------------------------------------|
| ≤1024px    | `main` padding → 20px, `detail-grid` → 1 column                         |
| ≤768px     | Sidebar hidden, `main` padding → 16px, stats → 2 cols, `form-row` → 1 col, section-header → column |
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
- `fill: none`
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

The app defines these icon SVGs (used in `app.js`):

| Icon Name      | Visual                     | Usage                    |
|----------------|----------------------------|--------------------------|
| `dashboard`    | 4-grid squares             | Dashboard nav            |
| `transactions` | arrow-left/right swap      | Transactions nav         |
| `wallet`       | card/wallet                | Wallet nav               |
| `disputes`     | balance-scale               | Disputes nav             |
| `notifications`| bell                       | Notifications nav        |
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
| `eyeOff`       | eye with slash             | Password hide            |
| `check`        | checkmark                  | Confirmations            |
| `copy`         | two overlapping squares    | Copy to clipboard        |
| `external`     | arrow out of box           | External links           |
| `menu`         | hamburger                  | Mobile menu              |

---

## 13. Regeneration Checklist

If the CSS is lost or corrupted, use this file to:

1. ✅ Rebuild all `:root` CSS custom properties from §2
2. ✅ Rebuild base reset and typography from §2-3
3. ✅ Rebuild component classes for: buttons, cards, stat cards, badges, tables, modals, forms, toasts, pagination, timeline, empty states, alerts, search/filter bars, tabs
4. ✅ Rebuild layout patterns: sidebar, main content, login page, stats grid, form grids
5. ✅ Rebuild animations from §8
6. ✅ Rebuild responsive breakpoints from §9
7. ✅ Rebuild scrollbar from §10
8. ✅ Rebuild icon SVGs from §12
9. ✅ Rebuild special components: Party Profile Card (§5.16), Role Switch Button (§5.17), Payment Link Preview (§5.18), Verify Link Area (§5.19), Profile Page (§5.20), Registration Step Header (§5.21), KYC Score Card (§5.22), Image Upload Area (§5.23)
10. ✅ Rebuild JavaScript helpers from §15 (statusBadge, friendlyStatus, displayTxnStatus, parseDescription, modal helpers)

---

## 14. Key Visual Identity Markers

- Dark background: `#080c18` not pure black
- Indigo accent (role-adaptive to blue/green)
- Gold accent variants used only in admin (see admin design system)
- No gradients on surface backgrounds — use flat colors with tinted shadows
- Comfortaa font family throughout
- Pill-shaped badges (12px radius)
- Consistent 8-12px corner radius on all containers
- Thin 1px borders, never 0px
- Scale-down press effect on buttons
- Blur backdrop on modals

---

## 15. JavaScript Helpers (from app.js)

These function signatures and behaviors must be preserved for the app to function:

| Function | Signature | Purpose |
|----------|-----------|---------|
| `statusBadge(s, label?)` | `(string, string?) => string` | Returns HTML badge `<span>` with color and dot |
| `friendlyStatus(s)` | `(string) => string` | Maps internal statuses to user-friendly labels |
| `displayTxnStatus(t, delivery)` | `(txn, delivery) => string` | Returns 'Dispatched' for Funded/InProgress txns with delivery |
| `parseDescription(desc)` | `(string) => {category, text, shortText}` | Parses `[Category] Description — short` format |
| `formatMoney(amount, currency)` | `(number, string) => string` | Formats as `NGN 50,000.00` |
| `formatDate(d)` | `(string) => string` | Formats as `Jul 29, 2026` |
| `formatDateTime(d)` | `(string) => string` | Formats as `Jul 29, 2:30 PM` |
| `openModal(width, content)` | `(number, string) => void` | Creates modal overlay + panel |
| `closeModal()` | `() => void` | Removes modal overlay |
| `goPage(p)` | `(number) => void` | Sets state.page and refreshes |
| `toast(msg, type)` | `(string, string) => void` | Shows auto-dismissing notification |

---

## 16. Differences from Admin Portal

| Feature | Web App | Admin Portal |
|---------|---------|--------------|
| Accent color | Indigo `#818cf8` | Gold `#F5A623` |
| Accent adaptivity | Buyer/Seller role-responsive | Fixed (gold) |
| Primary button bg | `--theme-accent-dark` | `--accent` (gold) |
| Selection text color | White on accent | Dark (#121212) on gold |
| Login glow | Indigo radial gradient | Gold radial gradient |
| Sidebar style | User avatar + switch role | Environment banner + refresh row |
| Charts support | None | Canvas charts with tabs |
| Config management | None | Full config CRUD UI |
| Toggle switches | None | Custom toggle component |
| Loader top color | `--theme-accent` (indigo/blue/green) | `--accent` (gold) |

---

## 17. Differences from Mobile App

| Feature | Web App | Mobile App |
|---------|---------|------------|
| Accent color | Indigo `#818cf8` | Gold `#d4af37` (matches admin) |
| Background | `#080c18` | `#000` (pure black for OLED) |
| Card surfaces | `--bg-card` (#0f1525) | `#0d1117` / `#161b22` |
| Borders | `#1e2a45` | `#30363d` |
| Typography | Comfortaa | Comfortaa (custom RN fonts) |
| Theme support | Dark only (adaptive accent) | Full light/dark toggle |
| Role switching | Buyer/Seller in sidebar | No role switching |

