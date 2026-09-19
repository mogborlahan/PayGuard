using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;

namespace PayGuard.AdminApi.Tests.IntegrationTests;

/// <summary>
/// Governance floor for configuration (§13.2): the tier of a NEW key is a property of what
/// the key controls, not of the request that creates it.
///
/// Previously the maker declared the tier and <c>SetConfigurationGovernance</c> defaulted it
/// to Tier 1, so a single admin could POST a brand-new "lockdown.*" (or credential) key at
/// Tier 1 and have it applied instantly — maker-checker never ran, because there was no
/// existing row to carry a real tier.
/// </summary>
public class ConfigGovernanceFloorTests : IntegrationTestBase
{
    public ConfigGovernanceFloorTests(CustomWebApplicationFactory factory) : base(factory) { }

    private static readonly Guid MakerId = Guid.Parse("D1111111-1111-1111-1111-111111111111");
    private static readonly Guid CheckerId = Guid.Parse("D2222222-2222-2222-2222-222222222222");

    private static TestAuthClaims Maker => new() { UserId = MakerId, Role = "SuperAdmin", Claims = [] };
    private static TestAuthClaims Checker => new() { UserId = CheckerId, Role = "SuperAdmin", Claims = [] };

    private HttpClient ClientFor(TestAuthClaims persona)
    {
        var client = Factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
        var json = System.Text.Json.JsonSerializer.Serialize(persona, JsonOptions);
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue(
                TestAuthHandler.SchemeName,
                Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json)));
        return client;
    }

    private async Task<SystemConfiguration?> ConfigRowAsync(string key)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        return await db.SystemConfigurations.AsNoTracking().FirstOrDefaultAsync(c => c.Key == key);
    }

    /// <summary>
    /// Ensures a secret key holds a known value. The bypass-token key is seeded at startup with
    /// an empty value, so an existing row has to be re-pointed at the test value rather than skipped.
    /// </summary>
    private async Task SeedSecretAsync(string key, string value)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
        var existing = await db.SystemConfigurations.FirstOrDefaultAsync(c => c.Key == key);

        if (existing is null)
        {
            db.SystemConfigurations.Add(new SystemConfiguration(
                key, value, "governance floor test", ConfigTier.Critical, ConfigValueType.String,
                isSecret: true, ConfigCategory.Security));
        }
        else
        {
            existing.Update(value, Guid.Empty, existing.Version, "governance floor test");
        }

        await db.SaveChangesAsync();
    }

    // ── the floor itself ────────────────────────────────────────────────────

    [Theory]
    [InlineData("lockdown.registration", ConfigTier.Sensitive)]
    [InlineData("lockdown.anything-at-all", ConfigTier.Sensitive)]
    [InlineData("kill-switch:new-escrows", ConfigTier.Sensitive)]
    [InlineData("lockdown.bypass_token", ConfigTier.Critical)]      // credential beats kill switch
    [InlineData("payment.paystack_secret", ConfigTier.Critical)]
    [InlineData("email.smtp_password", ConfigTier.Critical)]
    [InlineData("payment.webhook_signing_key", ConfigTier.Critical)]
    [InlineData("fees.escrow_platform_bps", ConfigTier.Standard)]   // ordinary keys are untouched
    [InlineData("payment.active_provider", ConfigTier.Standard)]
    public void MinimumTierForKey_FloorsOnlyEmergencyBrakesAndCredentials(string key, ConfigTier expected)
        => Assert.Equal(expected, ConfigurationService.MinimumTierForKey(key));

    // ── the floor is applied, not just declared ─────────────────────────────

    [Fact]
    public async Task ANewLockdownKeyRequestedAtTier1_IsNotCreatedAndRequiresApproval()
    {
        const string key = "lockdown.tier-floor-test";
        var maker = ClientFor(Maker);

        var response = await maker.PutAsJsonAsync($"/api/v1/admin/config/governance/{key}", new
        {
            value = "true",
            reason = "floor test: self-declared tier 1",
            expectedVersion = 1,
            tier = 1
        });

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var change = await ReadAsAsync<ConfigurationChangeResult>(response);
        Assert.NotNull(change);
        Assert.Equal("pending_approval", change!.Status);
        Assert.Equal(ConfigTier.Sensitive, change.Tier);
        Assert.NotNull(change.ApprovalId);

        // The floor is what makes this pending: nothing was written.
        Assert.Null(await ConfigRowAsync(key));
    }

    // ── the bypass-token comparison ─────────────────────────────────────────

    [Fact]
    public async Task LockdownBypassToken_DoesNotMatchTheMaskedValue()
    {
        // A 4-character secret is masked as exactly "****". Comparing the header against the
        // masked read value made the kill switch FAIL OPEN: anyone sending
        // "X-Lockdown-Override: ****" bypassed an active lockdown.
        const string key = ConfigurationService.LockdownBypassTokenKey;
        await SeedSecretAsync(key, "abcd");

        using var scope = Factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ConfigurationService>();

        Assert.False(await service.IsValidLockdownBypassTokenAsync("****"));
        Assert.False(await service.IsValidLockdownBypassTokenAsync("abcde"));
        Assert.False(await service.IsValidLockdownBypassTokenAsync(null));
        Assert.False(await service.IsValidLockdownBypassTokenAsync(string.Empty));
        Assert.True(await service.IsValidLockdownBypassTokenAsync("abcd"));
    }

    [Fact]
    public async Task LockdownBypassToken_WithNoConfiguredToken_NeverMatches()
    {
        using var scope = Factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<ConfigurationService>();

        Assert.False(await service.IsValidLockdownBypassTokenAsync("****"));
        Assert.False(await service.IsValidLockdownBypassTokenAsync("any-value"));
    }

    [Fact]
    public async Task AnEmptyValue_IsRejectedForOrdinaryKeysButAllowedForTheBypassToken()
    {
        // The bypass token's "off" state IS the empty value (the middleware treats an empty
        // stored token as "no bypass"), so the generic empty-value rule must not apply to it —
        // otherwise the admin UI's "clear bypass token" action can only fail, leaving a stale
        // emergency bypass armed forever.
        using (var scope = Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();
            if (!await db.SystemConfigurations.AnyAsync(c => c.Key == "test.empty.ordinary"))
            {
                db.SystemConfigurations.Add(new SystemConfiguration(
                    "test.empty.ordinary", "x", "empty-value test", ConfigTier.Standard,
                    ConfigValueType.String, false, ConfigCategory.FeatureFlags));
                await db.SaveChangesAsync();
            }
        }

        var maker = ClientFor(Maker);
        var ordinary = await maker.PutAsJsonAsync("/api/v1/admin/config/governance/test.empty.ordinary", new
        {
            value = "",
            reason = "empty value must stay rejected",
            expectedVersion = 1
        });

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, ordinary.StatusCode);
        var (_, error) = await ReadResponse<ConfigurationChangeResult>(ordinary);
        Assert.Contains("cannot be empty", error!.Error, StringComparison.OrdinalIgnoreCase);

        // The bypass token accepts empty — and applying it leaves no usable token behind.
        await SeedSecretAsync(ConfigurationService.LockdownBypassTokenKey, "abcd");
        var request = await maker.PutAsJsonAsync(
            $"/api/v1/admin/config/governance/{ConfigurationService.LockdownBypassTokenKey}",
            new { value = "", reason = "clear the emergency bypass", expectedVersion = 0 });
        Assert.True(request.IsSuccessStatusCode, await request.Content.ReadAsStringAsync());
        var change = await ReadAsAsync<ConfigurationChangeResult>(request);

        var checker = ClientFor(Checker);
        var review = await checker.PostAsJsonAsync(
            $"/api/v1/admin/config/approvals/{change!.ApprovalId}/review", new { reason = "approve" });
        Assert.True(review.IsSuccessStatusCode, await review.Content.ReadAsStringAsync());

        var row = await ConfigRowAsync(ConfigurationService.LockdownBypassTokenKey);
        Assert.NotNull(row);
        Assert.Equal(string.Empty, row!.Value);

        using (var scope = Factory.Services.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<ConfigurationService>();
            Assert.False(await service.IsValidLockdownBypassTokenAsync("abcd"));
            Assert.False(await service.IsValidLockdownBypassTokenAsync("****"));
        }
    }

    // ── credential keys cannot be minted by an approval ─────────────────────

    [Fact]
    public async Task ANewCredentialKey_IsRefusedRatherThanCreatedInPlaintext()
    {
        const string key = "test.webhook_secret";

        var maker = ClientFor(Maker);
        var requestResponse = await maker.PutAsJsonAsync($"/api/v1/admin/config/governance/{key}", new
        {
            value = "super-secret-value",
            reason = "credential key floor test",
            expectedVersion = 1,
            tier = 1
        });
        Assert.True(requestResponse.IsSuccessStatusCode, await requestResponse.Content.ReadAsStringAsync());
        var change = await ReadAsAsync<ConfigurationChangeResult>(requestResponse);
        Assert.NotNull(change);
        Assert.Equal("pending_approval", change!.Status);
        Assert.Equal(ConfigTier.Critical, change.Tier);

        // Even a valid second-admin approval must not create it: secret-ness is not carried on
        // the request, so the key would be created non-secret and read back in plaintext.
        var checker = ClientFor(Checker);
        var reviewResponse = await checker.PostAsJsonAsync(
            $"/api/v1/admin/config/approvals/{change.ApprovalId}/review",
            new { reason = "approve" });

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, reviewResponse.StatusCode);
        var (_, error) = await ReadResponse<ConfigurationChangeResult>(reviewResponse);
        Assert.NotNull(error);
        Assert.Contains("credential", error!.Error, StringComparison.OrdinalIgnoreCase);
        Assert.Null(await ConfigRowAsync(key));
    }
}
