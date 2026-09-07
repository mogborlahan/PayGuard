# PayGuard Mobile — Impeccable Technical Audit (Re-run)

- **Target:** `src/PayGuard.Mobile` (React Native 0.86 / Expo 57, adaptive iOS + Android)
- **Date:** 2026-09-06 (re-run; supersedes the initial audit)
- **Method:** Source-level audit per the Impeccable `audit.native` playbook (no device build captured — simulator/hardware verification recommended downstream)
- **Scope:** 23 screens, 9 shared components, theme system, navigation, and app configuration

> Note: This was a source-level audit. It could not build/run the app or capture screenshots, so contrast/motion claims are code-based. The playbook recommends a simulator pass (`xcrun simctl` / `adb screencap`) in light + dark appearance and at large Dynamic Type.

## Audit Health Score

| # | Dimension | Score | Key Finding |
|---|-----------|-------|-------------|
| 1 | Accessibility | 3 | Strong a11y discipline app-wide (live regions, roles, reduce-motion); residual gaps in `EmptyState` action, `NotFoundScreen` CTA, color-only meaning |
| 2 | Performance | 3 | FlatList in 5 long lists; adaptive deadline cadence; residual `.map()` on Dashboard active transactions |
| 3 | Appearance & Theming | 2 | Solid tokens, but 25 hex + 56 rgba literals outside theme; status colors are theme-static; floating tab bar is dark-only |
| 4 | Platform Conformance | 2 | FAB navigation now formally documented (ADR-007); custom icons/sheets remain; no Android 15 edge-to-edge strategy |
| 5 | Adaptivity | 2 | Portrait-locked + tablet-excluded (documented); no font-scaling policy; un-scaled remote images |
| **Total** | | **12/20** | **Acceptable — significant work needed** (was 7/20) |

**Rating bands**: 18-20 Excellent (minor polish), 14-17 Good (address weak dimensions), 10-13 Acceptable (significant work needed), 6-9 Poor (major overhaul), 0-5 Critical (fundamental issues)

**Progress since initial audit: 7/20 → 12/20.** The P0 light-mode breakage and the P1 a11y/perf/theming/adapt items have been largely resolved: reduce-motion gates, dominant tokens, FlatList adoption, 44pt+ touch targets, per-environment-safe payment flows. The remaining gap is breadth of token cleanup, motion, and platform/adaptivity hardening.

## Platform Conformance Verdict — CONDITIONAL PASS

Reads as a **custom-designed app, not a ported website** — and the dominant deviation (custom floating gold FAB navigation) is now **formally documented** as a deliberate exemption in `docs/adr/ADR-007-Mobile-Navigation-Model.md`, which the initial audit explicitly asked for ("formally document the floating-FAB exemption… then implement consistently").

- **Custom navigation is the flagship deviation.** The iOS tab bar and Android nav bar are both replaced by a floating gold FAB cluster (bottom-right) that expands into menu chips (`src/navigation/MainTabs.tsx:161` `FloatingTabBar`). 4 top-level sections exist (Home / Transactions / Disputes / More). This now has a documented rationale, but it still violates the Material rule that a FAB carries a single primary action, and iOS users get no system tab bar. Deliberate + documented ≠ platform-conformant; it remains the highest-weight conformance deviation.
- **Icon drift:** bespoke stroke-based SVG set (`src/icons.tsx`) instead of SF Symbols / Material Symbols — consistent within the app, off-platform on both OSes.
- **Deliberate modality:** modals are hand-rolled bottom sheets/dimmed overlays rather than system sheets/action sheets/dialogs — now accessibly wired (`TransactionTimelineModal`, `NoticeContext`), but still custom chrome.
- **What's preserved:** edge-swipe back is not disabled (native-stack); Android back uses `backBehavior="history"`; keyboard handling in auth guards with `Platform.OS`; `hitSlop`/`TouchSlop.compact` used for touch targets.

## Executive Summary

- **Audit Health Score: 12/20 (Acceptable)** — up from 7/20
- **Issues found (re-run): 0 P0 / 4 P1 / 8 P2 / 3 P3**
- **Top findings:**
  1. **P1 — Dashboard's active-transactions list is still `ScrollView` + `.map()`** (`DashboardScreen.tsx:331,474`) — the one high-traffic list not virtualized.
  2. **P1 — Android 15+ edge-to-edge is unhandled**: no `edgeToEdgeEnabled`, no `react-native-edge-to-edge`; `App.tsx:20` SafeAreaView covers top/bottom but horizontal insets are omitted.
  3. **P1 — Token system bypassed in pockets**: 25 hex + 56 rgba literals outside `theme/index.ts` (`TrustScoreScreen`, `TransactionDetailScreen`, `DashboardScreen`, `disputes/DisputeDetailScreen`, `ToastContext`).
  4. **P1 — No typographic scaling policy**: fixed `FontSize` tokens (11–40) with no `allowFontScaling` / `maxFontSizeMultiplier`; fixed-height 44pt controls will truncate under large system text.
- **Recommended next steps:** sweep remaining literal colors, virtualize the dashboard list, add an Android edge-to-edge + image-sizing pass, define a font-scaling policy, then re-audit.

## Detailed Findings by Severity

### P0 — Blocking

None in the re-run. The previous P0 (broken light mode) is resolved: `ThemeContext` persists + resolves light/dark palettes, `App.tsx` flips chrome, and the `Colors.dark.*` leakage is reduced to a single deliberate location (floating tab bar shell).

### P1 — Major

**1. Dashboard active-transactions list is un-virtualized**
- Location: `src/screens/home/DashboardScreen.tsx:331` (`ScrollView`) + `:474` (`activeTxns.map(...)`)
- Category: Performance
- Impact: Renders every active transaction row on the JS thread on every update — jank and blanket re-renders as history grows. This is the app's primary view.
- Recommendation: Extract the active-list into a `FlatList` (with `keyExtractor` + `getItemLayout` where stable), or Paginate.
- Suggested command: `$impeccable optimize`

**2. Android 15+ edge-to-edge / safe-area not fully handled**
- Location: `App.tsx:20` `SafeAreaView edges={['top','bottom']}`; `app.json` has no `android.edgeToEdgeEnabled`; `package.json` has no `react-native-edge-to-edge`
- Category: Conformance / Adaptivity
- Impact: On Android 15+ edge-to-edge enforcement, status-bar and nav-bar overlap can collide with chrome; horizontal insets unhandled in landscape/split-view.
- Recommendation: Enable explicit edge-to-edge handling and include `left`/`right` edges; adopt `react-native-edge-to-edge` or Expo's config.
- Suggested command: `$impeccable adapt`

**3. Token literals remain in multiple screens**
- Location: `TrustScoreScreen.tsx:29-35,43-47` (standalone hex/rgba maps); `TransactionDetailScreen.tsx:13 rgba` + `disputes/DisputeDetailScreen.tsx:408,413-417` (`#f87171`, `#ef444422`, `#ef444466`); `DashboardScreen.tsx:871-891,945`; `ToastContext.tsx:81-84`; `score.ts:11` (`#14b8a6`)
- Category: Theming
- Impact: Palette drift risk; light-mode contrast not guaranteed for these; theme changes won't propagate.
- Recommendation: Route all remaining literals through `Colors`/theme tokens; add light-aware status/role variants where the static constants fail contrast.
- Suggested command: `$impeccable extract`

**4. No font-scaling policy**
- Location: `theme/index.ts` (`FontSize` 11–40, fixed points); buttons with `minHeight:44`/fixed paddings; no `allowFontScaling` / `maxFontSizeMultiplier`
- Category: Adaptivity / Accessibility
- Impact: At large system text (Dynamic Type / Android font scale) labels truncate (`numberOfLines`) and fixed-height controls clip.
- Recommendation: Set `maxFontSizeMultiplier` on critical numeric/CTA text, allow `Text` scaling, and validate layouts at 1.3–2.0× font scale in a device pass.
- Suggested command: `$impeccable typeset`

### P2 — Minor

- **6. Reduce-motion loops remain on the JS thread.** `ProfileScreen.tsx:66-67` and `TransactionDetailScreen.tsx:142-143` still run `Animated.loop` with `useNativeDriver: false` (opacity/border). Now gated by `AccessibilityInfo.isReduceMotionEnabled()` (recent work) — good — but when motion is allowed they never yield to the native driver. Suggested: `$impeccable animate`.
- **7. Payment status polls while mounted.** `PaymentScreen.tsx:44-97` `setInterval` continues when app is backgrounded (cleanup only on unmount). Suggested: `$impeccable optimize`.
- **8. Toast timer always runs.** `ToastContext.tsx:51` a 500ms interval prunes for the provider lifetime even with zero toasts. Suggested: `$impeccable optimize`.
- **9. Status colors encode meaning via color only.** `TrustScoreScreen.tsx:341-344,373-376` trend/standing rely on red/green/gold; supplement with icon/text. Suggested: `$impeccable harden`.
- **10. Unlabeled small interactive elements.** `EmptyState.tsx:22` action button missing role/label (used across Dashboard/Transactions/PaymentLinks); `NotFoundScreen.tsx:54` "Go Home" CTA missing role; `DashboardScreen.tsx:382` eyebrow toggle missing role. Suggested: `$impeccable harden`.
- **11. Remote images unsized.** No `Image.prefetch`/`getSize`/aspect-ratio anywhere; photos (TransactionDetail, Register selfie) cause layout shift / horizontal overflow. Suggested: `$impeccable optimize`.
- **12. Hard-coded layout widths.** `DashboardScreen.tsx:906` analytics card `width:200`; `:916` tiles `width:'47%'`; Profile carousel is `useWindowDimensions`-driven (good) but the rest isn't. Suggested: `$impeccable adapt`.
- **13. MainTabs floating chrome is dark-only.** `MainTabs.tsx:351-376` hardcodes `Colors.dark.*` surfaces — reads fine on dark, but if light mode is forced the shell stays dark (acceptable as a documented "floating dark shell", but not theme-aware). Suggested: `$impeccable extract`.

### P3 — Polish

- **14. DeadlineTimer double-registers its interval.** `DeadlineTimer.tsx:91-96` re-creates the `setInterval` on the adaptive-cadence path; safe (cleared on unmount `98-100`) but redundant. Suggested: `$impeccable optimize`.
- **15. Dismiss/eyebrow hide toggle announces without role.** `DashboardScreen.tsx:382` has a label but no `accessibilityRole="button"`. Suggested: `$impeccable harden`.
- **16. `EmptyState` generous padding is fine.** No action (informational only) — documents that the flex-centered empty state scales cleanly. (No fix.)

## Patterns & Systemic Issues

- **"Tokens are imported everywhere and mostly used, with identifiable pockets of bypass."** The `Colors`/`FontSize`/`Spacing`/`Radius`/`Shadow` system is real and enforced via `useThemedStyles`; the drift is concentrated in `TrustScoreScreen`, `TransactionDetailScreen`, `DashboardScreen`, `DisputeDetailScreen`, and `ToastContext`.
- **"Lists are virtualized where the row count can grow, except the dashboard."** 5 `FlatList`s exist (`Kyc`, `Disputes`, `Notifications`, `PaymentLinks`, `Transactions`); the dashboard's active list is the last `.map()` sprawl.
- **"Reduce Motion and live-region practice is now a pattern, not a token gesture."** Both animation loops are gated on `AccessibilityInfo.isReduceMotionEnabled()`; banners/timers announce via `accessibilityLiveRegion`.
- **"The remaining motion is JS-thread by necessity."** Border/opacity loops can't use the native driver (color is not a native-animatable property) — the correct move is to reduce motion, not chase the driver.

## Positive Findings

- **A11y exemplars to replicate:** `PasswordInput`, `LoadingSpinner` (`role="progressbar"` + live region), `SkeletonLoader` (`progressbar` + `importantForAccessibility`), `ConnectivityBanner`/`LockdownBanner` (live regions + labeled dismiss), `DeadlineTimer` (assertive live region on expiry), `TransactionTimelineModal` (`accessibilityViewIsModal`), `FloatingTabBar` (`MainTabs.tsx:248-300` — full roles/labels/state + `accessibilityElementsHidden`), `NoticeContext` modal, `NotificationsScreen` switches, `AboutScreen` fully token-clean, `TrustScoreScreen` appeal modal with busy states.
- **Reduce Motion is honored:** both continuous loops gated via `AccessibilityInfo.isReduceMotionEnabled()`.
- **Adaptive cadence:** `DeadlineTimer` drops from 1s to 60s ticks ≥24h out — battery-conscious.
- **Virtualization:** 5 long lists use `FlatList`; `isInteraction: false` on the profile border loop avoids jank channels.
- **Correct `KeyboardAvoidingView` platform guard** across all four auth screens; `TouchSlop` token documents its 44dp math.
- **Single, coherent brand system** (gold accent, Comfortaa, unified radius) that holds together visually.
- **Shared tier palette consolidated** in `src/utils/score.ts:9-14` (the old duplicate-triple status palette is gone).

## Recommended Actions

1. **[P1] `$impeccable extract`** — sweep the remaining 25 hex / 56 rgba literals into `Colors`; add light-aware semantic status variants (`TrustScoreScreen`, `TransactionDetailScreen`, `DisputeDetailScreen`, `DashboardScreen`, `ToastContext`, `score.ts`).
2. **[P1] `$impeccable optimize`** — virtualize the Dashboard active-transactions list; add `Image.prefetch`/aspect-ratio for remote photos; convert ToastContext to event-driven pruning.
3. **[P1] `$impeccable adapt`** — Android 15+ edge-to-edge strategy + full safe-area edges; scale the dashboard's fixed-width analytics cards with `useWindowDimensions`.
4. **[P1] `$impeccable typeset`** — set `maxFontSizeMultiplier` policy for numeric/CTA text; verify layouts at large font scales.
5. **[P2] `$impeccable harden`** — label the remaining interactive elements (`EmptyState`, `NotFoundScreen`, Dashboard eyebrow) and add icon/text to color-only status signals.
6. **[P2] `$impeccable animate`** — when motion is enabled, move opacity animations to `useNativeDriver: true` where possible.
7. **[P2] `$impeccable polish`** — final pass after the above.

> You can ask me to run these one at a time, all at once, or in any order you prefer.
>
> Re-run `$impeccable audit` after fixes to see your score improve.