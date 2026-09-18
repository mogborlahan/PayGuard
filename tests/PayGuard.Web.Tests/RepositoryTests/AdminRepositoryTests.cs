using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;

namespace PayGuard.Web.Tests.RepositoryTests;

public class AdminRepositoryTests
{
    private static AdminDbContext CreateDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<AdminDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;
        return new AdminDbContext(options);
    }

    private static AdminRepository CreateRepo(AdminDbContext ctx) =>
        new(ctx, Mock.Of<ILogger<AdminRepository>>());

    // ── P2 pagination guards (2201X negative OFFSET) ──────────────────────

    [Fact]
    public async Task GetAuditLogsAsync_NegativeSkip_ClampsToZero()
    {
        using var ctx = CreateDbContext(nameof(GetAuditLogsAsync_NegativeSkip_ClampsToZero));
        var repo = CreateRepo(ctx);
        await repo.AddAuditLogAsync(new AuditLog(Guid.NewGuid(), "X", "T", "1"));

        var ex = await Record.ExceptionAsync(() => repo.GetAuditLogsAsync(skip: -50, take: 10));
        Assert.Null(ex); // negative skip must never reach SQL as a negative OFFSET
    }

    [Fact]
    public async Task GetErrorEventsAsync_NegativeSkip_ClampsToZero()
    {
        using var ctx = CreateDbContext(nameof(GetErrorEventsAsync_NegativeSkip_ClampsToZero));
        var repo = CreateRepo(ctx);

        var ex = await Record.ExceptionAsync(() => repo.GetErrorEventsAsync(skip: -50, take: 10));
        Assert.Null(ex);
    }

    [Fact]
    public async Task GetPendingApprovalRequestsAsync_NegativeSkip_ClampsToZero()
    {
        using var ctx = CreateDbContext(nameof(GetPendingApprovalRequestsAsync_NegativeSkip_ClampsToZero));
        var repo = CreateRepo(ctx);

        var ex = await Record.ExceptionAsync(() => repo.GetPendingApprovalRequestsAsync(-50, 10));
        Assert.Null(ex);
    }

    [Fact]
    public async Task GetConfigurationHistoryAsync_NegativeSkip_ClampsToZero()
    {
        using var ctx = CreateDbContext(nameof(GetConfigurationHistoryAsync_NegativeSkip_ClampsToZero));
        var repo = CreateRepo(ctx);

        var ex = await Record.ExceptionAsync(() => repo.GetConfigurationHistoryAsync("SomeKey", -50, 10));
        Assert.Null(ex);
 }

    [Fact]
    public async Task GetAllBreakGlassSessionsAsync_NegativeSkip_ClampsToZero()
    {
        using var ctx = CreateDbContext(nameof(GetAllBreakGlassSessionsAsync_NegativeSkip_ClampsToZero));
        var repo = CreateRepo(ctx);

        var ex = await Record.ExceptionAsync(() => repo.GetAllBreakGlassSessionsAsync(-50, 10));
        Assert.Null(ex);
 }

    // ── AuditLog Tests ───────────────────────────────────────────────────

    [Fact]
    public async Task AddAuditLogAsync_PersistsLog()
    {
        using var ctx = CreateDbContext(nameof(AddAuditLogAsync_PersistsLog));
        var repo = CreateRepo(ctx);
        var log = new AuditLog(Guid.NewGuid(), "CreateTransaction", "Transaction", Guid.NewGuid().ToString());

        await repo.AddAuditLogAsync(log);

        var saved = await ctx.AuditLogs.FindAsync(log.Id);
        Assert.NotNull(saved);
        Assert.Equal("CreateTransaction", saved!.Action);
    }

    [Fact]
    public async Task AddAuditLogAsync_StampsCreatedAtStrictlyAboveTail()
    {
        // P1 regression (2026-09-18): the chain walk orders by (CreatedAt, Id); if a
        // concurrent writer's CreatedAt (stamped at construction) lands EARLIER than a
        // row appended just before it, correctly-linked rows read as forked and the
        // integrity worker raises false AUDIT CHAIN INTEGRITY BREACH Criticals.
        // AddAuditLogAsync must re-stamp CreatedAt with the tail's stamp as a floor.
        using var ctx = CreateDbContext(nameof(AddAuditLogAsync_StampsCreatedAtStrictlyAboveTail));
        var repo = CreateRepo(ctx);

        // A tail stamped 5s in the "future" — the next append must land strictly after
        // it even though the wall clock has not advanced that far.
        var tail = new AuditLog(Guid.NewGuid(), "Tail", "Entity", "0");
        tail.StampAppendedAtUtc(DateTime.UtcNow.AddSeconds(5));
        ctx.AuditLogs.Add(tail);
        await ctx.SaveChangesAsync();

        var appended = new AuditLog(Guid.NewGuid(), "AfterFutureTail", "Entity", "1");
        await repo.AddAuditLogAsync(appended);

        Assert.True(appended.CreatedAt > tail.CreatedAt,
            $"appended {appended.CreatedAt:O} must be strictly above tail {tail.CreatedAt:O}");
        // And the link must reflect the real tail, not the construction-time chain.
        Assert.Equal(tail.RecordHash, appended.PreviousHash);
    }

    [Fact]
    public async Task AddAuditLogAsync_RapidAppends_ProduceStrictlyIncreasingCreatedAt()
    {
        // Even without lock contention, consecutive appends within one clock tick must
        // get distinct, increasing stamps (tail+1ms floor) — the (CreatedAt, Id) walk's
        // Id tiebreak is a random Guid and cannot be trusted to order ties.
        using var ctx = CreateDbContext(nameof(AddAuditLogAsync_RapidAppends_ProduceStrictlyIncreasingCreatedAt));
        var repo = CreateRepo(ctx);

        for (var i = 0; i < 5; i++)
            await repo.AddAuditLogAsync(new AuditLog(Guid.NewGuid(), $"Action-{i}", "Entity", $"{i}"));

        var rows = await ctx.AuditLogs.OrderBy(l => l.CreatedAt).ToListAsync();
        Assert.Equal(5, rows.Count);
        for (var i = 1; i < rows.Count; i++)
            Assert.True(rows[i].CreatedAt > rows[i - 1].CreatedAt,
                $"row {i} CreatedAt {rows[i].CreatedAt:O} not strictly above predecessor {rows[i - 1].CreatedAt:O}");
        // Chain integrity holds after re-stamping (CreatedAt is not part of RecordHash).
        Assert.Null(rows[0].PreviousHash);
        for (var i = 1; i < rows.Count; i++)
            Assert.Equal(rows[i - 1].RecordHash, rows[i].PreviousHash);
    }

    // ── ErrorEvent FixedAt (time-to-fix tracking, 2026-09-18) ────────────

    [Fact]
    public void ErrorEvent_Resolve_WithoutFixedAt_DefaultsToNow()
    {
        var evt = new ErrorEvent(
            ErrorSource.WebApi, ErrorCategory.Internal, ErrorSeverity.Error, "boom");
        var before = DateTime.UtcNow.AddSeconds(-1);

        evt.Resolve(Guid.NewGuid());

        Assert.True(evt.IsResolved);
        Assert.NotNull(evt.FixedAt);
        Assert.True(evt.FixedAt >= before, "FixedAt must default to the resolution moment");
        Assert.Equal(evt.ResolvedAt, evt.FixedAt);
    }

    [Fact]
    public void ErrorEvent_Resolve_WithBackfilledFixedAt_KeepsSuppliedDate()
    {
        // Batch triage: the fix landed days before the admin recorded it —
        // time-to-fix must reflect the real fix date, not the bookkeeping date.
        var evt = new ErrorEvent(
            ErrorSource.WebApi, ErrorCategory.Internal, ErrorSeverity.Critical, "breach storm");
        var realFixDate = DateTime.UtcNow.AddDays(-11);

        evt.Resolve(Guid.NewGuid(), realFixDate);

        Assert.True(evt.IsResolved);
        Assert.Equal(realFixDate, evt.FixedAt);
        Assert.True(evt.ResolvedAt > evt.FixedAt, "ResolvedAt (bookkeeping) may lag FixedAt");
    }

    [Fact]
    public void ErrorEvent_Reopen_ClearsFixedAt()
    {
        var evt = new ErrorEvent(
            ErrorSource.WebApi, ErrorCategory.Database, ErrorSeverity.Error, "boom");
        evt.Resolve(Guid.NewGuid());

        evt.Reopen();

        Assert.False(evt.IsResolved);
        Assert.Null(evt.ResolvedAt);
        Assert.Null(evt.FixedAt);
    }

    [Fact]
    public async Task GetAuditLogsAsync_ReturnsPaginatedLogs()
    {
        using var ctx = CreateDbContext(nameof(GetAuditLogsAsync_ReturnsPaginatedLogs));
        var repo = CreateRepo(ctx);
        var adminId = Guid.NewGuid();

        for (int i = 0; i < 5; i++)
            ctx.AuditLogs.Add(new AuditLog(adminId, $"Action-{i}", "Entity", $"{i}"));

        await ctx.SaveChangesAsync();

        var page1 = await repo.GetAuditLogsAsync(0, 2);
        Assert.Equal(2, page1.Count);

        var page2 = await repo.GetAuditLogsAsync(2, 2);
        Assert.Equal(2, page2.Count);

        var page3 = await repo.GetAuditLogsAsync(4, 2);
        Assert.Single(page3);
    }

    // ── SystemConfiguration Tests ────────────────────────────────────────

    [Fact]
    public async Task AddConfigurationAsync_PersistsConfig()
    {
        using var ctx = CreateDbContext(nameof(AddConfigurationAsync_PersistsConfig));
        var repo = CreateRepo(ctx);

        await repo.AddConfigurationAsync(new SystemConfiguration("max_escrow_amount", "1000000", "Maximum escrow amount in NGN"));
        await ctx.SaveChangesAsync();

        var saved = await repo.GetConfigurationByKeyAsync("max_escrow_amount");
        Assert.NotNull(saved);
        Assert.Equal("1000000", saved!.Value);
    }

    [Fact]
    public async Task GetConfigurationByKeyAsync_ReturnsNull_WhenNotFound()
    {
        using var ctx = CreateDbContext(nameof(GetConfigurationByKeyAsync_ReturnsNull_WhenNotFound));
        var repo = CreateRepo(ctx);

        var result = await repo.GetConfigurationByKeyAsync("nonexistent_key");

        Assert.Null(result);
    }

    [Fact]
    public async Task GetAllConfigurationsAsync_ReturnsAll()
    {
        using var ctx = CreateDbContext(nameof(GetAllConfigurationsAsync_ReturnsAll));
        var repo = CreateRepo(ctx);

        ctx.SystemConfigurations.Add(new SystemConfiguration("key1", "value1"));
        ctx.SystemConfigurations.Add(new SystemConfiguration("key2", "value2"));
        await ctx.SaveChangesAsync();

        var results = await repo.GetAllConfigurationsAsync();

        Assert.Equal(2, results.Count);
    }

    [Fact]
    public async Task UpdateConfiguration_SavesChanges()
    {
        using var ctx = CreateDbContext(nameof(UpdateConfiguration_SavesChanges));
        var repo = CreateRepo(ctx);
        var config = new SystemConfiguration("test_key", "old_value");
        ctx.SystemConfigurations.Add(config);
        await ctx.SaveChangesAsync();

        config.Update("new_value", Guid.NewGuid(), expectedVersion: 1);
        await ctx.SaveChangesAsync();

        var updated = await repo.GetConfigurationByKeyAsync("test_key");
        Assert.NotNull(updated);
        Assert.Equal("new_value", updated!.Value);
    }
}
