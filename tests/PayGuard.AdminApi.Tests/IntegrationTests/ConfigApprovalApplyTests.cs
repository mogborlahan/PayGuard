using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;

namespace PayGuard.AdminApi.Tests.IntegrationTests;

/// <summary>
/// Maker-checker tests for Tier 2 configuration changes (§9.2/§13.2).
///
/// Approving a Tier 2/3 change must actually WRITE the configuration value. Approving
/// used to only flip the approval row's status, so an approved kill-switch change was
/// never applied: the system stayed locked while the API reported success, and the
/// pending request blocked every later attempt for the same key.
/// </summary>
public class ConfigApprovalApplyTests : IntegrationTestBase
{
    public ConfigApprovalApplyTests(CustomWebApplicationFactory factory) : base(factory) { }

    private static readonly Guid MakerId = Guid.Parse("C1111111-1111-1111-1111-111111111111");
    private static readonly Guid CheckerId = Guid.Parse("C2222222-2222-2222-2222-222222222222");

    private HttpClient SuperAdminClient(Guid userId)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        var claims = new TestAuthClaims { UserId = userId, Role = "SuperAdmin", Claims = [] };
        var json = JsonSerializer.Serialize(claims, JsonOptions);
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            TestAuthHandler.SchemeName, Convert.ToBase64String(Encoding.UTF8.GetBytes(json)));
        return client;
    }

    /// <summary>
    /// Seeds an existing Tier 2 key. Config keys are normally seeded at startup — the
    /// approval flow under test only applies to keys that already exist.
    /// </summary>
    private async Task SeedTier2ConfigAsync(string key, string value)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        if (await db.SystemConfigurations.AnyAsync(c => c.Key == key))
            return;

        db.SystemConfigurations.Add(new SystemConfiguration(
            key, value, "config approval test", ConfigTier.Sensitive, ConfigValueType.Bool, false,
            ConfigCategory.FeatureFlags));
        await db.SaveChangesAsync();
    }

    private async Task<string?> CurrentValueAsync(string key)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        return (await db.SystemConfigurations.AsNoTracking().FirstOrDefaultAsync(c => c.Key == key))?.Value;
    }

    private async Task<SystemConfiguration?> ConfigAsync(string key)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        return await db.SystemConfigurations.AsNoTracking().FirstOrDefaultAsync(c => c.Key == key);
    }

    private async Task<int> PendingCountForAsync(string key)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        return await db.ApprovalRequests.AsNoTracking()
            .CountAsync(a => a.ConfigKey == key && a.Status == ApprovalStatus.Pending);
    }

    private async Task<List<SystemConfigurationHistory>> HistoryAsync(string key)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        return await db.ConfigurationHistory.AsNoTracking()
            .Where(h => h.Key == key)
            .ToListAsync();
    }

    private async Task<ApprovalRequest?> ApprovalAsync(Guid id)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        return await db.ApprovalRequests.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id);
    }

    private async Task<Guid> SeedLegacyPendingApprovalAsync(string key, Guid makerId)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        // No ConfigKey/ProposedValue — mirrors rows created before structured intent existed.
        var request = new ApprovalRequest(
            ApprovalRequestType.ConfigChangeTier2, null, 0, makerId, $"[{key}] true — legacy row");
        db.ApprovalRequests.Add(request);
        await db.SaveChangesAsync();
        return request.Id;
    }

    [Fact]
    public async Task ApprovingATier2ConfigChange_AppliesTheValue()
    {
        const string key = "test.approval.applied";
        await SeedTier2ConfigAsync(key, "false");

        // Maker requests the change.
        var maker = SuperAdminClient(MakerId);
        var requestResponse = await maker.PutAsJsonAsync($"/api/v1/admin/config/governance/{key}",
            new { value = "true", reason = "apply-on-approve test", expectedVersion = 1 });

        requestResponse.EnsureSuccessStatusCode();
        var change = await ReadAsAsync<ConfigurationChangeResult>(requestResponse);
        Assert.NotNull(change);
        Assert.Equal("pending_approval", change!.Status);
        Assert.NotNull(change.ApprovalId);

        // Nothing is live until a second, distinct SuperAdmin approves.
        Assert.Equal("false", await CurrentValueAsync(key));

        // Checker approves — the value must actually be written.
        var checker = SuperAdminClient(CheckerId);
        var reviewResponse = await checker.PostAsJsonAsync(
            $"/api/v1/admin/config/approvals/{change.ApprovalId}/review",
            new { reason = "approve" });

        Assert.True(reviewResponse.IsSuccessStatusCode, await reviewResponse.Content.ReadAsStringAsync());
        var reviewed = await ReadAsAsync<ApprovalRequestResult>(reviewResponse);
        Assert.NotNull(reviewed);
        Assert.Equal("Approved", reviewed!.Status);
        Assert.False(string.IsNullOrWhiteSpace(reviewed.AppliedMessage),
            "the approve response must report what was applied, not just that the request was approved");

        Assert.Equal("true", await CurrentValueAsync(key));

        var history = await HistoryAsync(key);
        var applied = history.Where(h => h.ApprovalStatus == ConfigChangeApprovalStatus.Approved).ToList();
        Assert.NotEmpty(applied);
        Assert.Contains(applied, h => h.NewValueMasked == "true" && h.ApprovedBy == CheckerId);
    }

    [Fact]
    public async Task ApprovingAConfigChange_LeavesTheApprovalAndValueConsistent()
    {
        const string key = "test.approval.consistency";
        await SeedTier2ConfigAsync(key, "false");

        var maker = SuperAdminClient(MakerId);
        var requestResponse = await maker.PutAsJsonAsync($"/api/v1/admin/config/governance/{key}",
            new { value = "true", reason = "consistency test", expectedVersion = 1 });
        requestResponse.EnsureSuccessStatusCode();
        var change = await ReadAsAsync<ConfigurationChangeResult>(requestResponse);

        var checker = SuperAdminClient(CheckerId);
        var reviewResponse = await checker.PostAsJsonAsync(
            $"/api/v1/admin/config/approvals/{change!.ApprovalId}/review",
            new { reason = "approve" });
        Assert.True(reviewResponse.IsSuccessStatusCode, await reviewResponse.Content.ReadAsStringAsync());

        var approval = await ApprovalAsync(change.ApprovalId!.Value);
        Assert.NotNull(approval);
        Assert.Equal(ApprovalStatus.Approved, approval!.Status);
        Assert.Equal(CheckerId, approval.ReviewedBy);
        // The structured intent survives so the audit trail shows what was approved.
        Assert.Equal(key, approval.ConfigKey);
        Assert.Equal("true", approval.ProposedValue);
    }

    [Fact]
    public async Task ApprovingAConfigChangeWithNoStructuredIntent_IsRejectedAndNotMarkedApproved()
    {
        const string key = "test.approval.legacy";
        await SeedTier2ConfigAsync(key, "false");
        var approvalId = await SeedLegacyPendingApprovalAsync(key, MakerId);

        var checker = SuperAdminClient(CheckerId);
        var reviewResponse = await checker.PostAsJsonAsync(
            $"/api/v1/admin/config/approvals/{approvalId}/review",
            new { reason = "approve" });

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, reviewResponse.StatusCode);
        var (_, error) = await ReadResponse<ApprovalRequestResult>(reviewResponse);
        Assert.NotNull(error);
        Assert.Contains("structured config intent", error!.Error, StringComparison.OrdinalIgnoreCase);

        // Refusing must not leave a half-done approval behind.
        var approval = await ApprovalAsync(approvalId);
        Assert.Equal(ApprovalStatus.Pending, approval!.Status);
        Assert.Equal("false", await CurrentValueAsync(key));
    }

    [Fact]
    public async Task AConfigChangeCannotBeApprovedByItsOwnMaker_AndNothingIsApplied()
    {
        const string key = "test.approval.selfreview";
        await SeedTier2ConfigAsync(key, "false");

        // Same SuperAdmin makes and tries to approve the change.
        var maker = SuperAdminClient(MakerId);
        var requestResponse = await maker.PutAsJsonAsync($"/api/v1/admin/config/governance/{key}",
            new { value = "true", reason = "self-review test", expectedVersion = 1 });
        requestResponse.EnsureSuccessStatusCode();
        var change = await ReadAsAsync<ConfigurationChangeResult>(requestResponse);

        var reviewResponse = await maker.PostAsJsonAsync(
            $"/api/v1/admin/config/approvals/{change!.ApprovalId}/review",
            new { reason = "approve" });

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, reviewResponse.StatusCode);
        // Rejection point matters: the value must not be written before the maker/checker check.
        Assert.Equal("false", await CurrentValueAsync(key));
        var approval = await ApprovalAsync(change.ApprovalId!.Value);
        Assert.Equal(ApprovalStatus.Pending, approval!.Status);
    }

    [Fact]
    public async Task ANewTier2KeyDoesNotExistUntilItsChangeIsApproved()
    {
        const string key = "test.newkey.tier2";
        Assert.Null(await ConfigAsync(key));

        var maker = SuperAdminClient(MakerId);
        var requestResponse = await maker.PutAsJsonAsync($"/api/v1/admin/config/governance/{key}",
            new { value = "true", reason = "new tier 2 key", expectedVersion = 1, tier = 2 });

        Assert.True(requestResponse.IsSuccessStatusCode, await requestResponse.Content.ReadAsStringAsync());
        var change = await ReadAsAsync<ConfigurationChangeResult>(requestResponse);
        Assert.Equal("pending_approval", change!.Status);

        // The whole point: the key (and therefore its value) must not exist while pending.
        // Only the pending marker is recorded — nothing is created until approval.
        Assert.Null(await ConfigAsync(key));
        var pendingHistory = await HistoryAsync(key);
        Assert.DoesNotContain(pendingHistory, h => h.Action == "created");
        Assert.Contains(pendingHistory, h => h.Action == "create_pending");

        var checker = SuperAdminClient(CheckerId);
        var reviewResponse = await checker.PostAsJsonAsync(
            $"/api/v1/admin/config/approvals/{change.ApprovalId}/review",
            new { reason = "approve" });
        Assert.True(reviewResponse.IsSuccessStatusCode, await reviewResponse.Content.ReadAsStringAsync());

        var created = await ConfigAsync(key);
        Assert.NotNull(created);
        Assert.Equal("true", created!.Value);
        // Tier comes from the approval request type, not from a self-declared request field.
        Assert.Equal(ConfigTier.Sensitive, created.Tier);

        var history = await HistoryAsync(key);
        Assert.Contains(history, h => h.Action == "created" && h.ApprovalStatus == ConfigChangeApprovalStatus.Approved);
        Assert.Contains(history, h => h.Action == "create_pending");
    }

    [Fact]
    public async Task ANewSecretTier2KeyIsRefusedBecauseSecrecyCannotBeCarried()
    {
        const string key = "test.newkey.secret";

        var maker = SuperAdminClient(MakerId);
        var response = await maker.PutAsJsonAsync($"/api/v1/admin/config/governance/{key}",
            new { value = "s3cret", reason = "new secret key", expectedVersion = 1, tier = 2, isSecret = true });

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
        var (_, error) = await ReadResponse<ConfigurationChangeResult>(response);
        Assert.Contains("secret", error!.Error, StringComparison.OrdinalIgnoreCase);

        Assert.Null(await ConfigAsync(key));
        Assert.Equal(0, await PendingCountForAsync(key));
    }

    [Fact]
    public async Task APendingChangeForOneKeyDoesNotBlockChangesToOtherKeys()
    {
        const string blockedKey = "test.approval.scope.a";
        const string otherKey = "test.approval.scope.b";
        await SeedTier2ConfigAsync(blockedKey, "false");
        await SeedTier2ConfigAsync(otherKey, "false");

        var maker = SuperAdminClient(MakerId);
        var first = await maker.PutAsJsonAsync($"/api/v1/admin/config/governance/{blockedKey}",
            new { value = "true", reason = "scope test", expectedVersion = 1 });
        first.EnsureSuccessStatusCode();
        var firstChange = await ReadAsAsync<ConfigurationChangeResult>(first);

        var second = await maker.PutAsJsonAsync($"/api/v1/admin/config/governance/{otherKey}",
            new { value = "true", reason = "scope test", expectedVersion = 1 });
        second.EnsureSuccessStatusCode();
        var secondChange = await ReadAsAsync<ConfigurationChangeResult>(second);

        Assert.Equal("pending_approval", secondChange!.Status);
        // A request for another key must be its own request, not the first key's.
        Assert.NotNull(secondChange.ApprovalId);
        Assert.NotEqual(firstChange!.ApprovalId, secondChange.ApprovalId);

        var otherApproval = await ApprovalAsync(secondChange.ApprovalId!.Value);
        Assert.Equal(otherKey, otherApproval!.ConfigKey);
    }

    [Fact]
    public async Task RejectingATier2ConfigChange_LeavesTheValueUntouched()
    {
        const string key = "test.approval.rejected";
        await SeedTier2ConfigAsync(key, "false");

        var maker = SuperAdminClient(MakerId);
        var requestResponse = await maker.PutAsJsonAsync($"/api/v1/admin/config/governance/{key}",
            new { value = "true", reason = "reject test", expectedVersion = 1 });
        requestResponse.EnsureSuccessStatusCode();
        var change = await ReadAsAsync<ConfigurationChangeResult>(requestResponse);

        var checker = SuperAdminClient(CheckerId);
        var reviewResponse = await checker.PostAsJsonAsync(
            $"/api/v1/admin/config/approvals/{change!.ApprovalId}/review",
            new { reason = "not now" });

        reviewResponse.EnsureSuccessStatusCode();
        Assert.Equal("false", await CurrentValueAsync(key));

        // A rejected request must not keep blocking the key for later changes.
        var again = await maker.PutAsJsonAsync($"/api/v1/admin/config/governance/{key}",
            new { value = "true", reason = "second attempt", expectedVersion = 1 });
        again.EnsureSuccessStatusCode();
        var second = await ReadAsAsync<ConfigurationChangeResult>(again);
        Assert.Equal("pending_approval", second!.Status);
        Assert.NotEqual(change.ApprovalId, second.ApprovalId);
    }
}
