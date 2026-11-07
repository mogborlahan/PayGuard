# PayGuard — Unified Brand Guidelines

> **Version:** 1.1
> **Covers:** Web User App, Admin Portal, Mobile App
> **Last updated:** September 14, 2026 (Gibed brand font + lowercase logo rebrand)

---

## 1. Brand Essence

PayGuard is a fintech escrow platform

> **Note:** The mobile app's gold accent (`#d4af37`) and the admin portal's gold accent (`#F5A623`) are intentionally different shades. The mobile uses a slightly richer, deeper gold optimized for OLED displays, while the admin uses a brighter gold for maximum visibility on dashboard screens.

PayGuard is a fintech escrow platform that enables secure peer-to-peer transactions with trust scoring, delivery tracking, and dispute resolution. The brand communicates:

- **Trust** — through deep navy blues and structured visual hierarchy
- **Security** — via gold accents (authority) and indigo accents (trust)
- **Premium** — through intentional spacing, restrained color, and Comfortaa typography
- **Control** — with admin gold signaling oversight and monitoring

---

## 2. Logo Usage

**Canonical logo files** (repository root — use these everywhere; never recreate the mark by hand):

| File | Purpose |
|------|---------|
| `PayGuard_Logo.svg` | **Canonical** logo — lowercase `pg` in Gibed on a gold circle (`#F5A623`) |
| `PayGuard_Logo_MobileGold.svg` | Mobile/OLED variant (`#d4af37`) — identical geometry, only the gold differs |
| `PayGuard_Logo_Favicon.svg` | 64×64 favicon — the mark fills more of the circle so it stays legible at 16–32px |

<img src="../../PayGuard_Logo.svg" alt="PayGuard canonical logo" width="140"> <img src="../../PayGuard_Logo_MobileGold.svg" alt="PayGuard mobile-gold variant" width="140"> <img src="../../PayGuard_Logo_Favicon.svg" alt="PayGuard favicon variant" width="70">

> Each app ships a copy as `favicon.svg` beside its `index.html` (Web `/app`, Admin `/admin`, AdminReact `/admin-react` + Vite `public/`); the landing site reuses `site/assets/payguard-logo.svg`; the Expo app icon is `src/PayGuard.Mobile/assets/icon.png`.

### 2.1 Primary Logo Mark

The PayGuard logo consists of the lowercase lettermark "pg" rendered in a rounded square:
- Dimensions: 32x32 (sidebar/web), 40x40 (login card), 80x80 (mobile profile)
- Background: accent color (varies by app)
- **Typeface: Gibed** (brand display font) — always lowercase, weight 400 (Gibed ships a single weight; never synthesize bold)
- Text color: white on gold (web app), `#121212` on gold (admin), black on gold (mobile)

### 2.2 Wordmark

The wordmark is lowercase **"payguard"** in Gibed, set beside or below the mark:
- Never render the wordmark in Comfortaa or any system font
- Letter-spacing 0.01em (slightly positive — the display font is tight by design)
- CSS `text-transform: lowercase` is applied as a safety net; source text should already be lowercase
- Optional sub-label (e.g. `payguard <small>admin</small>` / `<small>test app</small>`) renders muted at ~50% of wordmark size

### 2.3 Logo Placement

| Location    | Web App                  | Admin Portal             | Mobile                  |
|-------------|--------------------------|--------------------------|-------------------------|
| Top-left    | pg icon + "payguard"     | pg icon + "payguard" (Admin React) | None (nav header)       |
| Login page  | pg icon + "payguard"     | pg icon + "payguard admin" | App icon (native)       |
| Badge       | "v2" in accent-light     | None                     | None                    |

### 2.4 Clear Space

Minimum clear space around the logo: 8px on all sides. Logo should never be rotated, recolored, or distorted.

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
| Web App  | `#818cf8` | Indigo — fintech trust         |
| Web Admin| `#F5A623` | Gold — authority & oversight   |
| Mobile   | `#d4af37` | Gold — complementary tone to admin `#F5A623` |

### 3.3 Shared Semantic Palette

These colors are identical across all three platforms:

| Token     | Hex       | Usage                              |
|-----------|-----------|------------------------------------|
| Success   | `#22c55e` | Released, Completed, Verified      |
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

1. **Never use pure white** (`#ffffff`) as a background — surfaces should never be flat white
2. **Never use pure black** (`#000000`) as text on dark theme — use `#f0f4fc`
3. **Semantic colors** should always use their 10% opacity variant for backgrounds
4. **Accent glow** never exceeds 18% opacity
5. **Text on accent** must maintain WCAG AA contrast — white on indigo, `#121212` on gold

---

## 4. Typography

### 4.1 Brand / Display Font

**Gibed** — geometric sans-serif logo font, used exclusively for the logo mark and wordmark across all platforms. Lowercase only; single weight (400). Self-hosted — never loaded from a CDN.

```css
/* Web / Admin */
@font-face {
    font-family: 'Gibed';
    font-weight: 400;
    src: url('fonts/gibed.otf') format('opentype');
}
font-family: 'Gibed', 'Comfortaa', sans-serif;

/* Mobile (React Native) */
brand: 'Gibed-Regular'  /* assets/fonts/Gibed-Regular.otf via expo-font */
```

Master file: `design system/gibed-font/gibed.otf`. Bundled copies live in each app's font directory — keep them in sync when the master is updated. Gibed is a commercial typeface (Envato); verify the license covers app bundling before shipping.

### 4.2 Primary Font

**Comfortaa** — Rounded geometric sans-serif, warm and approachable yet premium. All text *except* the logo.

### 4.3 Monospace Font

**JetBrains Mono** — for code, references, and financial amounts.

```css
font-family: 'JetBrains Mono', 'SF Mono', 'Fira Code', monospace;
```

### 4.4 Type Scale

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

### 4.5 Typography Rules

1. Uppercase text should use `letter-spacing` for readability
2. Negative `letter-spacing` only for heading weights (700+), never for body text
3. Monospace for: reference IDs, financial amounts, configuration keys, code
4. Line-height: 1.5 (web), 1.4-1.6 (mobile native)
5. **Gibed never takes a weight above 400 and never applies negative letter-spacing** — it is a single-weight display face; synthetic bolding distorts it
6. **Gibed is reserved for brand surfaces** (logo mark, wordmark, favicon); never use it for headings, buttons, or body text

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

- Overlay: `rgba(0,0,0,0.7)` with `backdrop-filter: blur(6px)`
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

- Line icons (outline style, no fills)
- `stroke-width: 2` (default), 1.5 (large/decorative)
- `stroke-linecap: round`
- `stroke-linejoin: round`
- `fill: none`
- Viewbox: standard 24x24

### 7.2 Standard Icon Set

The following icons are shared across platforms (SVG-based on web, emoji or custom images on mobile):

dashboard, transactions, wallet, disputes, notifications, settings, logout, kyc, search, plus-circle, dollar-sign, refresh, eye, check-circle, x-circle, shield, flag, lock, upload, users, clock, alert-triangle, trending-up, trending-down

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
- Accent-colored text on surface: minimum WCAG AA verified

### 11.2 Touch Targets (Mobile)

- Minimum touch target: 44x44 points (iOS HIG)
- PayGuard minimum: 48px for interactive elements

### 11.3 Focus Indicators

- Web: 3px accent glow ring on focused elements
- Mobile: OS-native focus handling

---

## 12. Platform-Specific Variations

### 12.1 Web User App

- Accent: Indigo `#818cf8`
- Role-adaptive theme (Buyer=blue, Seller=green)
- Dark mode only
- Desktop-first with responsive sidebar

### 12.2 Admin Portal

- Accent: Gold `#F5A623`
- Dark mode only
- Environment banner (production/staging/development)
- Chart.js integration for analytics
- Config management UI

### 12.3 Mobile App

- Accent: Gold `#d4af37`
- Full light/dark theme support
- Pure black background (`#000`) for OLED
- Bottom tab navigation
- Native push notifications via SignalR

---

## 13. Writing Style

### 13.1 Voice

- Professional but approachable
- Clear and direct — no jargon
- Use active voice: "Complete your identity verification" not "Identity verification should be completed"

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
  PayGuard.AdminWeb/src/
    styles/admin.css — Admin design tokens + component styles
    views/           — Admin console views (React/TS)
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
| Web      | `design system/PAYGARD_DESIGN_SYSTEM_WEB.md`      | `app.css`                 |
| Admin    | `design system/PAYGARD_DESIGN_SYSTEM_ADMIN.md`    | `admin.css`               |
| Mobile   | `design system/PAYGARD_DESIGN_SYSTEM_MOBILE.md`   | `theme/index.ts`          |

Each file contains complete regeneration instructions and a checklist.
