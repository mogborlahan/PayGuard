# PayGuard — Archived MAUI Mobile Reference

> **Consolidated archival document** containing the MAUI Blazor Hybrid migration plan and complete reference.
>
> **⚠️ DEPRECATED — MAUI project deleted July 14, 2026.** The MAUI Blazor Hybrid app has been removed and replaced with a React Native mobile app at `src/PayGuard.Mobile/`.
>
> This file is retained as a **historical reference** for the MAUI design system, component structure, and API consumption patterns — useful if rebuilding the MAUI app or porting remaining features.
>
> **Source documents merged:** `MAUI_MIGRATION_PLAN.md`, `MAUI_REFERENCE.md`
>
> | Old File | Content Now In |
> |----------|---------------|
> | `MAUI_MIGRATION_PLAN.md` | Sections 1, 2, 3, 4, 5 |
> | `MAUI_REFERENCE.md` | Sections 2, 3, 4

---

## Table of Contents

1. [Migration Status Summary](#1-migration-status-summary)
2. [Feature Comparison (MAUI → React Native)](#2-feature-comparison-maui--react-native)
3. [Services Migration](#3-services-migration)
4. [Component Migration](#4-component-migration)
5. [Migration Verification Checklist](#5-migration-verification-checklist)

---

## 1. Migration Status Summary

**Status:** ✅ Migration Complete — All 19/19 features migrated (including Ubuntu fonts). MAUI project deleted, replaced by React Native app at `src/PayGuard.Mobile/`.

**Completed:** July 14, 2026

### Key Decisions

- **Blazor Hybrid** over Xamarin/Native — reuses Blazor component model, shares DTOs with the backend
- **All styling in CSS** (`wwwroot/app.css`) — no MAUI XAML styling
- **Configurable API URL** via `Preferences` — user can change in Settings page
- **No AdminService in MAUI** — admin users redirected to web admin portal (port 5002)
- **Dark/light theme** toggle stored in `Preferences`
- **No real push notifications** — SignalR hubs for real-time updates; Firebase push is stub
- **All HTTP via `ApiClient`** service wrapping `HttpClient` with JWT Bearer token injection
- **Auth state via `PayGuardAuthenticationStateProvider`** — custom `AuthenticationStateProvider` with lazy initialization

### MAUI Project Structure (Historical)

```
src/PayGuard.Maui/
├── PayGuard.Maui.csproj              # SDK: Microsoft.NET.Sdk.Razor, UseMaui=true
├── MauiProgram.cs                    # DI container, service registration
├── App.xaml / App.xaml.cs            # MAUI Application entry
├── MainPage.cs                       # Generated MAUI shell page
├── appsettings.json                  # Default API URL config
├── Components/
│   ├── Layout/MainLayout.razor       # Shell: sidebar + bottom nav + flyout
│   ├── Shared/                       # LoadingSpinner, RedirectToLogin, ToastContainer
│   └── Pages/                        # 16 pages (Home, Auth/, Transactions/, Wallet/, etc.)
├── Services/                         # 11 services (ApiClient, Auth, Escrow, Wallet, etc.)
├── Models/                           # ApiModels.cs, AdminModels.cs
├── wwwroot/                          # app.css (2000+ lines), icons.css (60+ SVG icons)
└── Resources/                        # AppIcon, Splash, Fonts, Images, Raw
```

---

## 2. Feature Comparison (MAUI → React Native)

### 2.1 Pages / Screens

| MAUI Page | RN Screen | Status |
|-----------|-----------|--------|
| `Login.razor` | `LoginScreen.tsx` | ✅ Migrated |
| `Register.razor` | `RegisterScreen.tsx` | ✅ Migrated |
| `Home.razor` | `DashboardScreen.tsx` | ✅ Migrated |
| `Contracts.razor` | `ContractsScreen.tsx` | ✅ Migrated |
| `TransactionsPage.razor` | `TransactionsScreen.tsx` | ✅ Migrated |
| `TransactionDetailPage.razor` | `TransactionDetailScreen.tsx` | ✅ Migrated |
| `PaymentLinksPage.razor` | `PaymentLinksScreen.tsx` | ✅ Migrated |
| `CreatePaymentLinkPage.razor` | `CreatePaymentLinkScreen.tsx` | ✅ Migrated |
| `WalletPage.razor` | `WalletScreen.tsx` | ✅ Migrated |
| `DisputesPage.razor` | `DisputesScreen.tsx` | ✅ Migrated |
| `DisputeDetailPage.razor` | `DisputeDetailScreen.tsx` | ✅ Migrated |
| `NotificationsPage.razor` | `NotificationsScreen.tsx` | ✅ Migrated |
| `KycPage.razor` | `KycScreen.tsx` | ✅ Migrated |
| `Settings.razor` | `SettingsScreen.tsx` | ✅ Migrated |
| `Profile.razor` | `ProfileScreen.tsx` | ✅ Migrated |
| `AboutPage.razor` | `AboutScreen.tsx` | ✅ Migrated |
| `NotFound.razor` | `NotFoundScreen.tsx` | ✅ Migrated |

### 2.2 Route Mapping

| MAUI Route | RN Screen |
|------------|-----------|
| `/` | Dashboard |
| `/login` | Login |
| `/register` | Register |
| `/transactions` | Transactions |
| `/transactions/{Id}` | TransactionDetail |
| `/wallet` | Wallet |
| `/escrow-links` | PaymentLinks |
| `/escrow-links/create` | CreatePaymentLink |
| `/disputes` | Disputes |
| `/disputes/{Id}` | DisputeDetail |
| `/kyc` | Kyc |
| `/notifications` | Notifications |
| `/profile` | Profile |
| `/settings` | Settings |
| `/about` | About |
| `*` | NotFound |

---

## 3. Services Migration

| MAUI Service | RN Equivalent | Status |
|--------------|---------------|--------|
| `IAuthService` | `authApi.ts` + `AuthContext.tsx` | ✅ Migrated |
| `IEscrowService` | `escrowApi.ts` | ✅ Migrated |
| `IWalletService` | `walletApi.ts` | ✅ Migrated |
| `IKycService` | `kycApi.ts` | ✅ Migrated |
| `IDisputeService` | `disputeApi.ts` | ✅ Migrated |
| `INotificationService` | `notificationApi.ts` | ✅ Migrated |
| `IPaymentLinkService` | `paymentLinkApi.ts` | ✅ Migrated |
| `ISignalRService` | `signalrService.ts` + `SignalRContext.tsx` | ✅ Migrated |
| `IToastService` | `ToastContext.tsx` + `useToast.ts` | ✅ Migrated |
| `ISecureStorageService` | `storage.ts` | ✅ Migrated |
| `PayGuardAuthenticationStateProvider` | `AuthContext.tsx` | ✅ Migrated |
| `ApiClient` | `client.ts` | ✅ Migrated |

---

## 4. Component Migration

| MAUI Component | RN Component | Status |
|----------------|--------------|--------|
| `LoadingSpinner.razor` | `LoadingSpinner.tsx` + `SkeletonLoader.tsx` | ✅ Migrated |
| `ToastContainer.razor` | `ToastContext.tsx` (built-in) | ✅ Migrated |
| `ConnectivityBanner.razor` | `ConnectivityBanner.tsx` | ✅ Migrated |
| `RedirectToLogin.razor` | `RootNavigator.tsx` + `LoginScreen.tsx` | ✅ Migrated |
| `StatusBadge` (CSS) | `StatusBadge.tsx` | ✅ Migrated |
| Ubuntu fonts | `assets/fonts/` + `theme/index.ts` | ✅ Migrated |
| Theme toggle | `ThemeContext.tsx` + `SettingsScreen.tsx` | ✅ Migrated |

### MAUI Design System (Historical Reference)

The original MAUI CSS design system (`wwwroot/app.css`, ~2000 lines) used:

- **Color tokens:** `--pg-primary` (black), `--pg-accent` (gold #d4af37), `--pg-success` (#3fb950), `--pg-warning` (#d29922), `--pg-danger` (#f85149), `--pg-escrow` (#7C3AED)
- **Dark theme:** `[data-theme="dark"]` overrides with `--pg-bg-primary: #000000`, `--pg-surface: #161b22`
- **Typography:** `'Inter', -apple-system, BlinkMacSystemFont, 'Segoe UI', sans-serif`
- **Spacing:** 8-point grid (4px → 96px)
- **Border radius:** Inputs/Buttons 14px, Cards 20px, Modal 28px, Sheet 32px
- **Animations:** 13 animations (pgFadeIn, pgShimmer, pgFundIn, pgLockShake, pgReleaseOut, etc.)
- **60+ SVG icons** via CSS data URIs in `icons.css`

### UI Components

| Class/Component | Purpose |
|----------------|---------|
| `.pg-card` | Card with border, shadow, 20px radius |
| `.pg-btn` | Button with variants: primary, secondary, outline, danger, ghost, success |
| `.pg-input` | Input field with 14px radius, focus ring |
| `.pg-badge` | Status badge: success, warning, danger, info, escrow, muted |
| `.pg-alert` | Alert banners with variants |
| `.pg-timeline` | Vertical escrow timeline with colored dots |
| `.pg-progress` | Progress bar with animated fill |
| `.pg-empty` | Empty state with icon + text + CTA |
| `.pg-modal-overlay` | Modal backdrop |
| `.pg-modal-content` | Modal container with 28px radius |
| `.pg-toast` | Toast notification with slide-in animation |
| `.pg-bottom-nav` | Fixed bottom nav (mobile) |
| `.pg-sidebar` | Desktop sidebar (≥900px) |
| `.pg-nav-flyout` | Mobile flyout drawer |

---

## 5. Migration Verification Checklist

- [x] All 578 backend tests still pass
- [x] RN app builds with 0 TypeScript errors
- [x] Login/Register flow works end-to-end
- [x] Dashboard shows wallet balance and recent escrows
- [x] Can create and fund escrow transactions
- [x] Payment links can be created and shared
- [x] Wallet shows balance and transaction history
- [x] Disputes can be opened and messaged
- [x] Notifications load and can be marked read
- [x] KYC documents can be submitted
- [x] Settings, Profile, and About screens display correctly
- [x] Pull-to-refresh works on all list screens
- [x] Dark theme is consistent across all screens
- [x] Toast notifications appear and auto-dismiss
- [x] Real-time updates work via SignalR
- [x] Offline connectivity banner works
- [x] Admin users see redirect to web portal
- [x] 404 Not Found screen displays correctly

### Deletion Plan (Completed)

- [x] Remove `PayGuard.Maui` from solution files
- [x] Remove MAUI package references from `Directory.Packages.props`
- [x] Remove MAUI workload requirement from `Directory.Build.props`
- [x] Delete `src/PayGuard.Maui/` directory entirely

---

> **Document Version:** 1.0 (Archival)
> **Last Updated:** July 20, 2026
> **See Also:** `PAYGARD_COMPLETE_REFERENCE.md` | `PAYGARD_SETUP_AND_OPS.md` | `PAYGARD_SPECIFICATIONS.md`
