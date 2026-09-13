using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;

namespace PayGuard.AdminApi.Tests.UnitTests;

/// <summary>
/// Tests for the verifiable audit export feature: hash-chain verification,
/// HMAC-signed export round-trip, retention reporting, and fail-closed signing.
/// </summary>
public class AuditExportServiceTests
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

    private static AuditExportService CreateService(
        AdminRepository repo,
        string? signingKey = null)
    {
        // Only include the signing key when explicitly provided — a null key
        // exercises the fail-closed path (export throws / verify returns false).
        var config = new Dictionary<string, string?>();
        if (signingKey is not null)
            config["AuditExport:SigningKey"] = signingKey;

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(config)
            .Build();

        return new AuditExportService(repo, configuration, Mock.Of<ILogger<AuditExportService>>());
    }

    private static async Task SeedLogsAsync(AdminDbContext ctx, int count = 3)
    {
        // Insert in order so the hash chain is contiguous. A tiny delay between
        // inserts guarantees strictly-increasing CreatedAt so the repository's
        // OrderBy(CreatedAt).ThenBy(Id) chain order matches insertion order.
        string? previous = null;
        var adminId = Guid.NewGuid();
        for (var i = 0; i < count; i++)
        {
            var log = new AuditLog(adminId, $"Action-{i}", "Transaction", $"{i}", $"details-{i}", previous);
            ctx.AuditLogs.Add(log);
            previous = log.RecordHash;
            await Task.Delay(1);
        }
        await ctx.SaveChangesAsync();
    }

    // ── Chain verification ─────────────────────────────────────────────

    [Fact]
    public async Task VerifyChainAsync_WithUntamperedLogs_ReturnsValid()
    {
        using var ctx = CreateDbContext(nameof(VerifyChainAsync_WithUntamperedLogs_ReturnsValid));
        var repo = CreateRepo(ctx);
        await SeedLogsAsync(ctx);

        var service = CreateService(repo, signingKey: "test-signing-key-1234567890");
        var result = await service.VerifyChainAsync();

        Assert.True(result.IsValid);
        Assert.Equal(3, result.TotalRecords);
        Assert.Equal(3, result.VerifiedRecords);
        Assert.Equal(0, result.MismatchedRecords);
        Assert.NotNull(result.FirstRecordHash);
        Assert.NotNull(result.LastRecordHash);
    }

    [Fact]
    public async Task VerifyChainAsync_WithTamperedLog_DetectsMismatch()
    {
        using var ctx = CreateDbContext(nameof(VerifyChainAsync_WithTamperedLog_DetectsMismatch));
        var repo = CreateRepo(ctx);
        await SeedLogsAsync(ctx);

        // Tamper with the middle record's details (simulates in-place modification).
        var tampered = ctx.AuditLogs.OrderBy(l => l.CreatedAt).Skip(1).First();
        ctx.AuditLogs.Remove(tampered);
        await ctx.SaveChangesAsync();
        var replacement = new AuditLog(
            tampered.AdminId, tampered.Action, tampered.EntityType, tampered.EntityId,
            "TAMPERED-DETAILS", tampered.PreviousHash);
        ctx.AuditLogs.Add(replacement);
        await ctx.SaveChangesAsync();

        var service = CreateService(repo, signingKey: "test-signing-key-1234567890");
        var result = await service.VerifyChainAsync();

        Assert.False(result.IsValid);
        Assert.True(result.MismatchedRecords >= 1);
    }

    [Fact]
    public async Task VerifyChainAsync_WithEmptyTable_ReturnsValid()
    {
        using var ctx = CreateDbContext(nameof(VerifyChainAsync_WithEmptyTable_ReturnsValid));
        var repo = CreateRepo(ctx);

        var service = CreateService(repo, signingKey: "test-signing-key-1234567890");
        var result = await service.VerifyChainAsync();

        Assert.True(result.IsValid);
        Assert.Equal(0, result.TotalRecords);
    }

    [Fact]
    public async Task VerifyChainAsync_WhenWrittenThroughRepository_IsValid()
    {
        // Regression test: AddAuditLogAsync used to persist records without chaining onto
        // the tail (every record was hashed as if it were first in the chain), so
        // VerifyChainAsync flagged every record after the first as a mismatch. Records
        // written through the repository must now chain onto the real tail.
        using var ctx = CreateDbContext(nameof(VerifyChainAsync_WhenWrittenThroughRepository_IsValid));
        var repo = CreateRepo(ctx);
        var adminId = Guid.NewGuid();

        for (var i = 0; i < 3; i++)
        {
            await repo.AddAuditLogAsync(new AuditLog(adminId, $"Action-{i}", "Transaction", $"{i}", $"details-{i}"));
            await Task.Delay(1);
        }

        var all = await ctx.AuditLogs.OrderBy(l => l.CreatedAt).ThenBy(l => l.Id).ToListAsync();
        Assert.Equal(3, all.Count);
        Assert.Null(all[0].PreviousHash);
        Assert.Equal(all[0].RecordHash, all[1].PreviousHash);
        Assert.Equal(all[1].RecordHash, all[2].PreviousHash);

        var service = CreateService(repo, signingKey: "test-signing-key-1234567890");
        var result = await service.VerifyChainAsync();

        Assert.True(result.IsValid);
        Assert.Equal(3, result.TotalRecords);
        Assert.Equal(3, result.VerifiedRecords);
        Assert.Equal(0, result.MismatchedRecords);
    }

    // ── T-2: on-behalf-of subject (§27.12) ────────────────────────────────

    [Fact]
    public async Task VerifyChainAsync_WithOnBehalfRecord_IsValid()
    {
        // T-2: an operator action performed on behalf of a user must verify through
        // the chain — the subject is hashed in, and the operator/subject pair rides
        // together in one tamper-evident record.
        using var ctx = CreateDbContext(nameof(VerifyChainAsync_WithOnBehalfRecord_IsValid));
        var repo = CreateRepo(ctx);
        var operatorId = Guid.NewGuid();
        var subjectId = Guid.NewGuid();

        await repo.AddAuditLogAsync(new AuditLog(
            operatorId, "delegation.admin_revoke", "Delegation", Guid.NewGuid().ToString(),
            "onBehalfOfDelegation=…", actorType: "Admin", onBehalfOfUserId: subjectId));
        await Task.Delay(1);
        await repo.AddAuditLogAsync(new AuditLog(
            operatorId, "Action-2", "Transaction", "2", "details-2", actorType: "Admin"));

        var service = CreateService(repo, signingKey: "test-signing-key-1234567890");
        var result = await service.VerifyChainAsync();

        Assert.True(result.IsValid);
        Assert.Equal(2, result.TotalRecords);
        Assert.Equal(2, result.VerifiedRecords);
        Assert.Equal(0, result.MismatchedRecords);
    }

    [Fact]
    public async Task VerifyChainAsync_TamperedOnBehalfSubject_Detected()
    {
        // T-2: forging the on-behalf-of subject (re-writing the row with a different
        // subject) must break the chain exactly like any other tamper.
        using var ctx = CreateDbContext(nameof(VerifyChainAsync_TamperedOnBehalfSubject_Detected));
        var repo = CreateRepo(ctx);
        var operatorId = Guid.NewGuid();
        var subjectId = Guid.NewGuid();
        var delegationId = Guid.NewGuid().ToString();

        await repo.AddAuditLogAsync(new AuditLog(
            operatorId, "delegation.admin_revoke", "Delegation", delegationId,
            "onBehalfOfDelegation=…", actorType: "Admin", onBehalfOfUserId: subjectId));
        await Task.Delay(1);
        await repo.AddAuditLogAsync(new AuditLog(
            operatorId, "Action-2", "Transaction", "2", "details-2", actorType: "Admin"));

        // Forge: replace the on-behalf row with a different subject (simulates a
        // malicious rewrite that keeps the operator but re-points the blame).
        var original = ctx.AuditLogs.First(l => l.Action == "delegation.admin_revoke");
        ctx.AuditLogs.Remove(original);
        await ctx.SaveChangesAsync();
        ctx.AuditLogs.Add(new AuditLog(
            operatorId, "delegation.admin_revoke", "Delegation", delegationId,
            "onBehalfOfDelegation=…", actorType: "Admin", onBehalfOfUserId: Guid.NewGuid()));
        await ctx.SaveChangesAsync();

        var service = CreateService(repo, signingKey: "test-signing-key-1234567890");
        var result = await service.VerifyChainAsync();

        Assert.False(result.IsValid);
        Assert.True(result.MismatchedRecords >= 1);
    }

    [Fact]
    public async Task ExportAsync_IncludesOnBehalfOfSubject()
    {
        // T-2: the verifiable export must carry the structured subject so a third
        // party re-verifying the envelope can confirm both identities.
        using var ctx = CreateDbContext(nameof(ExportAsync_IncludesOnBehalfOfSubject));
        var repo = CreateRepo(ctx);
        var operatorId = Guid.NewGuid();
        var subjectId = Guid.NewGuid();

        await repo.AddAuditLogAsync(new AuditLog(
            operatorId, "delegation.admin_revoke", "Delegation", Guid.NewGuid().ToString(),
            "onBehalfOfDelegation=…", actorType: "Admin", onBehalfOfUserId: subjectId));

        var service = CreateService(repo, signingKey: "test-signing-key-1234567890");
        var export = await service.ExportAsync();

        var record = Assert.Single(export.Records);
        Assert.Equal(subjectId, record.OnBehalfOfUserId);
        Assert.Equal(operatorId, record.AdminId);
        Assert.True(export.ChainVerification.IsValid);
    }

    // ── Export + signature round-trip ───────────────────────────────────

    [Fact]
    public async Task ExportAsync_ProducesVerifiableSignature()
    {
        using var ctx = CreateDbContext(nameof(ExportAsync_ProducesVerifiableSignature));
        var repo = CreateRepo(ctx);
        await SeedLogsAsync(ctx);

        var service = CreateService(repo, signingKey: "test-signing-key-1234567890");
        var export = await service.ExportAsync();

        Assert.Equal(3, export.RecordCount);
        Assert.NotNull(export.ManifestHash);
        Assert.NotNull(export.Signature);
        Assert.True(export.ChainVerification.IsValid);
        Assert.Equal("HMAC-SHA256", export.SignatureAlgorithm);
        Assert.Equal(3, export.Records.Count);

        // Round-trip: signature must verify against the manifest hash.
        Assert.True(service.VerifyExportSignature(export.ManifestHash, export.Signature));
        // Tampered signature must fail.
        Assert.False(service.VerifyExportSignature(export.ManifestHash, export.Signature + "0"));
        // Tampered manifest hash must fail.
        Assert.False(service.VerifyExportSignature(export.ManifestHash.ToUpperInvariant(), export.Signature));
    }

    [Fact]
    public async Task ExportAsync_WithoutSigningKey_Throws()
    {
        using var ctx = CreateDbContext(nameof(ExportAsync_WithoutSigningKey_Throws));
        var repo = CreateRepo(ctx);
        await SeedLogsAsync(ctx);

        var service = CreateService(repo, signingKey: null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExportAsync());
    }

    [Fact]
    public async Task VerifyExportSignature_WithoutSigningKey_ReturnsFalse()
    {
        using var ctx = CreateDbContext(nameof(VerifyExportSignature_WithoutSigningKey_ReturnsFalse));
        var repo = CreateRepo(ctx);

        var service = CreateService(repo, signingKey: null);

        Assert.False(service.VerifyExportSignature("abc", "def"));
    }

    [Fact]
    public async Task VerifyExportSignature_WithBlankInputs_ReturnsFalse()
    {
        using var ctx = CreateDbContext(nameof(VerifyExportSignature_WithBlankInputs_ReturnsFalse));
        var repo = CreateRepo(ctx);

        var service = CreateService(repo, signingKey: "test-signing-key-1234567890");

        Assert.False(service.VerifyExportSignature("", "sig"));
        Assert.False(service.VerifyExportSignature("hash", ""));
        Assert.False(service.VerifyExportSignature("", ""));
    }

    // ── Retention ──────────────────────────────────────────────────────

    [Fact]
    public async Task GetRetentionDaysAsync_UsesConfiguredValue()
    {
        using var ctx = CreateDbContext(nameof(GetRetentionDaysAsync_UsesConfiguredValue));
        var repo = CreateRepo(ctx);
        await ctx.SystemConfigurations.AddAsync(
            new SystemConfiguration(AuditExportService.DefaultRetentionDaysKey, "90", "Retention window"));
        await ctx.SaveChangesAsync();

        var service = CreateService(repo, signingKey: "test-signing-key-1234567890");
        var days = await service.GetRetentionDaysAsync();

        Assert.Equal(90, days);
    }

    [Fact]
    public async Task GetRetentionDaysAsync_DefaultsTo365()
    {
        using var ctx = CreateDbContext(nameof(GetRetentionDaysAsync_DefaultsTo365));
        var repo = CreateRepo(ctx);

        var service = CreateService(repo, signingKey: "test-signing-key-1234567890");
        var days = await service.GetRetentionDaysAsync();

        Assert.Equal(AuditExportService.DefaultRetentionDays, days);
    }

    [Fact]
    public async Task GetRetentionInfoAsync_ReportsCounts()
    {
        using var ctx = CreateDbContext(nameof(GetRetentionInfoAsync_ReportsCounts));
        var repo = CreateRepo(ctx);

        var adminId = Guid.NewGuid();
        ctx.AuditLogs.Add(new AuditLog(adminId, "OldAction", "Transaction", "1", "old"));
        ctx.AuditLogs.Add(new AuditLog(adminId, "RecentAction", "Transaction", "2", "recent"));
        await ctx.SaveChangesAsync();

        var service = CreateService(repo, signingKey: "test-signing-key-1234567890");
        var info = await service.GetRetentionInfoAsync();

        Assert.Equal(AuditExportService.DefaultRetentionDays, info.RetentionDays);
        Assert.Equal(2, info.TotalRecords);
        // Both records are fresh → both inside the (365-day) retention window.
        Assert.Equal(2, info.WithinRetentionCount);
        Assert.Equal(0, info.OutsideRetentionCount);
    }

    [Fact]
    public void SignatureAlgorithm_IsHmacSha256()
    {
        // Constant sanity check for the export envelope contract.
        Assert.Equal("HMAC-SHA256", PayGuard.Admin.Infrastructure.AuditExportService.SignatureAlgorithm);
    }
}
