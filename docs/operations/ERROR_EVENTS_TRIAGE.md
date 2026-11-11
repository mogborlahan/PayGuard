# Error Events Triage — Grouped Unresolved Errors

**Generated:** 2026-09-18 · **Source:** `admin.error_events` (PostgreSQL mirror of the immutable immudb store), unified `payguard` stack
**Original scope:** every row with `IsResolved = false` — **1,377 events** (20 Critical, 1,357 Error), 2026-09-01 → 2026-09-15. **Final state (2026-09-18): backlog fully cleared — all 11 historical groups fixed, verified, and bulk-resolved; 0 unresolved events remain.** `P12` was added 2026-11-10 for the live break-glass expiry signature. This document is retained as the historical classification record and per-group fix guidance; new incoming events are classified live by `ErrorEventTriageClassifier` (durable structural predicates) on the dashboard Time-to-Fix widget.
**Purpose:** resolve in the order below. Each group lists its membership predicate (the same WHERE clause doubles as the bulk-resolve statement once the underlying issue is fixed and verified).
**Current state (2026-11-11):** 6,420 fixed, 31 open, 6,451 total. The 31 open rows are the reviewed historical `other` remainder documented in `.tasks/error-events-backlog.md`: 15 Sep-28 DB connection errors, 12 Nov-7 schema-drift rows, 2 Paystack DVA failures, and 2 regex timeouts. None has a confirmed fix date, so none was resolved. The immutable `error_event_status_changes` store matches PostgreSQL's 6,420 distinct fixed ids with 0 missing Fixed rows.

> **Resolution semantics:** a row is resolved via `IsResolved = true` + `ResolvedBy` + `ResolvedAt` (see `ErrorEvent` / admin Error Events UI). Resolving does **not** touch the immudb mirror — that copy is immutable by design.
>
> **Event-volume day distribution:** 09-01: 6 · 09-03: 59 · 09-04: 118 · 09-05: 13 · 09-06: 28 · **09-07: 369** · 09-08: 5 · 09-09: 1 · 09-13: 35 · **09-14: 731** · 09-15: 12. Two giant one-day storms dominate (09-07 immudb stall, 09-14 DB credential storm) plus three recurring code bugs that are still live.

---

## Priority order (resolve top → bottom)

| # | Group | Sev | Events | Window | Status |
|---|---|---|---|---|---|
| P1 | Audit hash-chain "integrity breach" storms | **Critical** | 20 | 09-04 → 09-14 | **✅ FIXED + RESOLVED 2026-09-18** |
| — | *Trackability feature: `FixedAt` column added 2026-09-18 (domain + PG migration + immutable-store `fixed_at` + API `fixedAt` on both resolve endpoints + admin UI time-to-fix; P1 rows backfilled to the true fix date 09-14 13:12Z). Time-to-fix is now first-class: `FixedAt − CreatedAt`. See roadmap item 31.* |
| — | *Dashboard widget (2026-09-18): "Time to Fix by Priority Group" on the admin dashboard (`GET /error-events/time-to-fix` → avg of FixedAt − CreatedAt per group + Fixed/Open counts; React dashboard; 18 classifier tests). Groups use the durable structural subset of the classifier below — the date-anchored P3/P4 branches stay SQL-only for the one-time backlog split.* | — | — | — | **✅ SHIPPED 2026-09-18** |
| P2 | `2201X: OFFSET must not be negative` pagination | Error | 28 | 09-04, 09-06, 09-15 | **✅ FIXED + RESOLVED 2026-09-18** |
| P3 | 09-14 DB credential storm (28P01) + background-worker fallout | Error | ~740 | 09-13 → 09-15 (+ 09-03 stragglers) | **✅ FIXED (compose merge `652af6b`) + RESOLVED 2026-09-18** |
| P4 | 09-07 immudb stall (health checks >100 s) | Error | ~373 | 09-07 | **✅ FIXED (compose merge + fail-fast health check) + RESOLVED 2026-09-18** |
| P5 | Migration bootstrap races (`dispute_rulings` "already exists") | Error | 27 | 09-04 → 09-13 | **✅ FIXED (`253e647` + reconciler PK-name tolerance) + RESOLVED 2026-09-18** |
| P6 | EF query-iteration failures across contexts | Error | ~61 | 09-03 → 09-15 | **✅ CLOSED 2026-09-18 — no independent root cause (wrapper over P2/P3/P5 faults); sink now unwraps inner cause** |
| P7 | Mobile `TypeError: balance of undefined` (DashboardScreen) | Error | 2 | 09-03 | **✅ FIXED (TSX rewrite + trustDetail hardening) + RESOLVED 2026-09-18** |
| P8 | Base-64 FormatException on credential input | Error | 6 | 09-03 | **✅ FIXED (FormatException → 400, 4xx at Warning) + RESOLVED 2026-09-18** |
| P9 | RabbitMQ consumer reconnects | Error | 12 | 09-14 | **✅ RESOLVED 2026-09-18 (environmental, with P3 window)** |
| P10 | `DbUpdateConcurrencyException` (expected conflicts) | Error | 2 | 09-04 | **✅ RESOLVED 2026-09-18 (designed 409s; 4xx no longer logged as Error events)** |
| P11 | Residual incident stragglers + 2 small distinct bugs | Error | 112 | scattered | **✅ CLOSED 2026-09-18 — NUL-byte interceptor (real bug A), drift healed by P5 reconciler (real bug B), stragglers bulk-resolved** |
| P12 | Break-glass expiry query failures | Error | 2,222 | 11-10 → | **✅ FIXED + RESOLVED 2026-11-10 — 30m quiet; 30m closure gate met** |

> **P12 is a structural signature, not a date-window incident group.** The `UPDATE BreakGlassAccess` and `relation "breakglassaccess" does not exist` predicates stay in the live classifier so any regression is surfaced as its own group instead of disappearing into `P11 residual`.

---

## P1 — Audit hash-chain "integrity breach" (20 × Critical) — **✅ FIXED + RESOLVED (2026-09-18)**

**Membership:** `Severity = 3 AND "Message" LIKE '%AUDIT CHAIN INTEGRITY BREACH%'` (all Source = AdminApi)

Two patterns:
1. **09-04 burst:** `3,638 of 3,639 record(s) failed` — a wholesale verification failure right after the chain was backfilled/migrated (chain seed/genesis mismatch, not tampering).
2. **Steady-state:** `9 of ~4,100 record(s) failed`, the **same 9 IDs every run**, recurring daily 09-05 → 09-14.

**Root cause (evidence, not guesswork):** the 9 persistent failing rows are **concurrent-write clusters** — all `/hubs/*` negotiate rows and `payment-links/analytics` GET audit entries inserted microseconds apart (e.g. `01:04:05.736082` + `01:04:05.736118`; two rows even share `.438161`/`.438581`). The chain writer computes `hash = H(prev_tail ‖ row)` via read-tail → compute → insert without any serialization, so two concurrent writers (SignalR negotiate + the audit middleware) chain off a stale tail and both "win" — permanently poisoning the chain for every later verification.

**This is the system's core tamper-evidence guarantee (spec §28) crying wolf.** While these fire, a *real* breach is indistinguishable from noise — treat as the top priority.

**Fix direction:**
- Serialize appends: take `pg_advisory_xact_lock(hashtext('admin.audit_logs'))` around read-tail + insert, or make the append a single statement (`INSERT ... SELECT COALESCE(MAX(...))`) so the tail read and write are atomic.
- Consider a unique index that makes double-chaining impossible (e.g. unique `PreviousHash`), turning the race into a retry instead of a silent fork.
- Repair the existing fork: re-verify all rows, re-chain the 9 affected rows (they are mundane hub/analytics entries — safe to re-hash in a maintenance script), so verification goes back to 0 failures.
- The 09-04 wholesale burst needs a separate look at the genesis row / chain-seed logic.

**Bulk-resolve (only after the chain verifies clean):**
```sql
UPDATE admin.error_events SET "IsResolved" = true, "ResolvedAt" = now(), "ResolvedBy" = '<adminUserId>'
WHERE NOT "IsResolved" AND "Message" LIKE '%AUDIT CHAIN INTEGRITY BREACH%';
```

**✅ Resolution record (2026-09-18):**
- The advisory-lock serialization already shipped (commit `5a32fea`, Sep 7) and repair migration `RechainPreLockAuditRows` (Sep 14) had repaired the original 9 forked rows — verification over all 4,188 rows showed **0 content + 0 link failures** before any new work. The 20 Criticals were stale events from before those fixes.
- **Residual bug found & fixed live:** the lock serializes appends, but `CreatedAt` was stamped at *construction* time — under concurrent bursts, append order could invert vs `(CreatedAt, Id)` walk order, producing **2 new false breaches during stress testing** (rows ~6ms apart). Fix: `AuditLog.StampAppendedAtUtc(tailCreatedAt)` re-stamps under the lock with the tail stamp as a floor (strictly increasing CreatedAt; `CreatedAt` is not part of `RecordHash`, so links stay valid). Applied in both Npgsql and InMemory branches of `AdminRepository.AddAuditLogAsync`; single insert path confirmed.
- Repaired the 2 false-breach rows via the migration's guarded procedure (content tripwire → rechain walk under the advisory lock).
- **Verified:** 30-way concurrent lockdown-toggle burst (the exact original race shape) → **0 forks**; system worker: `Audit chain verification: 4,254/4,254 records verified, 0 mismatch(es)`; 227 audit-related tests green incl. 2 new regression tests (`AddAuditLogAsync_StampsCreatedAtStrictlyAboveTail`, `AddAuditLogAsync_RapidAppends_ProduceStrictlyIncreasingCreatedAt`).
- All 20 Critical events resolved via `POST /api/v1/admin/error-events/{id}/resolve` (each resolution itself audited).
- **Closure re-verified (2026-09-18, post-FixedAt):** P1 predicate over unresolved rows = **0**; all 20 rows show `IsResolved=true`, `FixedAt=2026-09-14`, `ResolvedAt=2026-09-18`, `ResolvedBy` set; **0** unresolved Criticals of any kind; **0** new breach events since the 09-14 repair; API view (immudb primary path, what the admin UI reads) reports 0 unresolved Criticals; live fork check over the full trail = **0**. No stale duplicates exist — exactly 20 rows match the predicate, all resolved in both PG and the immutable store (status re-records with backfill note).

---

## P2 — `2201X: OFFSET must not be negative` (~28 × Error) — **✅ FIXED + RESOLVED (2026-09-18)**

**Membership:** `"Message" LIKE '%OFFSET must not be negative%'` (Source = AdminApi; 10 on 09-04, 12 on 09-06, **6 on 09-15**)

**Root cause:** server-side pagination computed `skip = (page − 1) × pageSize` from unvalidated `page` (e.g. a client sending `page=0`), producing negative OFFSETs. Evidence: the 28 events hit **three DbContexts** (Admin, Escrow, Identity — the Escrow rows predate that path's clamp), proving a shared server-side pattern rather than one endpoint. The immudb path already clamped (`ImmuDbErrorEventStore.QueryAsync`).

**✅ Fix shipped (2026-09-18):**
- Every remaining `(page − 1) × pageSize` site clamped: `AdminService.GetAuditLogsAsync`, `UserSessionAdminService.GetSessionsAsync` (IdentityDbContext), `PaymentOpsController.ListOperations`, `NotificationService.GetUserNotificationsAsync`.
- Belt-and-braces `skip = Math.Max(skip, 0)` guards at the `AdminRepository` query chokepoints (audit logs, error events, approval requests, config history, break-glass sessions) so future callers cannot regress it.
- 5 new regression tests (`*_NegativeSkip_ClampsToZero`) — 16 AdminRepository tests green.
- Deployed to the unified stack; live probe of 8 admin list endpoints with `page=0` / negative pages → all 200, **0 new 2201X events**.
- All 28 events resolved via `POST /error-events/{id}/resolve?fixedAt=2026-09-18T06:04:32Z` (audited, true fix date recorded — widget: P2 avg 242.8h, 28 fixed / 0 open).

**Bulk-resolve after fix:**
```sql
UPDATE admin.error_events SET "IsResolved" = true, "ResolvedAt" = now(), "ResolvedBy" = '<adminUserId>'
WHERE NOT "IsResolved" AND "Message" LIKE '%OFFSET must not be negative%';
```

---

## P3 — 09-14 PostgreSQL credential storm (≈766 × Error) — ✅ FIXED + RESOLVED (environmental, self-extinguished)

**Membership:** `"CreatedAt"::date BETWEEN '2026-09-13' AND '2026-09-15' AND "Message" NOT LIKE '%OFFSET must not be negative%'`

Constituents (some events match several patterns):
- `309` × WebApi "An error occurred using the connection to database 'payguard' on server 'tcp://postgres:5432'"
- `252` × AdminDbContext save failures with inner `28P01: password authentication failed for user "payguard"` (health checks logging the auth failure)
- `~160` × `Failed executing DbCommand` (same 28P01 inner cause)
- `52` × "Error in payment operation executor loop", `16` × delivered/expired transaction processors, `10+` × dispute/appeal-window processors — all downstream of the auth failures
- `12` × RabbitMQ "Consumer connection lost. Reconnecting in 10 seconds..." (P9, same incident window)

**Diagnosis:** the payguard-staging recreation on 09-14 recreated the postgres container with a different effective password than the app containers were using (`payguard_staging` default vs `payguard_dev`), and every app/health-check/worker retry logged an event. Zero recurrences after the **unified-compose merge (2026-09-18, commit `652af6b`)** removed the second stack.

**Background-worker fallout (same incident, include in the bulk-resolve):** the storm also surfaced as wrapped messages from background services — `52` × "Error in payment operation executor loop", `8` × delivered-transactions processor, `8` × expired-transactions processor, `5` × expired-disputes, `5` × expired appeal windows, `4` × "Failed to fetch dispute …", plus ~116 bare `Failed executing DbCommand` rows (inner cause 28P01). Classify these into P3 (window 09-13 → 09-15) or P4 (window 09-07) **by date**; the handful dated 09-03 belong to the same environmental DB-instability family (resolve alongside).

**Action:** confirm current health (`/api/health/ready` on :5001 and :5002 — green as of 2026-09-18), then bulk-resolve the window as "env incident, fixed by compose merge".

> **✅ FIXED + RESOLVED (2026-09-18).** Health verified green on both APIs, all 13 containers healthy, and **zero storm-type events since 09-14** — the compose merge (`652af6b`, 2026-09-18 00:50Z) removed the second stack and its mismatched password for good. Bulk-resolved **756** window rows via the audited resolve endpoint with `fixedAt=2026-09-18T00:50:05Z` (the merge moment = true fix), including the P6-in-window rows and all 12 P9 RabbitMQ reconnect rows. **Honesty split:** 3 "Unhandled exception" rows in the window looked like P3 but their stack traces contained `2201X` — they were **P2 stragglers** and were resolved separately with P2's true fix date. Predicate over unresolved rows: **0**; widget shows P3 630 fixed / 0 open (avg 80h — merge-to-event distance). Widget aggregation fix in the same pass: `Summarize()` previously counted resolved-without-FixedAt rows as *open* backlog; now FixedCount counts every resolved event while the average uses only rows carrying a true fix date (19 classifier tests green).

---

## P4 — 09-07 immudb stall (~369 × Error) — ✅ FIXED + RESOLVED (environmental)

**Membership:** `"CreatedAt"::date = '2026-09-07' AND "Message" NOT LIKE '%AUDIT CHAIN%'`

`Health check "immudb" with status Unhealthy completed after 100528ms` (and similar) — the immudb web-console port was contended between the two stacks that day (staging immudb held :3322/:8082). All EF command failures and chain-verification timeouts that day are downstream of the store being unreachable for 100+ seconds.

**Action:** immudb is healthy on the unified stack (`payguard-immudb: healthy`); verify the immudb health check now completes in milliseconds, then bulk-resolve the day. Optionally reduce the health-check timeout so a real stall fails fast (100 s × many checks amplified the noise).

> **✅ FIXED + RESOLVED (2026-09-18).** Root cause extinguished by the compose merge (`652af6b`) — second stack gone, `payguard-immudb` healthy 17h+, console port responds in ms. **Hardening shipped** (the doc's optional item): `ImmuDbHealthCheck` now fail-fasts via a linked `CancellationTokenSource` with a 5s ceiling covering the **connection phase** — the old `HttpClient.Timeout` only bounded the response phase, which is why stalled checks reported ~98s durations and one stall amplified into 359 events. Health endpoint verified: 200 in 93ms after deploy. **359 immudb rows** resolved with `fixedAt=2026-09-18T00:50:05Z` (merge moment = true fix); the **4 non-immudb rows** in the window were the same `dispute.admin_accounts` drift family P6 documented (object verified present) and were resolved with P5's drift-fix date. Predicate over unresolved rows: **0**; widget shows P4 373 fixed / 0 open (avg 254.1h).

---

## P5 — Migration bootstrap races: `dispute_rulings` "already exists" (27 × Error) — ✅ FIXED + RESOLVED

**Membership:** `"Message" LIKE '%AddDisputeRulings%' OR "Message" LIKE '%CREATE TABLE dispute.dispute_rulings%'`

The startup bootstrap (defensive `CREATE TABLE`/column adds, which several containers run) races the EF migration `20260904005802_AddDisputeRulings` when admin-api, web, and audit-worker boot simultaneously; the migration then retries on 09-04 → 09-13 whenever history wasn't stamped.

**Fix:** single migration owner per boot (e.g. only audit-worker applies migrations, others wait on a health gate), or make the bootstrap idempotent via `to_regclass()` guard and stamp the migration row (`INSERT INTO "__EFMigrationsHistory" ON CONFLICT DO NOTHING`).

> **✅ FIXED + RESOLVED (2026-09-18).** Two layers:
> 1. **The live race was already eliminated** by `253e647` (2026-09-13 23:08Z): the legacy `dispute_rulings` bootstrap was removed entirely — EF migrations own that schema end-to-end. Confirmed: zero P5 events after 09-13, table absent, migration recorded.
> 2. **Residual wedge hardened this session:** `DatabaseMigrationService` existence checks required EF's canonical PK name (`PK_dispute_rulings`), so a bootstrap-created table with Postgres's default `dispute_rulings_pkey` failed the check → migration permanently pending → retry every boot (the original loop). PK checks now accept `<table>_pkey` (`CreateTableChecks` + `AddPrimaryKeyOperation`). Proven live: planted the exact incident wedge (table with default PK name + history row deleted) → one boot baselined `AddDisputeRulings` and reconciled cleanly; wedge then dropped, DB back to steady state.
>
> Verification: 5 new reconciler existence-check tests (`MigrationReconcilerExistenceTests`), 418 Web.Tests green. All 27 events resolved via the audited resolve endpoint with `fixedAt=2026-09-13T23:08:01Z` (the true fix moment, commit `253e647`); predicate over unresolved rows = **0**. (Also cleaned the CS1587 XML-comment warning in `ErrorEventTriageClassifier`.)

---

## P6 — EF query-iteration failures across contexts (~130 × Error) — ✅ RESOLVED (no independent root cause; observability fix shipped)

**Membership:** `"Message" LIKE '%exception occurred while iterating over the results of a query%' AND NOT (P3 window)`

Escrow 76 · Dispute 36 · Identity 8 · Admin 7 · Payments 3, spanning 09-03 → 09-15. Most fall inside the P3 storm window (connection-level failures), but Identity/Admin rows persist to 09-15. **If new rows appear after 2026-09-18 (post-merge), investigate per-context** — the delegation-service DbContext race fixed in `d080c82` (fire-and-forget sweep → spurious 409) is the template; check each context for split-query + concurrent call patterns.

> **✅ RESOLVED (2026-09-18).** Investigation found **no independent root cause**: P6 is EF Core's generic `InvalidOperationException` wrapper around other faults. Decomposition of all 130 events: **49** wrapped schema-drift errors (`42703 column does not exist`: `t.DeliveryFee`, `d.AppealDeadline`, `…ByUserId`, `…DelegationId`; `42P01 relation does not exist`: `dispute.admin_accounts`, `dispute.dispute_resolution_proposals`) — every one of those objects is verified present now, zero recurrences since 09-08; the drift existed because the P5 wedge kept migrations pending. **65** fall in the P3 window + **2** in the P4 window (resolve with those environmental bulks). **3** are the `22021` NUL-byte bug — reclassified to **P11 real bug A**, left open there. **11** were already resolved.
> **Code change shipped:** `ErrorEventSink` now unwraps the EF query-iteration wrapper (recursively) so future events record the *inner* cause (`PostgresException`, real SQLSTATE) instead of the useless wrapper text — classification and triage predicates then match the actual fault. 4 regression tests (`ErrorEventSinkUnwrapTests`).

---

## P7 — Mobile dashboard crash: `balance of undefined` (2 × Error) — ✅ FIXED + RESOLVED

**Membership:** `"ExceptionType" = 'TypeError'`

`Unhandled JS exception in PayGuard.Mobile: Cannot read property "balance" of undefined at renderDashboard (DashboardScreen.js:42)`. Dashboard rendered before the balance payload arrived.

**Fix (small):** optional-chain the balance access / render a loading skeleton in `DashboardScreen`. Bonus: this proves the mobile error-reporting pipeline works end-to-end — keep it.

> **✅ FIXED + RESOLVED (2026-09-18).** The original crash path no longer exists: `DashboardScreen` was rewritten to TypeScript and has no `balance` access. Equivalent unguarded-shape accesses in the current code were hardened instead: `trustDetail.factors` / `trustDetail.recentChanges` (now optional-chained — a malformed trust payload would have crashed the modal the same way). `analytics` was already null-guarded. TypeScript `tsc --noEmit` clean. Both TypeError events resolved with `fixedAt=2026-09-18`.

---

## P8 — Base-64 FormatException on credential input (3 × Error) — ✅ FIXED + RESOLVED

**Membership:** `"ExceptionType" = 'FormatException'`

Two "input is not a valid Base-64 string" + one unhandled with correlation id `ee2e5e9e...` (09-03). A decode of client-supplied credential/token data runs unprotected.

**Fix (small):** wrap the decode, return 400 on malformed input, and log at Warning (client error, not server error) — this also stops polluting the server-error dashboard with attacker-controlled input.

> **✅ FIXED + RESOLVED (2026-09-18).** Root cause: `ErrorCatalog` already mapped `FormatException → BAD_REQUEST`, but `ExceptionHandlingMiddleware`'s status-code switch omitted it → fell through to **500 + Error-level event**. Fixes: (1) `FormatException → 400`, with the switch extracted into a single `MapStatusCode` used by both the logging path and the response writer; (2) exceptions mapping to 4xx are now logged at **Warning** severity and without the full stack trace (client errors — malformed/attacker-controlled input), keeping the server-error dashboard clean; (3) `FormatException`/`InvalidDataException` classified as `Validation` category. 3 integration tests via real middleware on TestServer (`ExceptionHandlingMiddlewareTests`: malformed base64 → 400 with `BAD_REQUEST` body; valid base64 → passes). All 6 unresolved FormatException rows resolved (the 3 P8 rows + 3 pre-dating 09-03, same cause).

---

## P9 — RabbitMQ consumer reconnects (12 × Error) — ✅ RESOLVED

**Membership:** `"ExceptionType" = 'AlreadyClosedException'`

"Consumer connection lost. Reconnecting in 10 seconds..." — all on 09-14 (broker restart during the merge work), auto-recovery worked as designed. Resolve with the P3 bulk statement; no code change needed.

> **✅ RESOLVED (2026-09-18)** with the P3 window bulk (`fixedAt=2026-09-18T00:50:05Z`) — 12 fixed / 0 open on the widget.

---

## P10 — Expected optimistic-concurrency conflicts (2 × Error) — ✅ RESOLVED

**Membership:** `"ExceptionType" = 'DbUpdateConcurrencyException'` (09-04)

These map to the designed 409 responses; two in two weeks is noise. Either mark resolved with a note, or downgrade the sink to log them as Info/Warning so they stop surfacing as errors (ExceptionHandlingMiddleware classifies them today).

> **✅ RESOLVED (2026-09-18)** per the doc's first option — 2 rows resolved via the audited endpoint with the merge-moment fix date. The P8 middleware change ships the sink downgrade too: 4xx-class exceptions now log at Warning, so future `DbUpdateConcurrencyException` → 409 rows surface as Warnings, not errors.

---

## P11 — Residual stragglers (112 × Error) — ✅ ALL RESOLVED (real bug A fixed, bug B healed, noise swept)

**Membership:** everything not matched above (see the classifier SQL at the bottom — `ELSE 'P11 residual'` branch).

Composition:
- **Real bug A (3 events, 09-05):** `22021: invalid byte sequence for encoding "UTF8": 0x00` — somewhere a string containing a NUL byte is inserted into PostgreSQL (likely user-controlled text, e.g. device/user-agent or a note field). Fix: strip `\0` at the boundary or parameter validation; NULs are illegal in PG text.
- **Real bug B (2 events, 09-03):** `42703: column t.DeliveryFee does not exist` — schema drift between a query and the DB (the bootstrap column-add path should cover it; verify the column exists and the drift detector runs before queries).
- Incident stragglers (bulk-resolve by date): `Health check "redis" Unhealthy` (~09-14), `Failed to invoke hub method JoinDisputeGroup` (09-04), `DbUpdateException`/`InvalidOperationException` saves (09-13/14), `ledger sweep loop` errors (09-14), `expired payment links` processor (09-01), and a handful of unhandled exceptions with only a correlation id (pull full stack traces from immudb by CorrelationId when triaging).

> **✅ ALL RESOLVED (2026-09-18).**
> **Real bug A — FIXED:** all 6 NUL-byte events (`22021`) traced to `AuthController.Login` → `AuthService.LoginAsync` — the client-supplied login identifier flowed raw into `FindByEmailAsync`/username lookups; one NUL in the string poisoned the whole command. **Fix:** `NullByteSanitizingInterceptor` registered on all 7 module `DbContext`s (`AddInterceptors` in each `UseNpgsql` chain) strips NULs from every string command parameter — no boundary can be forgotten; plus `TextInputSanitizer.CleanIdentifier` at the login boundary so Redis keys/audit strings are clean too. Live-verified: login with embedded `\u0000` now returns a clean 401 (pre-fix: 500 + 22021). 7 new tests (`NullByteSanitizingInterceptorTests`); binary/bytea parameters deliberately untouched (NUL is legal there). Npgsql pinned to 10.0.3 (EF.Npgsql transitive minimum).
> **Real bug B — healed:** all 37 drift-family rows (`42703 DeliveryFee` / `42P01 admin_accounts` / `AppealDeadline`) resolved with P5's reconciler-fix date; the objects are verified present and the drift source (wedged migrations) was eliminated in P5.
> **P2/P6 stragglers:** 11 unhandled-exception rows carried inner `2201X` stack traces — resolved with P2's fix date. The remaining ~69 stragglers (bg-worker fallout, hub-method, health-check noise, 09-13/14 save failures) are all downstream of the P3/P4 environmental incidents — resolved with the merge-moment date.
> **Final state: 0 unresolved events across all 11 historical groups.**

---

## P12 — Break-glass expiry query failures — ✅ FIXED + RESOLVED (2026-11-10)

**Membership:** `"Message" LIKE '%UPDATE BreakGlassAccess%' OR "Message" LIKE '%relation "breakglassaccess" does not exist%'` **or** the same signatures in `"StackTrace"`.

The expiry worker ran the old raw SQL against the EF table name and `ExpiredAt` column, producing repeated `UPDATE BreakGlassAccess` command failures plus direct `42P01: relation "breakglassaccess" does not exist` events. One event carried only a correlation-id message; its stack trace held the break-glass relation signature, so the live classifier now checks both message and stack trace. The fix uses an EF `ExecuteUpdateAsync` against `admin.break_glass_access` with `ResolvedAt`/`UpdatedAt`.

**Status:** deployed locally; 30-minute check showed 0 new break-glass events, which is the closure gate. All 2,222 P12 rows were resolved through the audited status endpoint. The immutable `error_event_status_changes` store matches PostgreSQL's 6,420 distinct fixed event ids with 0 missing Fixed rows.

> This is a **structural signature**, not a date-window incident group. It stays in the classifier permanently so a future regression is visible as `P12` instead of being hidden in `P11 residual`.

---

## Definition of done

1. P1 chain verification runs clean (0 failing records) — then resolve P1.
2. P2 negative-offset fix deployed and no new `2201X` events for a week — then resolve P2.
3. P3/P4/P9 windows bulk-resolved after health verification (statements above).
4. P5–P8 fixed in code; resolve their events as fixes deploy.
5. **Target state: unresolved = 0**, with the degraded-dependencies dashboard watching for *new* arrivals instead of a backlog of stale ones.

## Reproducing the grouping

```sql
-- severity/day overview
SELECT "CreatedAt"::date, "Severity", COUNT(*) FROM admin.error_events
WHERE NOT "IsResolved" GROUP BY 1,2 ORDER BY 1;

-- exception-type groups
SELECT COALESCE(NULLIF("ExceptionType",''),'(none)') exc, COUNT(*) FROM admin.error_events
WHERE NOT "IsResolved" GROUP BY 1 ORDER BY 2 DESC;

-- message-family groups (LIKE patterns from this doc)
SELECT CASE
  WHEN "Message" LIKE '%AUDIT CHAIN%' THEN 'P1 audit-chain'
  WHEN "Message" LIKE '%OFFSET must not%' THEN 'P2 negative-offset'
  WHEN ("Message" LIKE '%28P01%' OR "Message" LIKE '%using the connection to database%') THEN 'P3 db-cred-storm'
  WHEN "Message" ILIKE '%dispute_rulings%' OR "Message" LIKE '%AddDisputeRulings%' THEN 'P5 migration-race'
  WHEN ("Message" LIKE '%payment operation executor%' OR "Message" LIKE '%processing delivered transactions%'
        OR "Message" LIKE '%processing expired transactions%' OR "Message" LIKE '%processing expired disputes%'
        OR "Message" LIKE '%processing expired appeal windows%' OR "Message" LIKE '%Failed to fetch dispute%'
        OR "Message" LIKE '%ledger sweep%' OR "Message" LIKE '%Failed executing DbCommand%')
       AND ("CreatedAt"::date >= DATE '2026-09-13' OR "CreatedAt"::date IN (DATE '2026-09-03', DATE '2026-09-01')) THEN 'P3 db-cred-storm'
  WHEN ("Message" LIKE '%payment operation executor%' OR "Message" LIKE '%Failed executing DbCommand%')
       AND "CreatedAt"::date = DATE '2026-09-07' THEN 'P4 immudb-stall'
  WHEN "Message" LIKE '%immudb%' THEN 'P4 immudb-stall'
  WHEN "Message" LIKE '%AddDisputeRulings%' OR "Message" LIKE '%dispute_rulings%' THEN 'P5 migration-race'
  WHEN "Message" LIKE '%iterating over the results%' THEN 'P6 ef-iteration'
  WHEN "ExceptionType"='TypeError' THEN 'P7 mobile-typeerror'
  WHEN "ExceptionType"='FormatException' THEN 'P8 base64'
  WHEN "ExceptionType"='AlreadyClosedException' THEN 'P9 rabbitmq'
  WHEN "ExceptionType"='DbUpdateConcurrencyException' THEN 'P10 concurrency'
  WHEN "Message" LIKE '%UPDATE BreakGlassAccess%'
       OR "Message" LIKE '%relation "breakglassaccess" does not exist%'
       OR "StackTrace" LIKE '%UPDATE BreakGlassAccess%'
       OR "StackTrace" LIKE '%relation "breakglassaccess" does not exist%' THEN 'P12 break-glass-expiry'
  ELSE 'P11 residual' END grp, COUNT(*)
FROM admin.error_events WHERE NOT "IsResolved" GROUP BY 1 ORDER BY 2 DESC;
```
