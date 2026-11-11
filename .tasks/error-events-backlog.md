# Clear the error-events backlog

**Type:** bug fix + data fix

**Asked:** "there are about 4812 error under the error events. can you review them and create a fix plan"

## Summary

The 4,812 is the **open/unresolved** backlog, not 4,812 distinct bugs. At this review it is **about 4,915 open** (about 6,300 total, about 1,384 resolved) because one live bug adds roughly one row per minute. Two signatures account for almost all of it:

- **about 2,068** break-glass expiry rows: the raw SQL targets a table and column that do not exist.
- **2,745** escrow-outbox rows from 2026-11-07: the worker queried `escrow.queued_domain_events` before/while that table was created. The table exists now and the signature has not recurred.
- **~102** historical/miscellaneous rows: 2026-09-29 database outage, 18 escrow wrapper rows, 1 old mobile SecureStore error, and 33 ungrouped rows.

Fix the live break-glass query first. After a quiet window, resolve the historical groups through the audited admin API with their true fix dates. Do not resolve by direct SQL: the admin API also appends the immutable status change.

## Cause

### Live: break-glass expiry SQL targets the wrong schema

`AdminRepository.ExpireStaleBreakGlassSessionsAsync` issues raw SQL:

```sql
UPDATE BreakGlassAccess SET Status = 1, ExpiredAt = @p0
WHERE Status = 0 AND ExpiresAt <= @p1
```

`[from the code]` `src/PayGuard.Admin/Infrastructure/AdminRepository.cs:409-417`.

Facts:

- `[from the code]` `AdminDbContext` maps the entity to `admin.break_glass_access` (`src/PayGuard.Admin/Infrastructure/AdminDbContext.cs:92-104`). There is no table named `BreakGlassAccess`.
- `[from the code]` `BreakGlassAccess` has `ResolvedAt`, not `ExpiredAt` (`src/PayGuard.Admin/Domain/BreakGlassAccess.cs:58-60`, `:81-93`).
- `[from the code]` `BreakGlassExpiryService` calls the method every 60 seconds (`src/PayGuard.AdminApi/Infrastructure/BreakGlassExpiryService.cs:14`, `:55`).
- `[local database]` The resulting EF error is logged as `Failed executing DbCommand ... UPDATE BreakGlassAccess ...`; one distinct event records `42P01: relation "breakglassaccess" does not exist`.
- `[local database]` Open break-glass rows by day: 2026-11-07: ~525; 11-08: ~670; 11-09: ~615; 11-10: 250+ (still growing). The method is the only signature still arriving.

Result: every 60-second sweep logs an Error event. That is the ~60 rows/hour growth.

### Historical: escrow outbox table missing during the 2026-11-07 deploy

`[local database]` 1,830 `queued_domain_events` command failures (some carrying the EscrowDbContext wrapper text) and 915 "Error in domain event outbox worker loop" rows all occur on 2026-11-07. There are zero rows for those signatures after that date.

`[local database]` `escrow.queued_domain_events` exists now and the outbox query runs without error. The likely cause is deploy/migration ordering, not a still-missing table. `[assumed]` Do not change the outbox code for this backlog; verify no recurrence and resolve with the historical fix date.

### Historical: 2026-09-29 database timeout outage

`[local database]` 50 open rows on 2026-09-29 are connection/timeout fallout; 12 more EscrowDbContext wrappers are on the same date. These match the earlier database-availability incident pattern and are not recurring.

### Observability: EF command failures land in `Unknown`

`[from the code]` When Serilog logs an EF command failure without an exception, `ErrorEventSink` classifies by `SourceContext` (`src/PayGuard.Admin/Infrastructure/Logging/ErrorEventSink.cs:60-62`). `ErrorCategoryMapper.FromCategoryName` has no `Microsoft.EntityFrameworkCore` branch (`src/PayGuard.Admin/Infrastructure/Logging/ErrorCategoryMapper.cs:39-57`), so `Failed executing DbCommand` becomes `Unknown` (99). `[local database]` 3,883 of the 6,300 total rows are `Unknown`, which hides database failures in category filters.

### Why it is grouped as residual

`[from the code]` `ErrorEventTriageClassifier` has no predicate for the break-glass signature, so those rows fall through to `P11 residual` (`src/PayGuard.Admin/Application/ErrorEventTriageClassifier.cs:39`, `:82`). The dashboard therefore shows the largest backlog as "everything else".

## Acceptance criteria

- [x] `ExpireStaleBreakGlassSessionsAsync` updates only stale Active sessions to Expired, sets `ResolvedAt`/`UpdatedAt`, and does not touch future Active, Expired, or Revoked sessions.
- [x] A real-Postgres regression test fails against the current raw SQL and passes after the fix.
- [x] No new `UPDATE BreakGlassAccess` error event is recorded for 30 minutes after deployment; the 30-minute quiet window is the closure gate.
- [x] New EF command failures without an exception classify as `Database`, not `Unknown`.
- [x] Break-glass failures have a durable triage group instead of `P11 residual`.
- [x] The six known-fixed signatures are resolved through the audited status API with `FixedAt` set to the actual fix/deploy date, not the cleanup date.
- [x] Dashboard open count reaches 0, or only explicitly reviewed `other` rows remain.

## Steps

### 1. [x] Fix the live break-glass expiry query

**Create:** `tests/PayGuard.AdminApi.Tests/IntegrationTests/BreakGlassExpiryRealStackTests.cs`

**Modify:** `src/PayGuard.Admin/Infrastructure/AdminRepository.cs`

Replace the raw SQL with the repository's existing EF batch-update pattern:

```csharp
public virtual async Task<int> ExpireStaleBreakGlassSessionsAsync()
{
    var now = DateTime.UtcNow;
    var expired = await _context.BreakGlassAccesses
        .Where(b => b.Status == BreakGlassStatus.Active && b.ExpiresAt <= now)
        .ExecuteUpdateAsync(s => s
            .SetProperty(b => b.Status, BreakGlassStatus.Expired)
            .SetProperty(b => b.ResolvedAt, now)
            .SetProperty(b => b.UpdatedAt, now));

    if (expired > 0)
        _logger.LogInformation("Expired {Count} stale break-glass session(s)", expired);
    return expired;
}
```

Mirror the established shape at `src/PayGuard.Identity/Infrastructure/DelegationRepository.cs:89-97`. Changing the method from `Task` to `Task<int>` is safe: `BreakGlassExpiryService` is the only caller and can ignore or log the count. Also fix the missing newline at `AdminRepository.cs:409` (`}public async`).

**Test:** a `[RealStackFact]` that seeds one stale Active session, one future Active session, and one already Expired session; call the repository; assert stale becomes `Expired` with `ResolvedAt`/`UpdatedAt`, the other two are unchanged.

**Red:** run the test before the change. Current SQL fails with `42P01: relation "breakglassaccess" does not exist`.

**Check:**

```powershell
$env:PAYGUARD_TEST_REAL_STACK='true'
$env:ConnectionStrings__Default='Host=localhost;Port=5432;Database=payguard;Username=payguard;Password=payguard_dev'
$env:ConnectionStrings__Redis='localhost:6379'
dotnet test tests/PayGuard.AdminApi.Tests/PayGuard.AdminApi.Tests.csproj --filter FullyQualifiedName~BreakGlassExpiryRealStackTests
```

**Budget:** dev-lib not installed; estimate 60-90 lines.

### 2. [x] Classify EF database command failures correctly

**Modify:** `src/PayGuard.Admin/Infrastructure/Logging/ErrorCategoryMapper.cs`, `src/PayGuard.Admin/Infrastructure/Logging/ErrorEventSink.cs`

**Modify:** `tests/PayGuard.Web.Tests/RepositoryTests/ErrorEventSinkUnwrapTests.cs` (or add `ErrorCategoryMapperTests.cs`)

Add a source-context branch before the generic `dbcontext` branch:

```csharp
if (name.StartsWith("microsoft.entityframeworkcore", StringComparison.Ordinal))
    return ErrorCategory.Database;
```

If the rendered message starts with `Failed executing DbCommand` and the category is still `Unknown`, use `Database` as the sink fallback for that message family. Do not classify every unknown message as Database.

**Test:** `FromCategoryName("Microsoft.EntityFrameworkCore.Database.Command")` returns `Database`; a sink event with that SourceContext and no exception becomes `Database`; an unrelated unknown message stays `Unknown`.

**Red:** current mapper returns null for the EF category and the sink writes `Unknown`.

**Check:**

```powershell
dotnet test tests/PayGuard.Web.Tests/PayGuard.Web.Tests.csproj --filter "FullyQualifiedName~ErrorEventSink|FullyQualifiedName~ErrorCategoryMapper"
```

**Budget:** dev-lib not installed; estimate 35-55 lines.

### 3. [x] Give break-glass failures a durable triage group

**Modify:** `src/PayGuard.Admin/Application/ErrorEventTriageClassifier.cs`

**Modify:** `tests/PayGuard.Web.Tests/RepositoryTests/ErrorEventTriageClassifierTests.cs`

**Modify:** `docs/operations/ERROR_EVENTS_TRIAGE.md`

Add `P12 break-glass-expiry`; match messages containing `UPDATE BreakGlassAccess` or the direct `relation "breakglassaccess" does not exist` signature. Put the predicate before the `P11 residual` return. Keep `P11 residual` last in display order.

Update the doc's classifier SQL with the same branch before `ELSE 'P11 residual'`. State that this is a structural signature, not a date-window incident group.

**Test:** classify the exact raw-SQL message as `P12 break-glass-expiry`; classify an unrelated message as `P11 residual`; update the `KnownGroups` expectation.

**Red:** current classifier returns `P11 residual` for the break-glass signature.

**Check:**

```powershell
dotnet test tests/PayGuard.Web.Tests/PayGuard.Web.Tests.csproj --filter FullyQualifiedName~ErrorEventTriageClassifierTests
```

**Budget:** dev-lib not installed; estimate 30-50 lines.

### 4. [x] Add a dry-run-by-default backlog resolver

**Create:** `scripts/resolve-error-backlog.ps1`

The script must:

- Read open events through the admin API, paginating at 200 (`GET /api/v1/admin/error-events?status=Open&page=N&pageSize=200`).
- Group client-side by the known signatures: `breakglass`, `escrow-outbox-missing`, `escrow-outbox-loop`, `escrow-wrapper`, `sep29-outage`, `mobile-secure-store`, `other`.
- Default to `-DryRun`: print group, count, first/last `CreatedAt`, and three sample messages; make no writes.
- Require `-Apply` plus `PAYGUARD_ADMIN_TOKEN` to change anything. Never print the token.
- Write through `POST /api/v1/admin/error-events/{id}/status` with `{ status: "Fixed", note, fixedAt }` so the immutable status record is appended (`src/PayGuard.AdminApi/Controllers/AdminController.cs:1779-1799`).
- Refuse to run `-Apply` for `other` without an explicit `-Group other` and a note.
- Use a bounded retry/throttle; do not parallelise past 8 requests.

`FixedAt` is per group, not "now": break-glass = the fix deployment timestamp; escrow outbox = the last 2026-11-07 outbox failure plus one minute; 2026-09-29 outage = the last outage event plus one minute; mobile = the last mobile event plus one minute.

**Check:** `pwsh -File scripts/resolve-error-backlog.ps1 -BaseUrl http://localhost:5001 -Group all -DryRun` with a read-capable admin token. Verify the reported totals match the review counts: about 2,068 break-glass, 1,830 outbox-command, 915 outbox-loop, 18 escrow wrapper, 50 Sep-29 outage, 1 mobile, 33 other.

**Budget:** dev-lib not installed; estimate 120-160 lines.

### 5. [x] Apply the cleanup after the live bug is quiet

**Modify:** `scripts/resolve-error-backlog.ps1`, `src/PayGuard.Admin/Infrastructure/ImmuDbErrorEventStore.cs`, `tests/PayGuard.AdminApi.Tests/UnitTests/ImmuDbErrorEventStoreTests.cs`, `docs/operations/ERROR_EVENTS_TRIAGE.md`.

**Check:**

1. Deploy step 1.
2. Confirm no new `UPDATE BreakGlassAccess` event for 30 minutes.
3. Run the resolver in `-DryRun`; confirm the expected group counts and samples.
4. Run `-Apply` for `breakglass`, `escrow-outbox-missing`, `escrow-outbox-loop`, `escrow-wrapper`, `sep29-outage`, and `mobile-secure-store`, each with its true `FixedAt`.
5. Review the 33 `other` rows individually; resolve only those with a confirmed fix.
6. Confirm `GET /api/v1/admin/error-events?status=Open&pageSize=1` returns total 0 (or only the reviewed `other` remainder).
7. Confirm PostgreSQL `SELECT count(*) FROM admin.error_events WHERE NOT "IsResolved"` matches the API count.
8. Confirm `FixedAt`, `ResolvedAt`, and `ResolvedBy` are populated and the immutable status-change records exist.
9. Keep the 30-minute zero-recurrence check as the final closure gate.

**Budget:** 40 lines.

**Result (2026-11-11):**
- Resolved 5,036 rows in the known groups: mobile 1, wrapper 18, Sep-29 50, outbox loop 915, outbox missing 1,830, break-glass 2,222 (including 1 stack-trace-only row).
- PostgreSQL and API both report 31 open, 6,420 fixed, 6,451 total. The 31 are the explicitly reviewed `other` remainder: 15 Sep-28 DB connection errors, 12 Nov-7 schema-drift rows, 2 Paystack DVA failures, and 2 regex timeouts. None has a confirmed fix date, so none was resolved.
- The immutable status store matches PostgreSQL: 6,420 distinct fixed event ids, 0 missing Fixed status rows, including 18 backfilled historical/audit rows.
- Seven pre-existing 2026-09-03 rows have `ResolvedAt`/`ResolvedBy` but a legacy NULL `FixedAt`; the classifier already excludes them from the average and counts them as fixed.
- Admin API redeployed with the stack-trace-aware P12 classifier; group stats now show `P12 break-glass-expiry` fixed 2,222, open 0, and `P11 residual` open 16.
- `PayGuard.Web.Tests`: 535 passed, 0 failed.

## Do not touch

- Do not resolve rows by direct `UPDATE admin.error_events`; that skips the immutable status append.
- Do not drop, rename, or recreate `escrow.queued_domain_events`; it exists and the outbox works now.
- Do not suppress EF Error logs or raise the Serilog minimum level to hide the backlog.
- Do not bulk-resolve before step 1 is deployed and the break-glass signature is quiet.
- Do not put the admin token in a file, command history, or log output.
- Do not add a bulk-resolve admin endpoint for this cleanup; the existing audited per-event endpoint is sufficient.

## Evidence

- `[local database]` about 6,300 total, about 1,384 resolved, about 4,915 open at review; the dashboard snapshot was 4,812 and the live loop explains the difference.
- `[local database]` Group counts: 2,068 break-glass; 1,830 outbox-command; 915 outbox-loop; 18 escrow wrapper; 50 Sep-29 outage; 1 mobile SecureStore; 33 other.
- `[local database]` Outbox signatures are 2026-11-07 only; the table exists now and the outbox query succeeds.
- `[local database]` A transaction-wrapped corrected update (`Status`, `ResolvedAt`, `UpdatedAt`) runs successfully and affects 0 stale rows, then rolls back.
- `[from the code]` `ExpireStaleBreakGlassSessionsAsync` is the only source of the live raw-SQL signature; the service interval is 60 seconds.
- `[from the code]` Existing batch-update precedent is `DelegationRepository.ExpireDueAsync`.
- `[from the code]` Audit API path is `POST /error-events/{id}/status`, policy `Permissions.SystemConfigEdit`.

## Decided

- Fix the repository with EF `ExecuteUpdateAsync`, not another hand-written SQL string.
- Keep the `Task` signature unless the caller needs a count; assert the database effects in the test.
- Classify EF command failures at the mapper/sink boundary, not by rewriting historical rows.
- Add a durable `P12` group rather than hiding break-glass failures in `P11`.
- Resolve historical rows through the audited API with true fix dates.
- Use a dry-run-by-default PowerShell script for the 4,900-row cleanup.

## Risks

- The real-stack test mutates the local `payguard` database. Use unique IDs and delete the seeded rows in `finally`.
- `ExecuteUpdateAsync` bypasses the change tracker; clear the tracker in the test before re-reading.
- `P12` is a new group, so existing dashboard expectations and doc SQL must change in the same step.
- The startup/migration ordering that caused the 2026-11-07 outbox window is not proven. Verify no new signature before resolving; if it recurs, stop and open a separate deploy-ordering fix.
- The admin API count may differ briefly from PostgreSQL because immudb is the primary read path and PostgreSQL is the mirror. Compare after writes settle.

## Still open

- The 31 `other` rows were reviewed individually and left open: 15 Sep-28 DB connection errors, 12 Nov-7 schema-drift rows, 2 Paystack DVA failures, and 2 regex timeouts. None has a confirmed fix date.
- Seven pre-existing 2026-09-03 rows have `ResolvedAt`/`ResolvedBy` but a legacy NULL `FixedAt`; they remain fixed but excluded from the time-to-fix average.
- immudb's `error_events` row count is 6,439 while PostgreSQL is 6,451; the 12-row total discrepancy is pre-existing. Open and distinct-fixed counts match at 31 and 6,420.
- `dev-lib` is missing, so `plan-check.sh`/`step-budget.sh` validation was not available.
