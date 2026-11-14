# PayGuard Session Log — Completion & Follow-ups

> **Convention (standing):** Every session ends by appending a dated entry below with (a) completed tasks with commit refs, and (b) follow-ups carried forward. The most recent session is at the **top**. This file is the single reference for "what got done" and "what's next".

---

## Session 2026-11-14 - Dispatch, Delivery Verification, Inspection Photos, and Buyer Release Overhaul

### Completed this session
1. **Grouped dispatch methods & high-value advisory (> ₦500,000).** Grouped Web and Mobile dispatch forms into Informal Courier (`InformalRider` = Dispatch Rider, `BusPark` = Bus Park) and Formal Courier (`FormalCourier`), keeping `"Pickup Station or Park *"` for informal locations and replacing the server-side `>= ₦500,000` hard block with an interactive **Continue** / **Switch** advisory.
2. **Formal Courier immediate dispatch & delivery type.** Added `FormalCourierDeliveryType` (`Pickup` / `DoorDelivery`) to `DeliveryRecord`, `DTOs`, `DeliveryRequests`, Web, Mobile, and EF migration `20261114144210_AddFormalDeliveryTypeAndInspectionPhotos`. Formal courier dispatches skip split codes and IVR calls, transition directly to `InTransit` / `InProgress`, and complete via **Package Received** (`ConfirmDeliveryByPinAsync`).
3. **Informal split-code dispatch & Rider Arrived verification.** Removed `/open-dispatch-form` pre-minting and plaintext PINs; informal dispatch triggers an outbound call with `SellerPin` and verifies via `POST /api/v1/delivery/{id}/verify-dispatch-code` -> `InTransit` / `InProgress`. Renamed buyer **Rider is Here** to **Rider Arrived** with a confirmation modal (**Cancel** / **Proceed**) calling `TriggerRiderArrivalCallAsync` (outbound IVR call with `BuyerPin`) and opening **Delivery Code** verification (`CompleteDeliveryOnMatch: true`) -> `Delivered`.
4. **Inspection countdown, non-dismissible photo notice, & buyer fund release.** Enforced `Math.Max(1, TimelineDays)` day inspection countdown (minimum 24h) from `DeliveredAt`; added `BeforeOpeningPhotoUrl`, `AfterOpeningPhotoUrl`, and `InspectionNoticeAgreed` persistence via `POST /api/v1/delivery/{id}/inspection-photos` with a non-dismissible buyer notice modal (**Upload Before Photos** + **Agree**) and grace-period uploads; enabled early **Release Funds** for both buyers and sellers while `Delivered`.
5. **Migration & tests.** Applied `20261114144210_AddFormalDeliveryTypeAndInspectionPhotos` to `payguard-postgres`, added `DeliveryFlowOverhaulTests.cs`, and updated `dispatchCodeCard.test.mjs`, `dispatchSplitSlip.test.mjs`, and `transactionsActions.test.mjs`.

### Verification
- `PayGuard.Escrow.Tests`: **280 passed, 0 failed, 0 skipped**.
- `PayGuard.Web.Tests`: **535 passed, 0 failed, 0 skipped**.
- `node --test tests/web/*.test.mjs`: **100 passed, 0 failed**.
- Mobile `tsc --noEmit`: **0 errors**.
- EF Core migration `20261114144210_AddFormalDeliveryTypeAndInspectionPhotos` applied and verified in `payguard-postgres` (`__EFMigrationsHistory`).

### Follow-ups (open)
1. Native mobile camera capture (`expo-camera` or `expo-image-picker`) + `multipart/form-data` delivery photo upload endpoint (`DeliveryController`) and dev-client rebuild to replace the `camera://...` URI placeholder.
2. Pre-existing mobile follow-ups (`SettingsServerUrl.test.tsx`, lint cleanup) remain unchanged.

---

## Session 2026-11-12 - NIN HMAC hardening

### Completed this session
1. **Deterministic NIN hashing.** Added `NinHashingService`: normalizes NINs to exactly 11 ASCII digits (spaces, dashes, and dots accepted as formatting; letters rejected), computes HMAC-SHA256 with `NIN_HMAC_SECRET`, and stores uppercase hex. Registration now looks up and persists only `AspNetUsers.NinHash`; raw NIN is never persisted.
2. **Identity schema migration.** `HmacNinHashing` drops `ApplicationUser.NinNumber`, changes `NinHash` to `varchar(64)`, clears legacy plain-SHA-256 hashes before creating the filtered unique `IX_AspNetUsers_NinHash`, and is discovered by `dotnet ef migrations list`.
3. **Unique-index bootstrap.** Web and Admin API startup also creates the filtered unique index, preserving the invariant for databases shaped outside EF migrations.
4. **Fail-closed secret handling.** Missing or short `NIN_HMAC_SECRET` blocks registration/verification rather than falling back to an unsalted hash. AuthService maps malformed NIN input to `"NIN must be exactly 11 digits."`.
5. **Client and queue scrub.** Redis `PendingVerification` carries `NinHash`; web sessionStorage and mobile AsyncStorage drafts keep only `ninLast4` and remove legacy raw-NIN keys. API responses do not expose NIN.
6. **Configuration and docs.** Added `NIN_HMAC_SECRET` to `.env.example`, CI, production validation/readiness scripts, compose, and operator docs. Production operations now warns that the migration clears legacy hashes and that rotating the HMAC key invalidates every stored NIN hash.
7. **Tests.** Added HMAC normalization/format, HMAC-vs-plain-SHA256, missing/short secret, invalid NIN, and unconfigured-secret registration tests; refactored `AuthServiceTests` with a `CreateAuthService(...)` helper.

### Verification
- `dotnet build PayGuard.slnx`: 0 warnings, 0 errors.
- `PayGuard.Identity.Tests`: 270 passed.
- `PayGuard.Web.Tests`: 535 passed.
- `PayGuard.Shared.Tests`: 92 passed.
- EF migration SQL inspected: drops `NinNumber`, alters `NinHash`, clears legacy hashes, creates the filtered unique index.
- `20261112103625_HmacNinHashing` applied to local Docker Postgres (`payguard`) on 2026-11-13. Post-migration verification: migration history contains the migration, `NinNumber` is absent, `NinHash` is `character varying(64)` with the unique filtered index, and 4 users remain with 0 legacy hashes.
- Note: stale `payguard-web`/`payguard-admin-api` containers built before this change still bootstrapped `NinNumber` on restart. They were stopped and the column was dropped again; the current source bootstrap no longer creates it. Deployment order should stop old containers before applying this migration.

### Follow-ups (open)
1. Configure `NIN_HMAC_SECRET` in the local `.env`; NIN registration fails closed until it is at least 32 characters.
2. Existing accounts with legacy NIN hashes will need NIN re-verification/re-registration because the migration clears those hashes by design.
3. Unrelated pre-existing mobile failures remain: stale `SettingsServerUrl.test.tsx` (6 failures) and 11 lint errors.

### Commit refs
- Parent `7bedcc3` - feat(security): hash NIN with HMAC-SHA256
- Mobile `0e070eb` - fix: keep only NIN last-four in registration draft

---

## Session 2026-11-11 (cont.) - Mobile OTP verification and 7-day activity chart

### Completed this session
1. **Mobile OTP redesign (`ebde6fd`).** `OtpInput` is now a row of borderless digit tiles over a soft gold/iridescent wash, animated with Reanimated. It supports `idle | error | success` states, an error shake, digit entrance/lift effects, reduced-motion handling, platform-specific one-time-code autofill hints, and a hidden input that keeps SMS/email autofill working. Added `react-native-reanimated`, `react-native-worklets`, the Babel plugin, and Jest mocks.
2. **Register verification flow (`ebde6fd`).** Email and phone OTP steps now require exactly six digits, auto-focus the input, disable Verify until complete, clear errors while editing, and use the shorter "Verify email"/"Verify phone" copy. The old free-text OTP handling and long validation banner were removed.
3. **Dashboard 7-day activity chart (`ebde6fd`).** Replaced the static Transaction Trends block with `WeeklyActivityChart`, built from the full transaction list using local calendar-day keys. It shows escrows created per day for the last seven days, highlights today, includes a total, and exposes an accessibility summary. Added a regression test proving it counts all transactions, not only the recent five.
4. **Mobile button shadow cleanup (`3cbac2b`).** Removed shadows from 11 mobile button styles for a flatter look; OTP tiles and cards keep their elevation. Parent submodule pointer bumped in `6471b8e`.
5. **Documentation refresh.** Mobile changelog, session log, system-as-built addendum, project documentation status, and health-audit addendum updated for the OTP/chart/shadow work.

### Verification
- `npm run typecheck -- --pretty false`: passes, 0 errors.
- Changed mobile suites (`OtpInput`, `RegisterScreen`, `DashboardReleaseAndAnalytics`): **12 passed, 0 failed**.
- Full mobile Jest: **241 passed, 2 skipped, 6 failed**; all six failures are in the pre-existing stale `SettingsServerUrl.test.tsx`, which still expects `server-editor-input` inside `SettingsScreen` after `04ea124` removed the embedded `ServerAddressEditor`. The suite was not changed by this work.

### Follow-ups (open)
1. Resolve the stale `SettingsServerUrl.test.tsx`: either restore the Settings connection editor or update/remove the suite to match the current pre-login `ServerSettingsScreen` flow. `SettingsScreen.tsx` also retains an unused `ServerAddressEditor` import.
2. Bump the parent submodule pointer from `3cbac2b` to `ebde6fd` when committing the documentation update.
3. The November error-event follow-ups remain unchanged and are recorded in the entry below.

### Commit refs
- `ebde6fd` - refine mobile OTP flow and weekly activity chart
- `3cbac2b` - remove shadows from mobile buttons
- `6471b8e` - parent submodule pointer for the shadow cleanup

---

## Session 2026-11-11 - Error-event backlog cleanup, break-glass expiry fix, immutable-store fallback

### Completed this session
1. **Break-glass expiry fix (`9d01299`).** `ExpireStaleBreakGlassSessionsAsync` now uses EF `ExecuteUpdateAsync` against `admin.break_glass_access`, updating only stale Active sessions and setting `ResolvedAt`/`UpdatedAt`. Real-Postgres regression test added; 30-minute zero-recurrence gate met.
2. **EF database-error classification (`855f358`).** EF command failures without an inner exception are classified as `Database` instead of `Unknown`, and the sink falls back to the inner exception message.
3. **P12 break-glass triage group (`385eb7b`).** Added a durable `P12 break-glass-expiry` classifier group for `UPDATE BreakGlassAccess` and the missing `breakglassaccess` relation signature.
4. **Dry-run backlog resolver (`b5cfe46`).** Added `scripts/resolve-error-backlog.ps1` with per-group counts, samples, throttled retries, and an audited `-Apply` path through `POST /api/v1/admin/error-events/{id}/status`.
5. **Backlog cleanup and store hardening (`4870231`).** Resolved 5,036 rows through the audited endpoint: break-glass 2,222 (including one stack-trace-only event), outbox missing 1,830, outbox loop 915, Sep-29 outage 50, wrapper 18, mobile 1. Fixed `ImmuDbErrorEventStore.QueryAsync` to return null when the immudb count query fails so callers fall back to PostgreSQL; fixed resolver pagination to stop on a short page; extended the P12 classifier to inspect stack traces; backfilled 18 missing immutable Fixed status rows.
- **Final state:** PostgreSQL and API both report 31 open, 6,420 fixed, 6,451 total. The 31 are the reviewed `other` remainder: 15 Sep-28 DB connection errors, 12 Nov-7 schema-drift rows, 2 Paystack DVA failures, and 2 regex timeouts. None has a confirmed fix date, so none was resolved.
- **Immutable audit:** 6,420 distinct fixed event ids match PostgreSQL with 0 missing Fixed status rows.
- **Verification:** `PayGuard.Web.Tests` 535 passed; `PayGuard.AdminApi.Tests` 286 passed, 11 skipped; API healthy after redeploy with the stack-trace-aware P12 classifier.

### Follow-ups (open)
1. The 31 reviewed historical `other` rows remain open because no confirmed fix date exists for them; see `docs/operations/ERROR_EVENTS_TRIAGE.md`.
2. Seven pre-existing 2026-09-03 rows have `ResolvedAt`/`ResolvedBy` but a legacy NULL `FixedAt`; they are counted as fixed and excluded from the time-to-fix average.
3. immudb's `error_events` row count is 6,439 while PostgreSQL is 6,451; the 12-row total discrepancy is pre-existing, while open and distinct-fixed counts match.
4. Mobile lint warning reduction and the production-readiness items carried from earlier sessions remain open.

### Commit refs
- `9d01299` - expire stale break-glass sessions with EF batch update
- `855f358` - classify EF database command failures as database errors
- `385eb7b` - add break-glass expiry triage group
- `b5cfe46` - add dry-run error backlog resolver
- `4870231` - complete error-events backlog cleanup

---

## Session 2026-09-18 — Error-triage closure (P2–P11), docs reorganization, doc-sync

### Completed this session
1. **Error-event backlog cleared to ZERO (1,377 → 0).** Continued from the P1/P2/P5 closures earlier in the week: **P6–P8** closed (`aca7b14` — sink unwrap of EF query-iteration wrappers, `FormatException` → 400 with 4xx logged at Warning, mobile trustDetail hardening); **P3** resolved (756 window rows + 3 P2 stragglers, true fix date = compose merge `652af6b`, 2026-09-18T00:50Z — `b93191f` also fixed the widget's open-count semantics: resolved-without-FixedAt rows no longer counted as open); **P4** resolved (359 immudb rows + 4 drift rows; `ImmuDbHealthCheck` fail-fasts the connection phase via linked CTS, 5s ceiling — was ~98s unbounded; `7e6e7be`); **P10 + P11 + stragglers** resolved (`8d30256` — real bug A: `NullByteSanitizingInterceptor` on all 7 module DbContexts strips NUL from string command parameters, live-verified 401-instead-of-500 on a `\u0000` login; real bug B: schema drift confirmed healed by the P5 reconciler fix). Final widget state: all 11 groups 0 open with per-group time-to-fix.
2. **Documentation reorganization (`999d9ce`).** Every loose document in the repo root (`ERROR_EVENTS_TRIAGE.md`, `PRODUCT.md`, `PROJECT_DOCUMENTATION.md`, `Suggested Followups.md`) and the `docs/` root moved into dedicated topic folders — `api/`, `operations/`, `security/`, `escrow-hardening/`, `ui/`, `architecture/`, `product/`, `history/` — with `docs/README.md` as the index and a no-loose-files convention. All referencing paths updated (README, CI QA checklist echo, 3 scripts, issue template, code XML docs, admin widgets); `.gitignore` now covers regenerable HTML mirrors at any docs depth while keeping hand-crafted HTML tracked; admin React bundle rebuilt so the widget reference ships. All 38 moves preserved as git renames.
3. **Doc-sync (this session).** Living documents updated to reflect the September implementation state: `ERROR_EVENTS_TRIAGE.md` header now records the final zero-backlog state and the P3–P11 status column marks each group fixed/resolved with its fix commit; `PROJECT_DOCUMENTATION.md` gains a 2026-09-18 status refresh, a current project-structure tree, test-matrix note (10 test projects, ~1,500 tests), and per-gap status annotations; `SYSTEM_AS_BUILT.md` gains a "September 3–18, 2026" changelog addendum (triage closure, FixedAt + widget, unified stack, reconciler hardening, delegation/audit program, NUL interceptor, health fail-fast, docs reorg); `PROJECT_HEALTH_AUDIT.md` gains a re-audit addendum superseding the August 7 findings (mobile suite green, unified stack healthy, live probes verified) with carried-forward actions.
- **Tests/builds:** touched C# projects compile clean (Admin, AdminApi, Shared); full-suite green state carried from `8d30256` (Web.Tests 425, Identity 254, Shared 58; mobile 18/18 suites).

### Follow-ups (open)
1. **Kobo migration** — awaiting product decision (see `docs/product/KOBO_MONEY_MIGRATION_DECISION.md`).
2. **Telephony credentials** — set `AfricaTalking__ApiKey` / `Twilio__AuthToken` in prod `.env`.
3. **Run `scripts/validate-production-readiness.sh`** on the real prod env before cutover.
4. ~~**Mobile lint** — reduce the 23 ESLint errors~~ ✅ **Closed 2026-09-18 (later session work):** the count had already fallen to 2 errors; removing the unused `Spacing` import and `activeRole`/`useAuth` bindings in `DelegationsScreen.tsx` brought lint to **0 errors** (warnings only). Submodule commits `5cd74ee` + `c2a1894`; parent pointer bumped.
5. ~~**Chart-segment drill-down**~~ ✅ **Closed 2026-09-18 (later session work):** clicking an Error Trends chart data point opens the Error Events list filtered to that day (severity mode → date-only; source mode → date + source), with date-range inputs added to the view's filter bar (`fromDate` inclusive / `toDate` exclusive passed through to the backend's existing query params) and Clear/restore support.
6. **Standing rule** — new followups append to `docs/escrow-hardening/ESCROWID_HARDENING_ROADMAP.md` §9 (escrow-hardening) or this file (everything else), never only in a chat log.

### Commit refs
- `999d9ce` — docs reorganization into topic folders + admin bundle rebuild
- `8d30256`, `7e6e7be`, `b93191f`, `aca7b14`, `96c55cd`, `6e27f91` — P-group closures (this session's code fixes; full per-group detail in `docs/operations/ERROR_EVENTS_TRIAGE.md`)
- this commit — doc-sync: triage doc final state, PROJECT_DOCUMENTATION refresh, SYSTEM_AS_BUILT + PROJECT_HEALTH_AUDIT addenda, this entry

---

## Session 2026-09-03 (cont. 8) — Mobile dashboard/escrow UX batch (7 items)

### Completed this session
1. **Escrow link value shows the seller's PAYOUT, not the full escrow value** — the seller's escrow-links list now displays `sellerPayout` (= (escrowAmount − platform fee) + delivery fee) instead of `totalPrice`/`escrowAmount`, in both the mobile `PaymentLinksScreen` and the web `escrow.js` links table (fallback kept for stale payloads).
2. **Hide button for the Active Escrow Value** on the mobile dashboard hero card — Eye/EyeOff toggle masks the amount (••••••••••).
3. **Conversion-rate bug (5000%)** — the backend already returns `conversionRate` as a 0–100 percentage; mobile (`DashboardScreen` analytics + `PaymentLinksScreen`) multiplied by 100 AGAIN. Removed the double-multiply in both; web was already correct via `formatPercent`.
4. **Escrow Analytics merged + scrollable** — "Total Links" + "Active" merged into one card (sub-label "X active now"); the analytics section is now a horizontal scroll strip (Total Links+Active / Conversion / Volume) instead of a squeezed 2×2 grid.
5. **Stale dashboard after dispatch** — the dashboard (and Transactions list) now reload on focus (`navigation.addListener('focus')`, optional-chained for tests), so after the seller dispatches on the detail screen the Active Transactions row updates to **Dispatched** (no lingering "Start Delivery") without a manual pull-to-refresh.
6. **Stale seller view after buyer confirms delivery** — same focus-reload fix: the seller's dashboard now reflects **Delivered** once the buyer confirms receipt.
7. **"Release Payment" no longer routes to the "Details & Delivery" page** — the dashboard CTA fetches the fresh transaction, confirms the item is **Delivered with no open dispute** (Disputed/UnderReview → warning toast + jump to Disputes; not-yet-Delivered → info + refresh), then opens an **in-place release modal** (settlement reference + step-up password) that calls `escrowApi.release` directly. Backend stays the authority (F# machine rejects release while a dispute is open).
- **Tests** — new `DashboardReleaseAndAnalytics.test.tsx` (4 tests: conversion-as-is, merged analytics card, release modal opens without navigating, disputed release blocked); fixed the pre-existing `DashboardRoleMixing` failure (mock missing `getAnalytics`). Full mobile suite: 125 passed / 2 skipped (live-network), previously 7 failing. `tsc --noEmit` clean; web `node --check` clean.

### Follow-ups (open)
1. **Kobo migration** — awaiting product decision (see `KOBO_MONEY_MIGRATION_DECISION.md`).
2. **Telephony credentials** — set `AfricaTalking__ApiKey` / `Twilio__AuthToken` in prod `.env`.
3. **Run `scripts/validate-production-readiness.sh`** on the real prod env before cutover.
4. **Consider the same startup-reconcile for `payguard-admin-api`**.
5. **Visual QA the dashboard cards/charts in a real browser**.
6. **Chart-segment drill-down** — make the dashboard Error Trends by Source bars clickable per day/source into a date-filtered Error Events list (backend list already accepts `fromDate`/`toDate`; needs UI wiring).

### Commit refs
- this commit — mobile dashboard/escrow UX batch (payout display, hide toggle, conversion fix, analytics merge, focus reload, in-place release)

---

## Session 2026-09-03 (cont. 7) — Sparkline narrowed to last 14 days

### Completed this session
- **Unresolved-errors sparkline now plots the last 14 calendar days only** (previously the full 30-day payload), so recent spikes aren't compressed against older bursts. Implemented client-side: `drawErrorSparkline` filters the existing 30d `dailyTrends` payload to points on/after today−13 (UTC), guards on <2 points, and the card tooltip now reads "last 14 days". The stat value stays 30d (`of X events · last 30d`).
- Verified: `node --check` clean; rebuilt + redeployed `payguard-admin-api`; served file contains the change; API healthy.

### Follow-ups (open)
1. **Kobo migration** — awaiting product decision (see `KOBO_MONEY_MIGRATION_DECISION.md`).
2. **Telephony credentials** — set `AfricaTalking__ApiKey` / `Twilio__AuthToken` in prod `.env`.
3. **Run `scripts/validate-production-readiness.sh`** on the real prod env before cutover.
4. **Consider the same startup-reconcile for `payguard-admin-api`**.
5. **Visual QA the dashboard cards/charts in a real browser**.
6. **Chart-segment drill-down** — make the dashboard Error Trends by Source bars clickable per day/source into a date-filtered Error Events list (backend list already accepts `fromDate`/`toDate`; needs UI wiring).

### Commit refs
- this commit — sparkline 14-day window

---

## Session 2026-09-03 (cont. 6) — Dashboard: Unresolved Errors stat card + sparkline

### Completed this session
- **Added an "Unresolved Errors" stat card to the dashboard header** (stats grid, right after Active Disputes) showing `unresolvedCount` from the 30-day error-trends payload with the sub-label "of X events · last 30d".
- **Sparkline** — a small red area chart inside the card plots daily error-event volume over the last 30 days (`/error-events/trends?days=30` `dailyTrends` totals); axes/legend/tooltips hidden, drawn with the already-global Chart.js.
- **Drill-down** — clicking the card (icon, value, or sub) jumps to the Error Events view pre-filtered to **status = Open** via new `openErrorEvents(source, status)` helper; the view's existing Clear button resets the filter. This partially covers the earlier "clickable chart" idea (chart-segment → day/source drill-down still open).
- Verified: `node --check` clean; rebuilt + redeployed `payguard-admin-api`; served admin.js/admin.css contain the new code (11 + 2 refs), API healthy.

### Follow-ups (open)
1. **Kobo migration** — awaiting product decision (see `KOBO_MONEY_MIGRATION_DECISION.md`).
2. **Telephony credentials** — set `AfricaTalking__ApiKey` / `Twilio__AuthToken` in prod `.env`.
3. **Run `scripts/validate-production-readiness.sh`** on the real prod env before cutover.
4. **Consider the same startup-reconcile for `payguard-admin-api`** (it currently relies on bootstrap SQL + web's reconcile owning the Admin schema; a dedicated reconcile would make it self-sufficient if deployed standalone).
5. **Visual QA the dashboard cards/charts in a real browser** (log in as admin → Dashboard → confirm the Unresolved Errors card, sparkline, stacked bars render and the drill-down + tabs work).
6. **Chart-segment drill-down** — make the dashboard Error Trends by Source bars clickable per day/source into a date-filtered Error Events list (needs a `from`/`to` list filter).

### Commit refs
- this commit — Unresolved Errors stat card + sparkline + Open-status drill-down

---

## Session 2026-09-03 (cont. 5) — Dashboard: Error Trends by Source chart

### Completed this session
- **Added a daily error-trend chart to the admin Dashboard** (previously the per-source error trend only existed inside the Error Events view). The dashboard now shows a full-width **"Error Trends by Source"** stacked-bar chart under the Transaction/New-User charts: each day's error events stacked by source (Mobile / Web / Admin / Other), with 7d / 30d / 90d tabs.
- Reuses the existing `GET /error-events/trends?days=N` payload (already returns per-source daily counts — `mobileCount`/`webCount`/`adminCount`/`otherCount`); no backend change needed. Same source colors as the Error Events chart.
- Wired into the dashboard's auto-load and 30s silent auto-refresh (new `data-dedays` tabs + `dashboardErrorTrendChart` canvas + `loadDashboardErrorTrendChart()`).
- Verified: live endpoint returns per-source daily data (today: 66 events — mobile 4 / web 44 / admin 18); `node --check` clean; rebuilt + redeployed `payguard-admin-api`; served admin.js contains the new code (12 refs), API healthy. Chart.js 4.4.7 loaded globally on the admin page.

### Follow-ups (open)
1. **Kobo migration** — awaiting product decision (see `KOBO_MONEY_MIGRATION_DECISION.md`).
2. **Telephony credentials** — set `AfricaTalking__ApiKey` / `Twilio__AuthToken` in prod `.env`.
3. **Run `scripts/validate-production-readiness.sh`** on the real prod env before cutover.
4. **Consider the same startup-reconcile for `payguard-admin-api`** (it currently relies on bootstrap SQL + web's reconcile owning the Admin schema; a dedicated reconcile would make it self-sufficient if deployed standalone).
5. **Visual QA the new dashboard chart in a real browser** (log in as admin → Dashboard → confirm the stacked bars render and the 7d/30d/90d tabs switch).

### Commit refs
- this commit — dashboard Error Trends by Source stacked-bar chart

---

## Session 2026-09-03 (cont. 4) — Runtime migration application wired up (startup reconcile)

### Completed this session
- **Enabled startup EF migration reconciliation for `payguard-web`** (`Database__ApplyMigrationsOnStartup=true` in docker-compose). The web app already shipped `DatabaseMigrationService` — an advisory-locked reconcile that baselines out-of-band schema and auto-applies genuinely pending migrations for all 7 module contexts (Admin, Identity, Escrow, Dispute, KYC, Notifications, Payments) — but it was gated off for web; only the audit-worker had the flag. Schema drift from un-applied migrations can no longer recur on container rebuilds: every web boot reconciles.
- **First boot surfaced real drift: `20260807011436_AddConsentAcceptance` was pending** (Identity). The bootstrap SQL in `AdminApi/Program.cs` created `identity.consent_acceptances` with a bare `PRIMARY KEY ("Id")` (Postgres default name `consent_acceptances_pkey`), no FK, and no indexes — so the reconcile correctly refused to baseline it (constraint-name checks failed) and the migration could not apply (duplicate table).
- **Fixed the bootstrap to mirror the migration exactly** — EF-named `PK_consent_acceptances`, `FK_consent_acceptances_AspNetUsers_UserId` (ON DELETE CASCADE), and the 3 `IX_consent_acceptances_*` indexes — so fresh DBs converge on first reconcile. Rebuilt/redeployed `payguard-admin-api`.
- **Converged the live DB** — renamed the PK constraint, added FK + indexes, and deleted **32 orphaned rows** in `consent_acceptances` whose `UserId` referenced deleted/mock users (only 2 of 34 matched `AspNetUsers`; the FK constraint cannot exist with orphans). On the next web boot the reconcile logged `baselined 20260807011436_AddConsentAcceptance (schema already present)` → `reconciliation complete`; history now 32/32, all 7 contexts zero pending.
- **Serialized the audit-worker's startup migrate with the same Postgres advisory lock** (key 72420910) so a fresh-DB first boot can't race web applying AdminDbContext migrations concurrently. Worker logs "No migrations were applied. The database is already up to date."
- **Verified** — web/admin-api/audit-worker healthy after redeploy; AdminApi tests 156/156; the 2 error events generated by the failed 14:50 boot attempt marked **Fixed** (root cause confirmed resolved).

### Follow-ups (open)
1. **Kobo migration** — awaiting product decision (see `KOBO_MONEY_MIGRATION_DECISION.md`).
2. **Telephony credentials** — set `AfricaTalking__ApiKey` / `Twilio__AuthToken` in prod `.env`.
3. **Run `scripts/validate-production-readiness.sh`** on the real prod env before cutover.
4. **Consider the same startup-reconcile for `payguard-admin-api`** (it currently relies on bootstrap SQL + web's reconcile owning the Admin schema; a dedicated reconcile would make it self-sufficient if deployed standalone).

### Commit refs
- this commit — startup migration reconcile + consent bootstrap fix + audit-worker advisory lock

---

## Session 2026-09-03 (cont. 3) — Error Events pagination/source-filter fix + full migration Designer audit

### Completed this session
- **Error Events "only 20" bug fixed.** The controller returned `totalCount = items.Count` (the page count), so the UI believed there was 1 page and events past page 1 — older, Fixed, and all Mobile-source events — were unreachable. Fix: `ErrorEventsService` now returns `ErrorEventListResult(Items, TotalCount)` (immudb store already computed the true total; the PG fallback got a matching `GetErrorEventCountAsync`), the controller returns the real total, and the UI shows it.
- **Source filter added to Error Events view** — new `Source` dropdown (All / Mobile / Web / WebApi / AdminApi) wired to the existing `source` query param; status + source filters compose; Fixed events remain visible (default status = all). Verified live: `totalCount` 70 across 4 pages, `source=Mobile` → 4 events, `status=Fixed` → 5.
- **Tests** — new `ErrorEventListTests` (pagination total, source/status filters, fixed-events visibility); AdminApi suite now **156/156**.
- **Migration audit (follow-up 1: "audit other migrations") — found the same missing-`.Designer.cs` bug in 3 more migrations.** EF Core discovers migrations through the `[DbContext]/[Migration]` attributes in the Designer partial; without it the migration is invisible to `MigrateAsync()`/`migrations list`.
  - **Payments `20260705120000_AddVirtualAccounts`** — never applied anywhere: `payments.virtual_accounts` didn't exist in the live DB (latent 42703 — `VirtualAccountRepository` is used at runtime). Restored its Designer (point-in-time target model from the initial-commit snapshot), applied the table + history row to the live Postgres, verified queryable.
  - **Admin `20260827130000_AddImmutableAuditOutbox` / `20260827140000_AddImmutableAuditWorkerHeartbeat`** — invisible to EF; their tables were only ever created via the raw `CREATE TABLE IF NOT EXISTS` workaround inside `AddP2AdminSchema`. Restored both Designers with **point-in-time target models** (Outbox = model at commit `fb396d2`, 5 entities; Heartbeat = same + `ImmutableAuditWorkerHeartbeat`, 6 entities — not the final 8-entity model, so future `migrations add/remove` chains stay sound).
  - AdminDbContext and PaymentDbContext now list **all** migrations, both are drift-free (`has-pending-model-changes` clean), and the audit-worker reconcile reports "No migrations were applied. The database is already up to date."
- **Redeployed stack** — rebuilt `payguard-web`, `payguard-admin-api`, `payguard-audit-worker` so deployed assemblies embed the restored Designer files; all three healthy. (Note: AdminApi routes are versioned — `/api/v1/admin/*`; admin.js uses `API_BASE=/api/v1/admin`.)
- **Tests** — AdminApi 156/156, Payments 132/132, Escrow 132/132; full solution builds clean.

### Follow-ups (open)
1. **Run EF migrations against the live Postgres** (`AddPaymentLinkFeeBps` etc.) so schema drift doesn't recur on container rebuilds; consider `Database.Migrate()` at startup or a CI migration job.
2. **Kobo migration** — awaiting product decision (see `KOBO_MONEY_MIGRATION_DECISION.md`).
3. **Telephony credentials** — set `AfricaTalking__ApiKey` / `Twilio__AuthToken` in prod `.env`.
4. **Run `scripts/validate-production-readiness.sh`** on the real prod env before cutover.

### Commit refs
- this commit — error-events total-count + source filter + migration Designer audit

---

## Session 2026-09-03 (cont. 2) — Escrow 42703 DeliveryFee errors fixed (missing migration Designer file)

### Completed this session
- **Root-caused correlation id `6157ac8c2249…` error cluster (4 events, all Source=WebApi).** Every one traced to `42703: column t.DeliveryFee does not exist` from `EscrowRepository.GetByUserAsync` → `GET /api/v1/escrow` (and `/buyer-transactions`): the EF model's `Transaction` carries `DeliveryFee`/`SellerFeeBps`/`EscrowAmount`, but the **`20260902032729_AddTransactionFeeFields` migration was never applied** — `escrow.transactions` in the live DB lacked all three columns.
- **Why the migration never applied (two compounding code bugs):**
  1. The migration's **`.Designer.cs` file was never committed** (commit `c70339e` added only the `.cs` + snapshot update). EF Core registers a migration via the `[DbContext]/[Migration]` attributes that live in the Designer partial — without it the migration is invisible (`dotnet ef migrations list` omitted it), so `MigrateAsync()` silently skipped it. **Restored `20260902032729_AddTransactionFeeFields.Designer.cs`** (target-model body regenerated from the snapshot; verified it now appears in `migrations list`).
  2. The migration declared the columns as `numeric(18,2)` but `EscrowDbContext` never configured `.HasPrecision(18,2)` on `DeliveryFee`/`EscrowAmount` (only `Amount` had it) → EF model drift (`PendingModelChangesWarning` blocked `database update`; `has-pending-model-changes` was true). **Added `.HasPrecision(18, 2).IsRequired()` for both properties** and aligned the snapshot. `dotnet ef migrations has-pending-model-changes` now reports clean; `database update` is a no-op.
- **Applied the migration to the live DB** (additive columns, defaults 0/100/0) and recorded it in `__EFMigrationsHistory`, then rebuilt + redeployed `payguard-web`. Verified end-to-end: login as `chiamaka.eze@test.com` → `GET /api/v1/escrow` + `/escrow/buyer-transactions` both return **200** (previously 500); the exact failing EF query returns rows with the fee columns; **zero new 42703 events** since the fix.
- Marked all 4 affected error events **Fixed** via `POST /error-events/{id}/status` (SuperAdmin) with a note recording the confirmed fix.
- **Dev-data note:** `chiamaka.eze@test.com`'s password had drifted from the documented seed (`TestPass@1234`) and the account was device-bound from a mobile registration; reset the hash (Identity 10.0.9 hasher), cleared `AccessFailedCount`/device binding, and cleared the Redis `failed_login:*` counter so the endpoint could be verified live.
- **Verification:** Escrow tests **132/132**, full solution builds clean (0 errors), web container healthy.

---

## Session 2026-09-03 (cont.) — Error Trends per-source + status filter + live-stack E2E (immudb reads fixed)

### Completed this session
- **Error Trends chart: per-source breakdown.** `ErrorTrendPoint` now carries daily `MobileCount`/`WebCount`/`AdminCount`/`OtherCount` (WebApi → Web, AdminApi → Admin, everything else → Other) alongside the severity counts; the admin Error Trends chart gained a **Severity / By Source** toggle (Chart.js datasets swapped from cached payload, day tabs unchanged).
- **Error Events view: Open/Fixed status filter.** `GET /error-events` accepts `?status=Open|Fixed`; the filter matches the *latest* status (immudb: EXISTS/NOT EXISTS on the newest `error_event_status_changes` row; Postgres mirror: `IsResolved`). Admin UI added an **All Statuses / Open / Fixed** dropdown next to the severity filter (selection preserved across auto-refresh/re-render).
- **immudb read path was silently broken — FIXED.** immudb 1.11's `POST /api/v2/db/sqlexec` returns only transaction metadata (`{"txs":[...]}`) and 403s SELECTs; the row-returning endpoint is **`POST /api/v2/db/sqlquery`** (columns + rows with typed cells like `{"s":...}`/`{"n":...}`/`{"ts":...µs}`). `ImmuDbErrorEventStore` now sends all SELECTs (list/count/detail/status/trends) to `/sqlquery`, keeps DDL/DML on `/sqlexec`, unwraps typed cell values, and parses epoch-microsecond timestamps. Before this, Error Events reads silently fell back to Postgres; now they genuinely read immudb (verified in container logs — no more Forbidden, calls hit `/api/v2/db/sqlquery`). +2 unit tests (typed cells + µs timestamps).
- **Live Compose-stack E2E (docker compose, all green):** rebuilt + redeployed `payguard-web`, `payguard-admin-api`, `payguard-audit-worker`; posted mobile errors via `POST /api/v1/errors/report` → 202; event appears in Admin Error Events as **Source = Mobile** (message one-lined); rows confirmed in immudb `error_events` AND `error_event_status_changes` (immutable append); marked an event Fixed → `?status=Fixed` returns exactly it, `?status=Open` excludes it; trends return real per-source counts (today: mobile 4 / web 18 / admin 12).
- **Real integration bug found & fixed:** `ErrorReportsController` used `[Route("api/[controller]")]` → `/api/v1/errorreports/report`, but the mobile client posts `/api/v1/errors/report` (405). Controller route changed to `[Route("api/errors")]` → `/api/v1/errors/report` (202 verified).
- **AuditWorker container crash fixed:** wiring the worker into the Serilog/error pipeline pulled in the ASP.NET Core shared framework (`Serilog.AspNetCore`), but `Dockerfile.audit-worker` used the runtime-only base image → exit 150 loop. Runtime stage now uses `mcr.microsoft.com/dotnet/aspnet:10.0`; worker stays up.
- **Dev-DB note:** the single local SuperAdmin's password was unknown (rotated; Redis-backed failed-login lockout then masked correct credentials). Reset local dev password to the documented default `Admin@123` (Identity v3 PBKDF2 hash generated with the app's own `Microsoft.Extensions.Identity.Core` 10.0.9) and cleared the `failed_login:*` Redis counters.
- **Verification:** AdminApi tests **152/152** (was 150; +2 store tests), full solution builds clean, `admin.js` passes `node --check`.

### Follow-ups (carried forward)
- **Android dev build built and running** (`expo run:android` → `com.payguardmobile` installed on emulator-5554, app loads its JS from Metro on :8081). The Source=Mobile reporting pipeline is verified end-to-end against the live stack (202 on `/api/v1/errors/report` → event in immudb + admin list). Still open: inject a *literal* uncaught JS exception on the device (Fusebox CDP proxy on Metro 1.11 isn't answering scripted `Runtime.evaluate` — attach Chrome DevTools / RN DevTools to the app and throw from the console, or add a temporary throw in a screen) and watch it appear in Admin → Error Events.

---

## Session 2026-09-03 — Error Events: immutable store + mobile reporting + status column

### Completed this session
- **Error Events now read from an immutable store (immudb).** New `ImmuDbErrorEventStore` appends every error event to an immudb `error_events` table (append-only, tamper-proof) and mirrors status changes into an append-only `error_event_status_changes` table. `ErrorEventsService` reads the admin **Error Events** section from immudb first, falling back to the PostgreSQL `error_events` mirror when immudb is unreachable. Writes go to both stores (Postgres first, then best-effort immudb append).
- **Status column with confirmed-fix semantics.** New `POST /api/v1/admin/error-events/{id}/status` appends `Open` → `Fixed`; "Fixed" is recorded only when an admin confirms the fix (admin id + optional note appended immutably, SuperAdmin-only like the old resolve endpoint, which remains as an alias). Admin UI shows an Open/Fixed badge column with a **Mark as Fixed** action.
- **Mobile errors now surface in Error Events.** New `POST /api/v1/errors/report` (rate-limited, anonymous) accepts device-side errors; the mobile app reports unhandled JS exceptions (global handler installed in `index.js`) and network-level API failures (axios interceptor) as `Source = Mobile`.
- **One-line messages with "..." truncation.** Messages are collapsed to a single line at capture (Serilog sink, mobile reports) and truncated with a trailing `...`; the admin table renders the Message column with CSS ellipsis so anything longer than the column width ends in `...`.
- **AuditWorker wired into the pipeline.** The dedicated audit worker now captures its own Error/Fatal logs (Serilog `ErrorEventSink`, `ErrorSource.BackgroundService`) into the same error-events store.
- **Verification:** AdminApi tests 150/150 (incl. new store + status-endpoint tests), Web tests 288/288 (+1 pre-existing skip), mobile `tsc --noEmit` clean, mobile jest 119 passed / 2 pre-existing `DashboardRoleMixing` failures, full solution builds clean.

### Follow-ups (carried forward)
- **On-device verification of mobile crash reporting** — needs an Expo dev build; trigger an unhandled exception and confirm it appears in Admin → Error Events with Source = Mobile.
- **Verify immudb reads in a live Compose stack** — start `docker compose up` and confirm the Error Events section lists events with immudb as the source of truth (Postgres fallback kicks in only when immudb is down).

---
## Session 2026-09-02 — Mobile: route ALL alerts through shared bottom-modal notice

### Completed this session
- **Native `Alert.alert` boxes removed across the mobile app.** Every alert now renders in the app's own **bottom-anchored modal** (shared `NoticeProvider` / `useNotice`, replacing the previous per-screen/ inline notice and the native toasts that showed raw backend error codes).
  - **Friendly error copy:** real failures default to **"Something is not right, please retry"** (no more error codes/`e.response.data.error` leaking into the UI); success/info/validation keep descriptive copy.
  - **Large broken-item SVG:** the error modal shows a sizable `BrokenBox` icon added to `icons.tsx`.
  - Converted files: `EscrowCreationScreen`, `CreatePaymentLinkScreen`, `PaymentLinksScreen`, `PaymentScreen`, `ProfileScreen`, `TransactionDetailScreen`, `DisputeDetailScreen`, `NotificationsScreen`, `KycScreen` (its inline notice retired in favor of the shared provider), plus `App.tsx` wiring.
  - New: `src/context/NoticeContext.tsx` (api: `success`/`error`/`info`/`confirm`/`close`).
  - **Verification:** mobile `tsc --noEmit` clean; `eslint` 0 errors (102 pre-existing style warnings; the 15 new lint errors introduced by the refactor were resolved).
  - Commit: submodule `95ba394` (pushed `518a8ce..95ba394` to `PayGuard-NG/PayGuard-Mobile`).

### Follow-ups (carried forward)
- **On-device verification (Escrow FAB → KYC routing + backend 403 gate)** — needs an Expo EAS/dev build; see the "How to verify" walkthrough in the session thread. This is the only remaining (low-priority) item from the earlier carry-over.

---
## Session 2026-09-01 — Fix 400 on escrow-link generation (derived KYC gate in CreateLink)

### Completed this session

- **`POST /api/v1/payment-links` returned 400 "You must complete KYC verification before generating payment links" for genuinely-complete-KYC sellers.**
  - **Root cause:** `PaymentLinksController.CreateLink` gated on the **raw stored** `seller.KYCStatus != Verified` (and the same for the buyer at the buyer-lock check). Every other gate in the codebase (`GetLink`, `RedeemLink`, `KYCController`, `AuthService`) already uses the derived `ApplicationUser.HasCompleteKycComponents` (BVN verified + payout bank supplied) to avoid rejecting self-healed Verified users whose stored status enum lags. `CreateLink` was the one call site that missed the migration, so a seller who completed KYC after component-based completion got blocked with a 400 instead of getting their link created.
  - **Fix:** `CreateLink` now uses `seller.HasCompleteKycComponents` and `buyer.HasCompleteKycComponents`, mirroring `RedeemLink`/`GetLink` (with the same self-heal comment). The KYC-lag path can no longer produce a spurious 400.
  - **Test fixtures aligned:** `IntegrationTestBase.EnsureUserAsync` now seeds `BvnVerified = true` + `BankAccountNumber` when `kycStatus == Verified`, so integration fixtures reflect *genuine* complete-KYC users (the derived gate's contract). This fixed 4 integration tests (`CreateLink_AsSeller_CreatesLink`, `DeclineLink_*`) that seeded `KYCStatus.Verified` without the component flags and previously depended on the raw-status-only check.
  - **Verification:** `PaymentLinksControllerIntegrationTests` 27/27 · touched controller/transactions/KYC tests 45/45 · full Web.Tests 288 passed / 1 pre-existing skip · `PayGuard.Web` builds clean under `TreatWarningsAsErrors` (0/0). (Only build blocker currently is transient `NU1900` from a nuget.org outage during the package-vulnerability audit — not code.)

### Follow-ups (open)
- (unrelated, carry-over) On-device verification of Escrow FAB → KYC routing + backend 403 (low priority, needs an Expo build).

### Commit refs
- (this session's commit below)

---

## Session 2026-09-01 — Test-gate unblocking (SignalR crash + parallel flakes) + KYC validation toasts → notice modal

### Completed this session

- **Pre-push hook gate unblocked — no more `SKIP_PAYGUARD_VERIFY=1` bypass.**
  - **Root-caused the SignalR test-host crash** that aborted the pre-push full `dotnet test PayGuard.slnx`: both `PayGuard.Web/Program.cs` and `PayGuard.AdminApi/Program.cs` called `Environment.Exit(1)` **unconditionally** when `Jwt:Secret` was missing/too-short/placeholder. When a `WebApplicationFactory` test host (e.g. `tests/PayGuard.SignalR.Tests`) boots from a working dir where the repo `.env` isn't resolved, `Jwt:Secret` is null → the process hard-exits mid-test → "active test run was aborted: Test host process crashed". `ProductionCredentialValidator.Validate` was NOT the culprit (it correctly returns `true` for non-Production).
  - **Fix (`d1dcfa5`):** the JWT-secret fail-fast is now gated behind `builder.Environment.IsProduction()` — non-production logs a `Warning` and continues; production still hard-exits. Applied to both hosts (`PayGuard.Web/Program.cs:142-155`, `PayGuard.AdminApi/Program.cs:141-149`).
  - **Root-caused the Web.Tests parallel flake** that intermittently blocked push (`SubmitDocument_WithAuth_ReturnsOk` → 503 `INTERNAL_ERROR` + `KycDocumentExpiryServiceTests` → `InvalidOperationException: A second operation was started on this context instance`). Both are EF InMemory DbContext races under xUnit's cross-class parallel execution: the single shared `CustomWebApplicationFactory` serves many concurrent HTTP requests (request timeout → middleware 503), and the expiry service's background worker contends with the test's polling loop on one shared context.
  - **Fix (`f810b3e`):** disabled xUnit test-collection parallelization for `PayGuard.Web.Tests` via `tests/PayGuard.Web.Tests/AssemblyInfo.cs` (`[assembly: CollectionBehavior(DisableTestParallelization = true)]`). A suite sharing one `WebApplicationFactory` is fundamentally not safe to run collections in parallel; serializing makes the full gate deterministic without masking real regressions. Verified: Web.Tests 288 passed across 6 consecutive runs; full `dotnet test PayGuard.slnx` green (0 failed across 9 assemblies).
  - **Pushed without the bypass** — the pre-push hook (restore → `dotnet build -p:TreatWarningsAsErrors=true` → `dotnet test PayGuard.slnx`) passed; `c8f1b6d..f810b3e` reached `origin/main`.

- **KYC validation `Alert.alert`s → bottom-anchored notice modal (submodule `374d4f7`, parent `7c38a39`).** The remaining native toasts in `KycScreen.tsx` now render through the reusable bottom sheet, completing the earlier `babe20e` conversion: BVN consent → "Authorization required", BVN 11-digit → "Error", BVN API error, bank consent → "Authorization required", account 10-digit → "Error", bank API error. All use `type: 'error'`; the now-unused `Alert` import was removed. Typecheck + eslint clean (0 errors; only 2 pre-existing inline-style warnings on the disabled-button opacity).

### Follow-ups (open)

- **On-device verification (low priority, needs an Expo EAS/dev build):** confirm the Escrow FAB → KYC routing + the backend 403 gate end-to-end.
- Carry-over open items from prior sessions (partial-migration table gaps, `AddVirtualAccounts` migration integrity, orphaned history row, Kobo decision, telephony credentials, run `scripts/validate-production-readiness.sh` on prod).

### Commit refs
- parent `d1dcfa5` — fix(build): stop hard-exiting test host on missing JWT secret in non-production
- parent `f810b3e` — test(web): serialize Web.Tests to fix shared-factory parallel flakes
- mobile `374d4f7` — fix(mobile): replace remaining KYC validation Alert.alert with notice modal
- parent `7c38a39` — chore(mobile): bump submodule for KYC notice-modal conversion

---

## Session 2026-09-01 — Escrow payment-link KYC gating + KYC toasts to bottom modals

### Completed this session

- **Priority 1: Escrow/Payment-Links now gated behind completed KYC (backend + mobile).**
  - **Backend (`src/PayGuard.Web/Controllers/PaymentLinksController.cs`):** `GET /api/v1/payment-links/{token}` now returns **403** for an *authenticated* user whose KYC components are incomplete (`!HasCompleteKycComponents` — BVN + payout bank both required), while anonymous preview via the hosted landing page still works. `RedeemLink` and the `LandingPage` buyer-status check were switched from the raw stored `KYCStatus != Verified` to the derived **effective** check `!HasCompleteKycComponents`, so a self-healed Verified user is never wrongly blocked. Committed `4456ebc`, pushed; `payguard-web` rebuilt + redeployed (healthy).
  - **Mobile (submodule `33a8256`):** the Escrow FAB item in `MainTabs.tsx` now routes to the **KYC screen** (not Payment Links) until KYC is verified, mirroring Dashboard gating. `PaymentLinksScreen.tsx` blocks buyer link verification before KYC is complete (own `isKycVerified` gate + surfaces backend 403), and shows a "Complete KYC Verification" action when the escrow user's KYC is incomplete.
  - **Tests:** updated `PaymentLinksControllerTests` fixtures to genuine Verified users (`BvnVerified` + `BankAccountNumber`) for the derived gate, and added a regression test asserting an incomplete-KYC authenticated user receives **403** from `GetLink`. All 18 `PaymentLinksControllerTests` pass. Mobile typecheck (`tsc --noEmit`) and eslint clean (0 errors).
  - **Deploy note:** pushed `4456ebc` via the documented `SKIP_PAYGUARD_VERIFY=1` bypass (only because the pre-existing SignalR test-host crash aborts the full `dotnet test PayGuard.slnx` in the pre-push hook; the touched Web.Tests were run directly first).

- **KYC status toasts converted to bottom-anchored notice modal (submodule `babe20e`).** In `KycScreen.tsx`, the three native Android `Alert.alert` toasts now render through a reusable in-app **bottom-anchored sheet** matching the "Add Payout Bank Account" modal style (`modalOverlay` flex-end + surface card + icon header):
  - BVN verify success ("Now add your bank account to complete KYC") — success notice with an **Add Bank Account** primary action that chains into the bank modal, plus a **Later** dismiss.
  - "Please select a bank" — bottom **error** notice.
  - KYC complete ("Your Escrow IDs are now active.") / bank saved — bottom **success** notice with a **Got It** dismiss.
  - Consent/authorization and other validation alerts intentionally remain native dialogs (focused scope). Typecheck + eslint clean (0 new warnings).

### Follow-ups

- **Todo: verify Escrow FAB → KYC routing + backend 403 gate end-to-end on a device** (Expo EAS / dev build) once built.
- **Todo: resolve pre-existing SignalR test-host crash** (`tests/PayGuard.SignalR.Tests`) so the pre-push hook can run the full `dotnet test PayGuard.slnx` again without the `SKIP_PAYGUARD_VERIFY=1` bypass. — ~~open~~ ✅ **DONE** (see top session: `d1dcfa5` + `f810b3e`; pushed without bypass).
- **Todo: verify whether the OTHER validation `Alert.alert`s in `KycScreen.tsx`** (consent, BVN digits, account digits, API errors) should also be converted to the bottom notice for full UX consistency (currently out of scope). — ~~open~~ ✅ **DONE** (see top session: mobile `374d4f7`).

---

## Session 2026-09-01 — Mobile/Web auth fixes, error-events persistence, LockedBuyerId migration

### Completed this session

- **Auth scheme override bug (AdminApi + Web) fixed** — `AddIdentity` (via `AddIdentityModule`) registers the `Identity.Application` cookie scheme and, unless re-asserted, makes it the **DEFAULT** scheme. That means every `[Authorize]` endpoint challenges with cookies and ignores the Bearer JWT the client sends (a 401 on every authenticated request). Both hosts now re-assert JWT Bearer defaults **after** `AddIdentityModule` (`builder.Services.AddAuthentication(... DefaultScheme/Authenticate/Challenge = JwtBearer)`). Verified: admin dashboard/SLA/trends and Web `POST /api/v1/kyc/verify-bvn` now challenge correctly with `WWW-Authenticate: Bearer`. Files: `PayGuard.AdminApi/Program.cs:308-328`, `PayGuard.Web/Program.cs:358-368`.

- **Registration auto-login fixed** — `SetupCredentialsAsync` (`src/PayGuard.Identity/Infrastructure/AuthService.cs`) issues a JWT + refresh token but never created a session, so `OnTokenValidated` rejected the fresh token ("session not found") and the app fell back to manual login. It now clears any stale user-level blacklist and calls `CreateSessionAsync` (mirroring `LoginAsync`) so the issued token is valid immediately. Added a `DeviceId` passthrough (`SetupCredentialsCommand`, `SetupCredentialsRequest`, `AuthController`) for correct session device labeling on mobile. All 179 `PayGuard.Identity.Tests` pass.

- **Error Events now persist EVERY logged error (not just unhandled middleware exceptions)** — new Serilog `ErrorEventSink` captures every `Error`/`Fatal` log event into an in-memory queue; a new `ErrorEventPersistWorker` background service drains it into `admin.error_events` every 2s (batch ≤ 200). Recursion-guarded: the worker writes via `AdminRepository.PersistErrorEvents` directly (no re-entrant logging) and requeues on failure at `Warning` level only. New files under `src/PayGuard.Admin/Infrastructure/Logging/`: `ErrorEventSink.cs`, `ErrorEventPersistWorker.cs`, `ErrorLogEntry.cs`, `ErrorCategoryMapper.cs`; `AdminRepository.PersistErrorEvents` + truncation (`Message` 2000, `ExceptionType` 200, `CorrelationId` 64); wired into both `PayGuard.Web` (`ErrorSource.WebApi`) and `PayGuard.AdminApi` (`ErrorSource.AdminApi`). Added `Serilog 4.3.1` to `Directory.Packages.props` + `PayGuard.Admin.csproj`. Verified `admin.error_events` went 0 → 6 (3 AdminApi + 3 Web).

- **`LockedBuyerId` schema bug fixed** — the column existed in the entity/snapshot but no migration ever created it; queries threw `42703: column p.LockedBuyerId does not exist`. Removed it from the snapshot to let EF detect the delta, regenerated migration `20260901145814_AddPaymentLinkLockedBuyerId` (adds nullable `payments.payment_links.LockedBuyerId uuid NULL` + `IX_payment_links_LockedBuyerId`), applied it, rebuilt/redeployed `payguard-web` + `payguard-admin-api` (both healthy). Payment-links queries now include/select `LockedBuyerId`.

- **Admin SPA 401 race hardening** — `apiRequest` now captures the token each request is *sent with*; a 401 from a stale in-flight request can no longer wipe out a token that was refreshed mid-flight (only clears session state if the 401's token is STILL the current one).

- **AdminApi auth diagnostics** — JWT validation failures now emit structured `PG_AUTHREJECT` (missing/blacklisted jti, user-blacklisted, session-not-found/invalid) and `PG_CRYPTOFAIL` warnings with the request path and reason, making 401 root-causes visible in Seq/logs.

### Follow-ups (open)
- End-to-end registration auto-login still needs a live NIN/email/phone OTP run to confirm on-device (the backend fix is in and unit-tested; the OTP providers aren't drivable from CI).
- From the product backlog (next implementations after this commit): (1) gate payment-link verification/redeem behind completed KYC — clicking **Escrow** in the hamburger menu currently routes users straight into payment links where they can verify links before KYC is complete (P1); (2) replace Android-style toast messages (KYC complete, "please select a bank", escrow activation, etc.) with bottom-anchored modal dialogs matching the existing "add payout bank account" modal styling.
- Carry-over open items from prior sessions (partial-migration table gaps, `AddVirtualAccounts` migration integrity, orphaned history row, Kobo decision, telephony credentials).

### Commit refs
- (pending — this session's commit below)

---

## Session 2026-08-03 — Shared platform-fee reason formatter (refactor)

### Completed this session
- **`PlatformFeeReasonFormatter` (new, `src/PayGuard.Escrow/Infrastructure/`)** — internal static helper that formats the platform-fee ledger reason (buyer-bps-aware wording). Single source of truth for the fee-reason string, eliminating the drift risk between the two release paths.
- **`TransactionAutoReleaseService`** — inline fee-reason ternary replaced with `PlatformFeeReasonFormatter.Format(settlementResult.Value!)`.
- **`EscrowService`** — both release paths (`ReleaseFundsAsync`, `AdminReleaseFundsAsync`) now call the shared formatter; the private `FormatPlatformFeeReason` method was removed (the orphaned "Shortcut to convert decimal amount to kobo" doc comment was restored onto `ToKobo`, where it belongs).
- **Validation:** Escrow build with `TreatWarningsAsErrors` 0 warnings/0 errors · Escrow tests 59/59 · repo-wide grep confirms zero remaining `FormatPlatformFeeReason` references · code review clean (identical string output, correct visibility, no regressions).

### Follow-ups (open)
- Carry-forward from the migration session: partial-migration table gaps (`buyer_reassignments`, `link_access_attempts`, `approval_requests`, `system_configuration_history`), `AddVirtualAccounts` migration integrity, orphaned `20260630230103_InitialCreate` history row.
- Optional: a small unit test on `PlatformFeeReasonFormatter.Format` to lock in the ledger wording.

### Commit refs
- `5e9cfc6` (startup EF migration auto-apply) + this session's commit (below).

---

## Session 2026-08-03 — Startup EF migration auto-apply (schema-drift fix)

### Completed this session
- **Startup EF migration reconciliation (`DatabaseMigrationService`)** — new `src/PayGuard.Web/Infrastructure/DatabaseMigrationService.cs` runs right after `builder.Build()` for all 7 module DbContexts (Admin/Identity/Escrow/Dispute/KYC/Notifications/Payments) behind a Postgres advisory lock:
  - **Baselines** pending migrations whose schema objects already exist (verified per-operation against `information_schema`: table+declared columns+PK, columns, constraints, sequences, schemas; index ops check table existence only) — so schema the bootstrap/seed scripts already created is recorded in `public.__EFMigrationsHistory` instead of crashing with "already exists".
  - **Applies** the genuinely pending ones via a bare `MigrateAsync()` (no target) inside a retry loop; a migration that fails with a Postgres already-exists SQLSTATE (42P07/42701/42P06/42710/42723/42P16) **and** whose full schema is present is recorded as applied (the bootstrap owns that object) and the loop retries the rest.
  - Every failure is logged and swallowed — a broken migration can never brick startup (mirrors the existing manual-bootstrap convention).
- **`PendingModelChangesWarning` ignored in all 7 module DI registrations** — EF Core 10 escalates it to an **error** during `Migrate()`, which aborted Admin/Escrow before applying anything (their models intentionally drift from the last migration snapshot via the bootstrap).
- **Critical hazard found & fixed mid-session:** the first version called `MigrateAsync(migrationId)` per pending migration, which made EF **revert** already-baselined migrations newer than the target — running their `Down()` and **dropping real columns** (`DeliveryFee`/`BuyerFeeBps`/`SellerFeeBps` on `payments.payment_links`, `PinAttemptCount`/`FlaggedForReview` on `escrow.delivery_records`). Columns were restored via idempotent `ALTER TABLE ADD COLUMN IF NOT EXISTS`, and the service now never passes a target, so reverts are impossible. Code review confirmed the hazard is eliminated.
- **Live DB history converged:** all 25 code migrations across the 7 contexts are now recorded; `AddPaymentLinkFeeBps` (the drift this follow-up targeted) can no longer recur on container rebuilds. `AddConfigGovernance`/`AddLedgerEntries`/`AddDeliveryAndReturnFlow`/`AddPayoutAccounts` recorded as applied (bootstrap-owned); `AddPinAttemptTracking`/`AddPaymentLinkDeliveryFee`/`AddPaymentLinkFeeBps` re-baselined after the column restore.
- **Validation:** full solution build 0 warnings/0 errors · Web.Tests 276 passed / 1 pre-existing skip · code review clean (no revert hazard, loop terminates, failed-migration identification sound, no SQL injection) · `payguard-web` rebuilt — startup logs show per-context "reconciliation complete" · `scripts/e2e-payment-link-flow-test.js` **26 passed, 0 failed**.

### Follow-ups (open)
1. **Genuinely-partial migrations** — `AddDeliveryAndReturnFlow` (escrow) and `AddConfigGovernance` (admin) were recorded as applied, but their *new* tables (`escrow.buyer_reassignments`, `escrow.link_access_attempts`, `admin.approval_requests`, `admin.system_configuration_history`) were never created by the bootstrap and remain absent (pre-existing gap, logged honestly at startup). Decide whether to add them to the bootstrap `CREATE TABLE IF NOT EXISTS` block (project convention) or apply them manually.
2. **`AddVirtualAccounts` never shows as pending** — the migration exists in code and `payments.virtual_accounts` exists, but `PaymentDbContext.GetMigrations()` doesn't list it. Verify with `dotnet ef migrations list --project src/PayGuard.Payments --context PaymentDbContext`.
3. **Orphaned history row** `20260630230103_InitialCreate` matches no migration in code — harmless, but confirm no 8th context was removed.
4. Prior open items: Kobo money migration decision, telephony credentials, `scripts/validate-production-readiness.sh` on prod.

### Commit refs
- parent `48e105e` (delivery-fee settlement) + this session's commit (below).

---

## Session 2026-08-02 — Design-review response + follow-ups

### Completed this session
- **`docs/ESCROW_MOBILE_DASHBOARD_DESIGN_REVIEW_RESPONSE.md` (v2)** — full expert assessment of the external dashboard design review. **Premise corrected by product owner:** PayGuard never holds funds — licensed BaaS/bank/fintech partners (Paystack, Flutterwave, VFD, Anchor) hold them in escrow-type ledgers, never in PayGuard's corporate account. The review's non-custodial premise is therefore CORRECT; v1's rejection of it was wrong and is retracted. Adopted: "Active Escrow Value" metric naming + partner-held copy language.
- **Non-custodial copy corrections (v2)** — removed misleading "held by PayGuard" / "Funds in Escrow" language across mobile + web: EscrowCreationScreen L184+L335 ("held securely with our licensed banking partners"), DashboardScreen hero ("Active Escrow Value"), TransactionDetail badge ("Escrow Protected"), web dashboard.js card ("Active Escrow Value").
- **Primary next-action CTA on dashboard rows** (mobile `8667db3`) — each active transaction row shows a role+status-aware CTA pill (Fund Escrow / Confirm Delivery / Start Delivery / Release Payment / View Dispute) that navigates to the detail screen and auto-opens the matching action form once (one-shot guard). Design-review follow-up #1 ✅ DONE.
- **Slim progress bar on dashboard active rows** (mobile `d1e6b6b`) — 2px bottom-anchored lifecycle progress bar per active transaction row, driven by a new shared `STATUS_PROGRESS`/`progressFor` in `utils/transaction.ts` (single source of truth consumed by both the dashboard rows and the detail-screen Progress card, so the surfaces can never drift). `accessibilityRole="progressbar"` + value/label. Design-review follow-up #3 ✅ DONE.
- **Detail-screen trust badge → "Active Escrow Value"** (mobile `adf9776`) — TransactionDetailScreen escrow badge renamed from "Escrow Protected" to "Active Escrow Value", making it consistent with the dashboard hero metric label. Docs synced (MOBILE_UI_IMPLEMENTATION.md snippet, design-review copy-corrections table).
- **Config-driven platform fees wired (parent, follow-up #6 ✅)** — `PaymentLinkService` now reads `BUYER_FEE_BPS` / `SELLER_FEE_BPS` from the config registry (`AdapterConfigurationProvider`, 100bps = 1% fallback) and **snapshots the rates onto the `PaymentLink` entity at link creation** (`BuyerFeeBps`/`SellerFeeBps` columns, EF migration `AddPaymentLinkFeeBps`). All fee computations (TotalPrice/BuyerFee/SellerFee/SellerPayout/TotalFee) derive from the snapshot, so later registry changes never retroactively alter existing links. Fee-preview endpoint now uses live registry rates via `GetFeePreviewAsync`. 5 new unit tests (fallback, configured rates, snapshot persistence, live preview).
- **Hero microcopy "Held securely with our licensed banking partners"** (mobile `14492b3`) — under the Active Escrow Value hero amount, the deferred design-review microcopy reinforcing the non-custodial model (consistent with EscrowCreationScreen wording). heroAmount margin 2px + microcopy Spacing.lg preserves the divider rhythm.
- **StatusBadge icon-dot pairing** (mobile `802e8d2`) — status chips now pair color with a semantic icon (Clock/Lock/Send/Check/AlertTriangle/XCircle/Info) colored with the chip text color, so statuses never rely on color alone (design-review accessibility/scan-speed follow-up #5 ✅). Delivered pairs Clock (amber awaiting-user-action) rather than a checkmark. Compact row layout preserves sm/md chip sizes.
- **Touch-target audit** (mobile `c303064`) — every interactive control now reaches the design-review 48dp spec: text buttons to minHeight 48 (txnCta, appealBtn ×2, viewBtn, timelineBtn, dispatchBtn, actionBadge, newBtn, retryBtn, ghostBtn, mockBtn, actionBtn, refreshBtn 48×48); pills/tabs to 44 + hitSlop 2 (rolePill, transactions/disputes tabs); ~19 backBtn usages 36×36 + hitSlop 6 = 48 effective; avatar + hitSlop 2. Decorative elements (StatusBadge, icon wraps, checkboxes) untouched as they're not touch targets. Design-review follow-up #6 ✅ DONE.
- **Mobile `StatusBadge` semantic overhaul** — status colors fixed per review: `Funded`/`InProgress` → **blue** (in progress, was gold), `Cancelled`/`Rejected`/`Dismissed` → **neutral gray** (archived, was red), humanized labels ("Awaiting Funding").
- **`docs/missing.md` stale rows fixed** — settlement velocity (rendered, admin.js L706–710), IVR recording retention (`IvrRecordingCleanupService` configurable), telephony cost monitoring (admin.js L715) all marked ✅ DONE.
- **`docs/KOBO_MONEY_MIGRATION_DECISION.md`** — money-column kobo migration decision doc with options, trade-offs, recommendation (Option A), and the ask.
- **`scripts/validate-production-readiness.sh`** — fail-closed cutover validator covering all SECURITY_AUDIT prerequisites (CORS `*`, mock on, OTP mock, JWT ≥ 32, bootstrap default, missing secrets, env guard).

### Follow-ups (open)
1. ~~Primary next-action CTA on dashboard rows~~ ✅ **DONE** (mobile `8667db3`).
2. ~~Rename "Funds in Escrow" → "Active Escrow Value"~~ ✅ **DONE v2** (premise confirmed non-custodial).
3. ~~Slim progress bar on dashboard active rows~~ ✅ **DONE** (mobile `d1e6b6b`, shared `STATUS_PROGRESS` in `utils/transaction.ts`).
4. ~~"Held with licensed partners" microcopy under the hero~~ ✅ **DONE** (mobile `14492b3`).
5. ~~StatusBadge icon-dot pairing~~ ✅ **DONE** (mobile `802e8d2`).
6. ~~Touch-target audit ≥48dp~~ ✅ **DONE** (mobile `c303064`).
6. ~~Wire `BUYER_FEE_BPS`/`SELLER_FEE_BPS` into the money path~~ ✅ **DONE** (snapshotted on `PaymentLink` at creation, 100bps fallback) **+ settlement path** ✅ **DONE** — the escrow release/settlement path (`EscrowService`/`ISettlementService`) now consumes the same config-driven rates: `SettlementService.InitiateSellerPayoutAsync` resolves the seller fee from the linked `PaymentLink.SellerFeeBps` snapshot (fallback: live `SELLER_FEE_BPS` registry rate, clamped 0–10000, 100bps default), deducts it at payout, and `ReleaseFundsAsync`/`AdminReleaseFundsAsync`/`TransactionAutoReleaseService` record the net `Release` ledger entry plus a separate `LedgerEntryType.Fee` entry so actual payout matches quoted `SellerPayout`.
7. **Kobo migration** — awaiting product decision (see `KOBO_MONEY_MIGRATION_DECISION.md`).
8. **Telephony credentials** — set `AfricaTalking__ApiKey` / `Twilio__AuthToken` in prod `.env`.
9. **Run `scripts/validate-production-readiness.sh`** on the real prod env before cutover.

### Commit refs
- mobile `6bc392a` — StatusBadge semantic colors + humanized labels
- mobile (v2) — non-custodial copy corrections (EscrowCreationScreen L184+L335, DashboardScreen hero, TransactionDetail badge)
- mobile `d1e6b6b` — slim lifecycle progress bar on dashboard rows + shared `STATUS_PROGRESS`/`progressFor` in `utils/transaction.ts`
- mobile `adf9776` — detail-screen trust badge → "Active Escrow Value"
- mobile `14492b3` — "Held securely with our licensed banking partners" microcopy under the hero metric
- mobile `802e8d2` — StatusBadge icon-dot pairing (semantic icons per status)
- parent `9c91a9a` — design-review response doc, kobo decision doc, cutover validator, missing.md fixes, SESSION_LOG
- parent `99e5730` — record parent SHA in session log refs
- parent (v2) — design-review response v2 (corrected premise), index.html + web dashboard.js non-custodial copy + metric alignment, MOBILE_UI_IMPLEMENTATION sync, submodule bump

---

## Session 2026-08-03 — Delivery-fee settlement + auto-release fee ledger

### Completed this session
- **Delivery-fee settlement at release (follow-up #6 remaining ✅ DONE)** — root cause: redeem created the escrow at `EscrowAmount` and payment init validated `amount == transaction.Amount`, so the delivery fee + buyer fee quoted in `TotalPrice`/`SellerPayout` were never collected and could never be settled to the seller. Fixes:
  - `PaymentLinksController.RedeemLink` now creates the escrow at **`Amount = linkData.TotalPrice`** (escrow + buyer fee + delivery fee) and the redeem response exposes `amount`/`escrowAmount`/`buyerFee`/`deliveryFee`/`total` so the mobile pays the full quoted total.
  - `SettlementService.InitiateSellerPayoutAsync` resolves `(SellerFeeBps, BuyerFeeBps, FeeBaseKobo)` from the linked `PaymentLink` — fee base is the **escrow portion only** (delivery fee exempt, passes through 100%), buyer fee + seller fee both collected → seller net == quoted `SellerPayout`. No-link transactions fall back to full-gross `SELLER_FEE_BPS` (100bps, clamped 0–10000) as before. Net clamped ≥ 0 (defensive).
  - `SettlementResult` gained `BuyerFeeKobo`/`BuyerFeeBps`; `EscrowService` release + admin-release fee reasons now show buyer+seller bps via `FormatPlatformFeeReason`.
- **Auto-release Fee + Release ledger entries (follow-up #2 ✅ DONE)** — `TransactionAutoReleaseService` previously recorded **no** ledger entries. Now records `Release −netKobo` + `Fee −totalFeeKobo` (with `BuyerFeeBps`-aware reason) after successful payout, via new `EscrowRepository.AddLedgerEntryWithBalanceAsync` (running-balance computation for background-service ledger writes). Funding +TotalPrice / release −net / fee −(buyer+seller) sums to 0.
- **Tests** — `SettlementServiceTests` updated for escrow-only fee base + buyer-fee collection; new `InitiateSellerPayout_WithDeliveryFee_ExemptsDeliveryAndMatchesQuotedPayout` (net == quoted SellerPayout incl. delivery); `EscrowRepositoryEventPersistenceTests.AddLedgerEntryWithBalance_ComputesRunningBalance`. Escrow 59/59, Payments 56/56, Web 276/277 (1 pre-existing skip).
- **E2E verified green** — rebuilt `payguard-web` (docker compose up -d --build) and ran `node scripts/e2e-payment-link-flow-test.js`: **26 passed, 0 failed** (verify → decline → redeem → pay → Funded for both parties).
- **Ops note** — E2E first run surfaced pre-existing schema drift: `payments.payment_links` was missing `BuyerFeeBps`/`SellerFeeBps` (migration `20260802215653_AddPaymentLinkFeeBps` was never applied to the live Postgres; container rebuild does not run migrations). Added the two columns via `ALTER TABLE ... ADD COLUMN IF NOT EXISTS` on `payguard-postgres`. **Follow-up: run EF migrations on the DB** so drift can't recur.

### Follow-ups (open)
1. **Run EF migrations against the live Postgres** (`AddPaymentLinkFeeBps` etc.) so schema drift doesn't recur on container rebuilds; consider `Database.Migrate()` at startup or a CI migration job.
2. **Kobo migration** — awaiting product decision (see `KOBO_MONEY_MIGRATION_DECISION.md`).
3. **Telephony credentials** — set `AfricaTalking__ApiKey` / `Twilio__AuthToken` in prod `.env`.
4. **Run `scripts/validate-production-readiness.sh`** on the real prod env before cutover.

### Commit refs
- parent: this commit — delivery-fee settlement + auto-release fee ledger

---


### Session 2026-09-03 — Dispute visibility fix (split-brain dispute paths)
### Completed this session
- Root cause: two disconnected dispute paths — escrow `POST /escrow/{id}/dispute` (mobile + web) flipped the transaction to Disputed but never created the `dispute.disputes` row the Admin API and seller mobile Disputes screen read; the Dispute-module path created the row but never flipped the transaction. `GetByUserAsync` also only returned disputes the user *opened*, hiding buyer-opened disputes from the seller.
- Escrow dispute path now creates the Dispute record with the same disputeId + reason already stamped on the transaction (explicit-id ctor + optional DisputeId on OpenDisputeCommand).
- `DisputeController.List` now returns disputes on the user's transactions (any party), not just ones they opened; module `Open` now also flips the transaction to Disputed.
- SignalR live-refresh: server publishes `TransactionUpdated` to per-transaction group AND `user:{buyerId}`/`user:{sellerId}` groups (skips empty GUIDs); mobile client now subscribes to the correct event name and joins its user group, so the seller dashboard + transactions list reload instantly when the buyer disputes from another device.
- Backfilled the missing dispute row for the live Disputed transaction PG-2609032007-A0TVVZ (matching DisputeId + reason + opened-by buyer).
- Verified end-to-end through the live deployed API as the seller: `GET /api/v1/dispute` now returns the buyer-opened dispute; `GET /api/v1/escrow` shows `status/displayStatus = Disputed` with `canRelease = false` (Release Payment disappears); Admin API (5002) shows the dispute. All .NET suites green (288 Web + Dispute + Escrow + SignalR); mobile 125 passed / 2 skipped.
### Follow-ups (open)
1. Seller test account password was reset for verification — now `PayGuard.Seller@2026` (device-bound to `d_mtlifjon_cejnrlls5ftp`).
### Commit refs
- parent: this commit — dispute visibility fix · mobile: commit in submodule


### Session 2026-09-03 — Admin dispute mediation workspace
### Completed this session
- The Admin SPA Disputes section had no mediation capability: a bare list, a `prompt()` Resolve with no decision inputs, and no transaction/evidence/conversation context. Worse, those actions silently never worked — AdminApi binds positional-record DTOs case-sensitively with numeric enums, so the old camelCase payloads 400'd.
- AdminApi `DisputesController` rewritten: `GET /disputes` (status-filtered, enriched rows w/ escrow reference + opener name), `GET /disputes/{id}` (full detail: reason, escrow context — item, amounts, buyer/seller names/emails — evidence, message thread, resolver names), `POST /disputes/{id}/messages` (admin → parties, `IsAdminMessage: true`), keeping escalate/resolve/dismiss.
- Shared `DisputeResult` now carries `Severity` + `FaultParty` so outcomes display everywhere (mobile dispute detail can show them too).
- Admin SPA: full mediation workspace modal — dispute summary, outcome panel, transaction + party cards, evidence with open-file links, conversation thread with admin composer, and structured Resolve (decision + fault party + severity + notes), Dismiss (reason + notes), Escalate (notes) forms. Status filter keeps Resolved/Dismissed reachable.
- Mobile: buyer's Open-dispute action now collects a reason (sent in the dispute payload) instead of posting no body → admins get a real reason instead of the generic fallback.
- Verified live: enriched list/detail, admin message visible to the seller via the app API (isAdminMessage → Admin bubble in the mobile dispute screen), full resolve round-trip on a throwaway dispute (numeric enum binding) then cleaned up.
### Follow-ups (open)
1. Resolving a dispute only records the decision + notifies; the escrow fund disposition (release-to-seller / refund-buyer) is the separate txn-level flow — consider wiring "resolved in favor of X" into the escrow flip + payout.
2. Buyer-side evidence upload UI (web/mobile) — the module supports evidence upload but no party-facing UI surfaces it yet, so admin often mediates with no proof.
### Commit refs
- parent: this commit — admin dispute mediation · mobile: commit in submodule
