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
