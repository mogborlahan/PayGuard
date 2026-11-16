# Product

<!-- impeccable:product-schema 1 -->

## Platform

adaptive

One consumer product (PayGuard) delivered as a React Native / Expo app shipping to **both iOS and Android**, plus a companion web SPA and admin portal. The mobile app uses a single shared design language across both OSes today; the audit (`docs/ui/MOBILE_UI_AUDIT.md`) flags platform-conformance gaps to close. Targeting a mainstream Nigerian audience, including mid- and low-end Android devices.

## Users

- **Primary users:** Nigerian buyers and sellers doing peer-to-peer online commerce (marketplace transactions, goods, high-value items). Accounts are **dual-role** — every user holds both `Buyer` and `Seller`; the active role lives on the session. Sellers additionally surface as **business owners** (KYB path for high-volume sellers).
- **Situation:** two strangers transacting online with no mutual trust — the buyer fears paying a fraudster, the seller fears delivering without payment.
- **Job:** pay first without risk. Escrow holds the money, verified identity reduces fraud, and disputes resolve the edge cases.
- **Internal operators** (admin surfaces): SuperAdmin, Admin, SupportAgent, FraudAnalyst, Viewer, Auditor, ConfigApprover (a partial approver that may only action Sensitive / Tier 2 configuration changes).

## Product Purpose

PayGuard is the transaction protection layer for Nigerian online commerce. Funds are held in escrow and only released when both parties confirm satisfaction — "Pay First, Without Risk." Success means buyers and sellers complete peer-to-peer transactions they would otherwise abandon or be defrauded on.

## Positioning

**Non-custodial escrow coordinator.** Funds are *never held by PayGuard*; they sit in escrow-type ledgers operated by licensed partners (Paystack transfer rails and BaaS providers such as VFD / Anchor / SunTrust), and PayGuard coordinates release. The mechanism a competitor could not truthfully copy: escrow gated by verified Nigerian identity (NIN / BVN / face match), a two-axis trust score, fraud detection on transaction flow, and integrated dispute resolution with time-boxed auto-escalation.

## Operating Context

- **Country/currency:** Nigeria, NGN only today (11-digit NIN, 27-bank payout list, ₦-denominated amounts, `en-NG` locales).
- **Consumer lifecycle:** NIN-first registration → email/phone OTP → KYC (BVN + payout bank consent) → escrow via **seller-created escrow** or **buyer-accepted payment links** → funding (card / USSD / bank transfer / dedicated virtual account via Paystack or BaaS) → dispatch (informal rider / bus park / formal courier, two-step PIN flow) → delivery confirm → release → payout via Paystack Transfer.
- **Escrow state machine:** 13 states (`Created → AwaitingFunding → Funded → InProgress → Delivered`, terminal `Released / Refunded / Cancelled`, plus `Disputed → UnderReview`, payout sub-states), modeled as an F# engine where invalid states are unrepresentable.
- **Trust engine:** two axes — Experience Level (new → veteran) and Standing Tier (poor → excellent) — recomputed hourly from KYC, dispute, completion-rate, volume, and history signals; decay, appeals, and fraud-linked penalties.
- **Disputes:** open → under review → resolved / dismissed / escalated / finalized; split resolutions in basis points; fault attribution (seller / buyer / indeterminate); **7-day auto-escalation**.
- **Automation:** background services auto-release after the inspection window, auto-cancel expired unfunded escrows, expire stale payment links, check delivery-overdue, and recalculate trust hourly.
- **Admin operational context:** maker–checker two-person approvals, tiered config (Standard / Sensitive / Critical) with versioning and rollback, Break-Glass access with auto-expiry, Lockdown Mode, immutable hash-chained audit trail (immudb), error-events workflow.

## Capabilities and Constraints

**Confirmed capabilities:**
- Escrow CRUD + lifecycle (10+ API endpoints), payment links, live SignalR updates, disputes with self-serve evidence + chat, trust score dashboard, KYC tiers, dispatch IVR flows, refunds, mock E2E flow tool.
- Identity: NIN + liveness, BVN + selfie, face match (via Prembly), KYB for sellers; consent gates for NIN authorization and bank linking; NIN stored only as a deterministic HMAC-SHA256, BVN retained only as a verification result/reference, and bank account data field-level encrypted.
- Payments: adapter-selector pattern — Paystack (default), Flutterwave, Mono, Anchor, SunTrust, Providus, VFD, Mock. Fee model: 1% buyer + 1% seller; buyer fee `Amount × 0.01`.
- Fraud: F# fraud engine is **wired into escrow flow** (`PayGuard.Fraud` referenced by `PayGuard.Escrow`, `FraudDetectionService` wrapper, fraud fields in DB migrations). NOTE: `PROJECT_DOCUMENTATION.md` still claims 0% integration — stale doc; treat fraud detection as implemented.
- Enforcement: CBN Tier <3 limits for unverified sellers; **₦2M single-transaction** and **₦20M monthly volume** KYB thresholds.
- Technical: .NET 10 / ASP.NET Core, F# 10, EF Core 10 + PostgreSQL 16 (8 schemas), Redis, RabbitMQ, MinIO, SignalR, Serilog, OpenTelemetry; consumer mobile RN 0.86 / Expo SDK 57 / TypeScript strict.

**Confirmed constraints (currently open, must stay flagged):**
- **Regulatory posture unresolved:** CBN PSSP (Payment Solution Service Provider) and SCUML/AML registration questions are *still open* (confirmed by owner) — non-custodial model argued to sit outside MMO/switching/processing licenses, but PSSP is the highest-value confirmation before scaling. NDPA 2023 / NIMC Act obligations remain to operationalize.
- **OTP bypass — remediated:** the training-code `1111` OTP path is now dead in Production via a per-environment gate in `src/PayGuard.Identity/Infrastructure/OtpService.cs` (config flag `Otp:AllowMockValidation` **AND** `EnvironmentName != Production`). It remains an **opt-in Dev/Staging-only** mock shortcut; regression tests in `tests/PayGuard.Identity.Tests/OtpServiceTests.cs`. See `docs/security/SECURITY_AUDIT.md` #2.
- **Launch status:** **pre-launch (dev/staging only)** per owner; no verifiable live URL; landing-page "500+ signups / Q4 2026" figures are aspirational marketing.
- **Domain inconsistency:** three domains coexist — `payguard.ng` (landing canonical), `payguard.com` (API/admin config), `payguard.io` (mobile support links).
- **Version drift:** mobile `app.json` says `0.0.2`; `AboutScreen` says "Version 2.0.0".
- **Mobile posture:** portrait-locked, tablet excluded (`supportsTablet: false`); light theme currently broken (toggle renders broken UI); no list virtualization; 16/23 screens lack accessibility props (see `docs/ui/MOBILE_UI_AUDIT.md`).

## Brand Commitments

- **Name:** PayGuard. (Legacy working name "TrustPay" persists in a few artifacts — do not resurrect it.)
- **Tagline:** "Pay First, Without Risk."
- **Logo:** lowercase "pg" lettermark in Gibed (weight 400), dark `#080c18` on a gold circle — canonical gold `#F5A623`, mobile/OLED variant `#d4af37`. Kit: `PayGuard_Logo.svg` (canonical), `PayGuard_Logo_MobileGold.svg`, `PayGuard_Logo_Favicon.svg` at the repo root; every app ships `favicon.svg` beside its `index.html`; the landing site uses `site/assets/payguard-logo.svg`; the Expo icon is `src/PayGuard.Mobile/assets/icon.png` (1024×1024, rendered from the canonical SVG). In-app logo chips keep the platform accent (indigo web / gold admin+mobile).
- **Color:** mobile gold accent `#d4af37` (distinct from admin gold `#F5A623` by intent), primary `#080c18`, escrow violet `#7C3AED`. The landing page's indigo `#818cf8` palette predates the unified guidelines and is documented drift.
- **Type:** Comfortaa (brand face) + JetBrains Mono for amounts, reference IDs, and codes.
- **Voice:** professional but approachable; active voice ("Complete your identity verification", not "Identity verification should be completed"); explicit status labels (Pending / In Progress / Dispatched…); verbs on buttons ("Create Escrow", "Release Funds"); "Sign In" not "Login".
- **Governance language:** maker–checker, Break-Glass, Lockdown Mode, immutable audit — these are product commitments, not just controls.

## Evidence on Hand

**Present:** landing-page marketing copy (`index.html`); brand kit under `design system/` (guidelines PDF, `tokens.json`, style guide); BRD artifacts (`docs/BRD/`); Prembly KYC pricing PDF; EAS project id (`952dbed1-…`, owner `payguard`); deployment config referencing `app.payguard.com` / `admin.payguard.com` / `staging.*`.

**Confirmed absent — do not fabricate:** no testimonials, no customer quotes, no case studies, no press, no screenshots of the shipped product (only BRD-era mockups), no verifiable live URL. Record them only when real material is provided.

## Product Principles

1. **Trust precedes scale.** Verified identity, fraud detection, and transparency are non-negotiable infrastructure, not features.
2. **Non-custodial is the line in the sand.** PayGuard coordinates; licensed partners hold funds. Every regulatory and design decision derives from this.
3. **Confirmed satisfaction gates money.** Release happens only on explicit, time-boxed confirmation — never on silent defaults.
4. **Security closes before launch.** The unresolved regulatory posture is a release blocker; nothing ships public on top of it. (The OTP bypass is remediated — dead in Production.)
5. **Evidence over claim.** No invented stats, testimonials, or screenshots; marketing figures must match the repo's current truth.
6. **Consistency is part of the brand.** The mobile light-mode breakage and accessibility gaps are product defects, not future polish.

## Accessibility & Inclusion

- The brand guidelines commit to **WCAG AA/AAA** contrast and **≥44 pt (PayGuard minimum 48 px)** touch targets, with a 3 px focus ring; the landing page ships ARIA labels and `prefers-reduced-motion` guards.
- **Aspirational, not yet shipped, on mobile:** the mobile audit scores accessibility 2/20-scale-dimension — 16/23 screens lack `accessibilityRole` / `accessibilityLabel` / state, custom checkboxes are 20–22 px, and there is no Reduce Motion handling. Closing this is a stated release constraint.
- Audience reality: NIN-first registration, ₦ amounts, and 27-bank KYC target a broad Nigerian mainstream audience — including accessibility for mid/low-end Android and enlarged-text users.
- No public-sector or government procurement context found.