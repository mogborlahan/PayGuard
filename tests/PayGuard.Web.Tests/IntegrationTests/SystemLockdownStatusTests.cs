using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;

namespace PayGuard.Web.Tests.IntegrationTests;

/// <summary>
/// Contract tests for <c>GET /api/v1/system/lockdown</c> — the authoritative lockdown state
/// client apps poll. It must be public (the app has no admin session), must reflect exactly
/// what the lockdown middleware enforces, and must never expose the bypass token.
/// </summary>
public class SystemLockdownStatusTests : IntegrationTestBase
{
    private const string Registration = "lockdown.registration";
    private const string Transactions = "lockdown.transactions";
    private const string Releases = "lockdown.releases";
    private const string Disputes = "lockdown.disputes";
    private const string Global = "lockdown.global";
    private const string BypassToken = "lockdown.bypass_token";

    public SystemLockdownStatusTests(CustomWebApplicationFactory factory) : base(factory) { }

    /// <summary>Writes configuration rows directly — enforcement reads the same table.</summary>
    private async Task SetConfigsAsync(params (string Key, string Value)[] entries)
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AdminDbContext>();

        foreach (var (key, value) in entries)
        {
            var existing = await db.SystemConfigurations.FirstOrDefaultAsync(c => c.Key == key);
            if (existing is null)
            {
                db.SystemConfigurations.Add(new SystemConfiguration(
                    key, value, "lockdown status test", ConfigTier.Sensitive,
                    ConfigValueType.Bool, key == BypassToken, ConfigCategory.FeatureFlags));
            }
            else
            {
                existing.Update(value, Guid.Empty, existing.Version);
            }
        }

        await db.SaveChangesAsync();
    }

    /// <summary>Every enforced aspect explicitly off, so tests do not depend on execution order.</summary>
    private Task AllAspectsOffAsync() =>
        SetConfigsAsync(
            (Registration, "false"), (Transactions, "false"),
            (Releases, "false"), (Disputes, "false"), (Global, "false"));

    private async Task<JsonElement> GetStatusAsync()
    {
        var response = await AnonymousClient.GetAsync("/api/v1/system/lockdown");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    [Fact]
    public async Task GetLockdownStatus_IsPublicAndReportsNoLockdown()
    {
        await AllAspectsOffAsync();

        var root = await GetStatusAsync();

        Assert.False(root.GetProperty("active").GetBoolean());
        Assert.False(root.GetProperty("global").GetBoolean());
        Assert.Empty(root.GetProperty("aspects").EnumerateArray());
    }

    [Fact]
    public async Task GetLockdownStatus_ReportsTheAspectsThatAreLocked()
    {
        await AllAspectsOffAsync();
        await SetConfigsAsync((Registration, "true"), (Releases, "true"));

        var root = await GetStatusAsync();

        var aspects = root.GetProperty("aspects").EnumerateArray().Select(a => a.GetString()).ToList();
        Assert.True(root.GetProperty("active").GetBoolean());
        Assert.Contains("registration", aspects);
        Assert.Contains("releases", aspects);
        Assert.DoesNotContain("transactions", aspects);
        Assert.False(root.GetProperty("global").GetBoolean());
    }

    [Fact]
    public async Task GetLockdownStatus_ReportsGlobalLockdown()
    {
        await AllAspectsOffAsync();
        await SetConfigsAsync((Global, "true"));

        var root = await GetStatusAsync();

        Assert.True(root.GetProperty("global").GetBoolean());
        Assert.True(root.GetProperty("active").GetBoolean());
    }

    [Fact]
    public async Task GetLockdownStatus_IgnoresKeysTheMiddlewareCannotEnforce()
    {
        await AllAspectsOffAsync();
        // Not an enforceable aspect: reporting it would show a banner for a lockdown
        // that blocks nothing.
        await SetConfigsAsync(("lockdown.something_else", "true"));

        var root = await GetStatusAsync();

        Assert.False(root.GetProperty("active").GetBoolean());
        Assert.Empty(root.GetProperty("aspects").EnumerateArray());
    }

    [Fact]
    public async Task GetLockdownStatus_NeverExposesTheBypassToken()
    {
        await AllAspectsOffAsync();
        await SetConfigsAsync((BypassToken, "super-secret-bypass"));

        var response = await AnonymousClient.GetAsync("/api/v1/system/lockdown");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain("super-secret-bypass", body);
        Assert.DoesNotContain(BypassToken, body);
    }
}
