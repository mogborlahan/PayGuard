# PayGuard Mobile App — Design System

> **Version:** 1.1
> **Source:** `src/PayGuard.Mobile/src/theme/index.ts`, components, screens
> **Last synced:** July 29, 2026
> **Regenerate from this file if theme is lost or corrupted.**

---

## 1. Design Philosophy

Mobile companion to the web app, sharing the same fintech dark aesthetic adapted for native iOS/Android. Deep navy backgrounds (`#080c18`), gold accent (complementary to admin portal's gold), Comfortaa typography via custom fonts, and React Native's SafeAreaView for edge-to-edge feel.

**Key differences from web:** Gold accent (`#d4af37`) matching the admin portal rather than the user web app's indigo. Full light/dark theme support. Touch-optimized interaction targets (min 48px).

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
    bg: '#f8fafc', bgSecondary: '#f1f5f9', surface: '#ffffff',
    surfaceHover: '#f8fafc', border: '#e2e8f0', borderLight: '#f1f5f9',
    text: '#0f172a', textSecondary: '#475569', textMuted: '#6b7280',
    textInverse: '#ffffff',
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
brand:   'Gibed-Regular'  (logo mark + wordmark only)
```

**Brand font:** Gibed (`assets/fonts/Gibed-Regular.otf`), registered in `app.json` (expo-font plugin) and loaded in `App.tsx` via `useFonts`. Exposed as `FontFamily.brand`. Used exclusively for the lowercase `pg` logo mark and `payguard` wordmark (Login, Register, About, AcceptanceContract screens). Weight 400 only — never pair with `fontWeight` > '400' (synthetic bolding distorts the single-weight display face). Master copy: `design system/gibed-font/gibed.otf`.

### 5.2 Font Size Scale

```typescript
xs:12, sm:13, md:14, lg:15, xl:16, '2xl':18, '3xl':20, '4xl':24, '5xl':28, '6xl':32, '7xl':40
```

---

## 6. Shadow Presets

```typescript
sm: { shadowColor: '#080c18', offset: {0,2}, opacity:0.15, radius:8, elevation:2 }
md: { shadowColor: '#080c18', offset: {0,6}, opacity:0.20, radius:24, elevation:4 }
lg: { shadowColor: '#080c18', offset: {0,12}, opacity:0.30, radius:40, elevation:8 }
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
| InTransit, DispatchConfirmed    | `accentLight`   | `accent` (gold) |
| Delivered                       | `escrowLight`   | `escrow`        |
| Released, Completed, Verified   | `successLight`  | `success`       |
| Cancelled, Rejected, Dismissed, DeliveryLocked, DeliveryOverdue | `dangerLight` | `danger` |
| Open, UnderReview               | `warningLight`  | `warning`       |
| Resolved                        | `successLight`  | `success`       |
| Default                         | `accentLight`   | `dark.textSecondary` |

Pill shape (`Radius.pill`), font 12px (sm)/11px (xs), weight 700, letter-spacing 0.2.

**Delivery IVR code flow (6+6):** dispatch mints one 12-digit code split 6+6. The seller's handoff call announces the first 6 digits (seller enters → Dispatch); the buyer's **Rider Arrived** call announces the last 6 digits (buyer enters → Package Received). The app only shows the half for the active leg (`sellerPin` / `buyerPin`); the full code is stored hashed (`FullCodeHash`) and that hash is **never sent to the device** — `DeliveryRecordDetailResult` does not project it. Mock mode fixes both halves to `111111`.

> **The code entry screens must never show the expected code.** Both `DispatchCodeCard` and the buyer `DeliveryCodeCard` previously rendered an "Expected code: \<pin\>" row immediately above the input, using the `codeHintRow` / `codeHintValue` styles. That made the verification a formality — the user was handed the digits the system then asked them to prove they had received out-of-band, so the attempt counters, the 3-strike lockout and the caller-ID binding could never fire. The code entry card now states that PayGuard does not show the code and asks for the digits the rider read aloud (`dispatchCodeHint` + `dispatchCodeAssurance`; the `codeHint*` styles were deleted). (Removed 2026-09-26, `DD-T02`.)

> **A handoff photo is required for every dispatch type, `FormalCourier` included.** The dispatch form used to hide the requirement for formal courier, on the reasoning that the courier's own tracking record made the photo redundant. It does not: a tracking number proves a parcel moved between sorting hubs, not that the person who received it is holding the item that was sold, so a courier dispatch filed without a photo left *"this buyer received this item"* as a claim nothing could contradict — and the confirmation step trusts that claim. The field is therefore unconditionally required and must not be re-gated on dispatch type. `FormalCourier` additionally requires the tracking code, so the record carries two independent evidence items. Enforced fail-closed in `DeliveryRecord.SubmitDispatch` and `DeliveryService.SubmitDispatchAsync`; the mobile form validates locally first. Do not reintroduce a `photoRequired = dispatchType !== 'FormalCourier'` branch here. (2026-09-28, `DD-T29` / DEC-4.)

### 7.2 LoadingSpinner

File: `src/PayGuard.Mobile/src/components/LoadingSpinner.tsx`

```typescript
Props: { message?: string; size?: 'small' | 'large' }
```

Full-screen centered. ActivityIndicator in `Colors.accent` (gold). Optional message at 14px, `light.textSecondary`.

### 7.3 EmptyState

File: `src/PayGuard.Mobile/src/components/EmptyState.tsx`

```typescript
Props: { icon?: string; title: string; message?: string; actionLabel?: string; onAction?: () => void }
```

Centered, full screen. Icon 48px at 0.5 opacity. Title 20px (3xl), weight 600. Action button: gold bg, `Radius.lg`.

### 7.4 SkeletonLoader

File: `src/PayGuard.Mobile/src/components/SkeletonLoader.tsx`

Title skeleton: 22px high, 70% width, `#0d1117` bg. Card skeleton: 120px high, `Radius.xl`, inner lines at `#1c2333`.

### 7.5 ConnectivityBanner

File: `src/PayGuard.Mobile/src/components/ConnectivityBanner.tsx`

Two variants:

**ConnectivityBanner (auto):** Uses `useConnectivity` hook. Returns null when online.

**OfflineBanner (manual):** Props `{ offline: boolean; onRetry?: () => void }`

Styling:
```
flexDirection: 'row', alignItems: 'center'
backgroundColor: 'rgba(210,153,34,0.15)'     // Amber tint at 15%
borderBottomWidth: 1, borderBottomColor: 'rgba(210,153,34,0.3)'
paddingVertical: 8, paddingHorizontal: 16
Empty icon placeholder (14px font size, empty `<Text>` element — placeholder for future icon)
Text: flex:1, 13px, colors.warning, fontWeight 500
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
- Expandable on tap to show affected aspects list
- Dismiss button (x) in top-right with 200ms fade-out

**Styling:**
```
backgroundColor: '#7C3AED'                    // Purple — signals urgency
borderBottomLeftRadius: 16, borderBottomRightRadius: 16
shadowColor: '#7C3AED', offset: {0,4}, opacity: 0.3, radius: 8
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
Props: { deliveredAt: string|null; timelineDays?: number; createdAt: string|null; status: string }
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
- TimeBlock: 56px min width, centered, `rgba(0,0,0,0.3)` bg, 1px border, 24px bold tabular-nums

**Styling:**
```
Container: borderWidth 1, borderRadius xl, padding lg, marginBottom lg
Label: 10px, weight 700, letterSpacing 1.5, uppercase
Timer row: flexDirection row, alignItems center, justifyContent center, gap xs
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
[Trust Profile Badge]         — stacked circles + tier info
[+New Escrow] [Create Link]   — gold primary + outlined secondary
[Overview]                    — 4 stat cards in 2x2 grid
[Money in Escrow][Active]
[Pending]     [Completed]
[Recent Escrows]              — list of transaction cards
```

**Transaction card:** `#161b22` bg, `#30363d` border, `Radius.xl`, 16px padding, reference + badge header row, amount (18px), description, date + timeline.

### 7.9 Transactions Screen

File: `src/PayGuard.Mobile/src/screens/transactions/TransactionsScreen.tsx`

**Layout:** Back button, title + [+New] button, search bar, horizontal filter tabs, transaction list.

Filter tabs: All, Pending, Funded, InProgress, Delivered, Released, Cancelled

Tab styling: pill shape (`Radius.pill`), 1.5px `#30363d` border, gold active bg with white text.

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
    - More (Contracts, PaymentLinks, Kyc, Notifications, Settings, Profile, TrustScore, About)
```

---

## 9. TypeScript Types

All types defined in `src/PayGuard.Mobile/src/types/index.ts`:

| Type | Purpose |
|------|---------|
| `UserInfo` | Authenticated user data |
| `LoginResponse` | JWT + user profile from login |
| `RegisterStep1Request` through `RegisterStep4SetupCredentials` | Registration flow |
| `TransactionResult` | Transaction list item |
| `TransactionDetail` | Full transaction with events |
| `TransactionEvent` | Status change event in timeline |
| `CreateTransactionRequest` | New escrow creation |
| `DisputeResult` | Dispute with evidence + messages |
| `NotificationResult` | Notification record |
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

Default: dark theme. Toggle available. Colors returned are either `Colors.dark` or `Colors.light`.

---

## 11. API Client

File: `src/PayGuard.Mobile/src/api/client.ts`

Configurable base URL, JWT token from auth context as Bearer header, RESTful endpoints.

**Modules:**
- `src/PayGuard.Mobile/src/api/auth.ts` — Authentication endpoints
- `src/PayGuard.Mobile/src/api/escrow.ts` — Transaction CRUD
- `src/PayGuard.Mobile/src/api/dispute.ts` — Dispute management
- `src/PayGuard.Mobile/src/api/kyc.ts` — KYC operations
- `src/PayGuard.Mobile/src/api/notification.ts` — Notification management
- `src/PayGuard.Mobile/src/api/paymentLink.ts` — Payment links
- `src/PayGuard.Mobile/src/api/trustScore.ts` — Trust score queries

---

## 12. Hooks

### 12.1 useConnectivity

File: `src/PayGuard.Mobile/src/hooks/useConnectivity.ts`

```typescript
function useConnectivity(): boolean
```

Uses `@react-native-community/netinfo` to monitor network state in real-time. Returns `true` when online. Used by `ConnectivityBanner`.

### 12.2 useToast

File: `src/PayGuard.Mobile/src/hooks/useToast.ts`

Re-exports `useToast` from `src/PayGuard.Mobile/src/context/ToastContext.tsx`. Provides app-wide toast notification functionality.

---

## 13. Utilities

### 13.1 parseDescription

File: `src/PayGuard.Mobile/src/utils/transaction.ts`

```typescript
interface ParsedDescription {
    category: string | null;
    text: string;
}
function parseDescription(desc: string | null | undefined): ParsedDescription
```

Extracts `[Category]` prefix from transaction descriptions. Format: `"[Electronics] Used iPhone 14"` returns `{ category: "Electronics", text: "Used iPhone 14" }`.

### 13.2 network

File: `src/PayGuard.Mobile/src/utils/network.ts`

Provides `getDefaultBaseUrl()` used by the API client and SignalR service. Configures the server base URL for mobile connections.

### 13.3 storage

File: `src/PayGuard.Mobile/src/utils/storage.ts`

SecureStorage wrapper for persisting tokens and API base URL. Used by SignalR service.

---

## 14. SignalR Service

File: `src/PayGuard.Mobile/src/services/signalrService.ts`

Singleton class `SignalRServiceClass` exported as `signalrService`.

**Channel:**
- Transaction Hub (`/hubs/transaction`) — `TransactionStatusChanged` events, `ForceDisconnect` events
- Notification Hub (`/hubs/notification`) — `NotificationReceived` events

**Callbacks:**
- `onTransactionStatusChanged: (transactionId, newStatus) => void`
- `onNotificationReceived: () => void`
- `onForceDisconnect: (message) => void`
- `onTransactionConnected / onTransactionDisconnected`
- `onNotificationConnected / onNotificationDisconnected`

**Methods:**
- `init()` — Loads stored base URL
- `startTransactionConnection()` — Connects to transaction hub
- `joinTransactionGroup(transactionId)` — Subscribe to specific txn updates
- `leaveTransactionGroup(transactionId)` — Unsubscribe
- `startNotificationConnection(accessToken, userId)` — Connects to notification hub with auth
- `dispose()` — Clean up all connections

**Reconnect:** Automatic with backoff [0, 2000, 5000, 10000, 30000] ms. Fallback to 5s timer.

---

## 15. Key Visual Identity Markers

- Pure black background (`#000`) on mobile vs `#080c18` on web — OLED optimization
- Gold accent (`#d4af37`) — complementing admin portal's `#F5A623`, distinctly different from web user app's indigo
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
10. Rebuild `ConnectivityBanner` + `OfflineBanner` components (7.5)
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
| Card surface  | `#0f1525`     | `#ffffff`     |
| Primary text  | `#f0f4fc`     | `#0f172a`     |
| Secondary text| `#8899b4`     | `#475569`     |
| Muted text    | `#7a8ba8`     | `#6b7280`     |
| Border        | `#1e2a45`     | `#e2e8f0`     |
| Light border  | `#2a3a5c`     | `#f1f5f9`     |
| Inverse text  | `#080c18`     | `#ffffff`     |
| Accent (gold) | `#d4af37`     | `#d4af37`     |

Semantic colors remain unchanged between themes.
