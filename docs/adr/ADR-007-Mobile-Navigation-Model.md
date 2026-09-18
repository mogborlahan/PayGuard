# ADR-007: Mobile Navigation Model — Raised Floating FAB (Exempt Navigation Chrome)

**Status:** Accepted

**Date:** 2026-09-06

**Deciders:** Mobile UI Team

**Applies to:** `src/PayGuard.Mobile` — `MainTabs.tsx` (`FloatingTabBar`)

---

## Context

`docs/ui/MOBILE_UI_AUDIT.md` (item 4, score 1/5 *Platform Conformance*; Recommended Action 6, P2) flags that the app replaces both the iOS tab bar and Android navigation bar with a custom floating gold FAB cluster (`src/navigation/MainTabs.tsx:161`). The audit offers two resolutions:

> "decide the navigation model: conform to platform tab/rail patterns **or** formally document (and justify) the floating-FAB exemption, then implement consistently."

The alternative shapes considered were (a) a stock platform bottom tab bar and (b) a "tab-bar centered chrome" — a bottom dock with the FAB raised in the center.

## Decision

**Keep the raised floating FAB (bottom-right expandable cluster) as a formally justified, documented exemption to Material/iOS navigation chrome.**

Navigation is a deliberate part of the PayGuard brand system (single gold accent, Comfortaa, unified radius — audit's Positive Findings: "a distinctive, coherent brand system"). The FAB is not a platform-conformance failure of implementation but a purposeful product choice, so we choose the audit's second path: **document + justify, then enforce consistency.**

### Rationale

1. **The FAB is already the app's single floating action.** An app-wide scan found no competing bottom-right floating buttons; every other bottom-anchored element is either a docked screen control (Payment/TransactionDetail action bars) or an in-field affordance (`PasswordInput` eye, KYC chevron). The Material rule — *a FAB carries the screen's single primary action, not global nav* — is therefore honored structurally: this is the one floating component in the product.

2. **It carries the app's true primary action: moving money.** The expandable menu routes to the money flows (Escrow/Payment Links, KYC-gated), not to passive chrome. Global navigation to the four sections (Home / Transactions / Disputes / More) remains the contract the test suite encodes (`NavigationReset.test.tsx`) and is reachable through the same hub.

3. **The audit rates the FAB's accessibility as exemplary** (`MainTabs.tsx:259-310` — full roles, labels, `expanded` state, `accessibilityElementsHidden` on the backdrop; Positive Finding #5). Replacing it with a stock bar would discard an a11y exemplar in exchange for conformance the brand does not need.

4. **Pre-launch dev/staging product, custom B2B tooling.** Standard gesture conventions are less critical than a memorable, task-led hub — and the FAB's "reveal → tap target → auto-navigate" flow shortens section switching versus a fixed bar.

5. **A stock bar would erase the identity the light-theme conversion just preserved** and churn the navigation contract, `App.test.tsx`, `DashboardDeepLinks.test.tsx`, and `NavigationReset.test.tsx` for a P2 polish item.

### Options Considered

| Option | Description | Verdict |
|--------|-------------|---------|
| **Raised floating FAB (adopted)** | Current bottom-right gold FAB cluster; documented exemption | ✅ Chosen |
| **Platform bottom tab bar** | Default React Navigation tab bar (Material/iOS) | Rejected: erases brand chrome, churns tests, standard icon set conflicts with custom set |
| **Tab-bar centered chrome** | Bottom dock with raised central FAB | Rejected for now: partial conformance gain at the cost of the expanded-menu UX and FAB_HIDDEN_FLOW_SCREENS logic; revisit if usability testing favors it |

## Consistency Invariants (already enforced)

- **Hidden on flow screens.** `FAB_HIDDEN_FLOW_SCREENS` (details / chat / payment / forms) hides the cluster *and* its backdrop so it never overlays screen-level bottom controls — e.g. the dispute-chat Send button and KYC/settings forms. Section roots keep it for quick tab jumps.
- **Full-screen dim backdrop** dismisses on tap; backdrop + revealed items are hidden from the accessibility tree when closed (`accessibilityElementsHidden`, `importantForAccessibility`).
- **Menu items are buttons** with `Navigate to <X>` labels; the FAB itself announces `expanded` state. (Audit Positive Finding #5.)
- **Routing invariants**: More/Escrow/Profile always go through `resetMoreStackTo` so back never strands the user mid-stack; Escrow is KYC-gated like the Dashboard.
- **Always-dark chrome.** The FAB uses `Colors.dark.*` deliberately (recorded during the light-mode conversion) so the gold button reads identically in both themes.

## Accessibility Hardening Added (this ADR)

- The expanded menu container is `accessibilityViewIsModal` while open, so a screen-reader user is confined to the navigation modal (ascending is disabled) — closes the audit's focus-trapping concern (#20) as it applies to the FAB overlay. The backdrop Pressable already dismisses.

## Consequences

**Positive:**
- Brand signature preserved; no regression to the navigation contract or its tests.
- Single, well-tested a11y exemplar remains the app's most-visible interaction.
- Audit item 6 resolved *as written* (documented + justified exemption, consistency enforced).

**Negative:**
- Platform conformance remains a deliberate deviation: no system tab bar, no swipe-between-tabs, no gesture navigation. Accepted for the current branded product.
- Screen-reader users must discover the FAB's "Open navigation menu" affordance rather than a persistent labeled bar.

**Revisit when:** usability testing shows section-switch latency or discoverability failures; the app adds platform-idiomatic consumers; or wider teams need rote OS navigation behavior — then adopt the "tab-bar centered chrome" option, migrating the active `MainTabs.tsx` cluster into a docked bar with the FAB raised at center.

## References

- `docs/ui/MOBILE_UI_AUDIT.md` — Recommended Action 6 (P2), item 4 (Platform Conformance), Positive Finding 5 (FAB a11y exemplar).
- `src/PayGuard.Mobile/src/navigation/MainTabs.tsx` — `FloatingTabBar` implementation.
- `src/PayGuard.Mobile/__tests__/NavigationReset.test.tsx` — FAB navigation contract.