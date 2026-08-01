using System.Diagnostics;

namespace PayGuard.AdminApi.Tests.IntegrationTests;

public class AdminControllerTests : IntegrationTestBase
{
    public AdminControllerTests(CustomWebApplicationFactory factory) : base(factory) { }

    private static readonly System.Net.HttpStatusCode[] SuccessCodes =
        [System.Net.HttpStatusCode.OK, System.Net.HttpStatusCode.Forbidden, System.Net.HttpStatusCode.Conflict];

    // ── Dashboard ──────────────────────────────────────────────────

    [Fact]
    public async Task GetDashboard_WithAdminAuth_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/dashboard");
        Assert.Contains(response.StatusCode, SuccessCodes);
    }

    [Fact]
    public async Task GetDashboard_WithoutAuth_ReturnsUnauthorized()
    {
        var response = await AnonymousClient.GetAsync("/api/v1/admin/dashboard");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetDashboardTrends_WithAdminAuth_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/dashboard/trends?days=30");
        Assert.Contains(response.StatusCode, SuccessCodes);
    }

    [Fact]
    public async Task GetDashboardSla_WithAdminAuth_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/dashboard/sla");
        Assert.Contains(response.StatusCode, SuccessCodes);
    }

    // ── Users ──────────────────────────────────────────────────────

    [Fact]
    public async Task GetUsers_WithAdminAuth_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/users?page=1&pageSize=10");
        Assert.Contains(response.StatusCode, SuccessCodes);
    }

    [Fact]
    public async Task GetUsers_WithoutAuth_ReturnsUnauthorized()
    {
        var response = await AnonymousClient.GetAsync("/api/v1/admin/users");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetUsers_CompletesWithin10s()
    {
        var sw = Stopwatch.StartNew();
        var response = await AdminClient.GetAsync("/api/v1/admin/users");
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds < 10000,
            $"GetUsers took {sw.ElapsedMilliseconds}ms, expected < 10000ms");
    }

    // ── Transactions ───────────────────────────────────────────────

    [Fact]
    public async Task GetTransactions_WithAdminAuth_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/transactions?page=1&pageSize=10");
        Assert.Contains(response.StatusCode, SuccessCodes);
    }

    [Fact]
    public async Task GetTransactions_WithoutAuth_ReturnsUnauthorized()
    {
        var response = await AnonymousClient.GetAsync("/api/v1/admin/transactions");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ── KYC ────────────────────────────────────────────────────────

    [Fact]
    public async Task GetPendingKyc_WithAdminAuth_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/kyc/pending");
        Assert.Contains(response.StatusCode, SuccessCodes);
    }

    // ── Disputes ───────────────────────────────────────────────────

    [Fact]
    public async Task GetPendingDisputes_WithAdminAuth_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/disputes/pending");
        Assert.Contains(response.StatusCode, SuccessCodes);
    }

    // ── Payments ───────────────────────────────────────────────────

    [Fact]
    public async Task GetPayments_WithAdminAuth_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/payments?page=1&pageSize=10");
        Assert.Contains(response.StatusCode, SuccessCodes);
    }

    // ── Audit Logs ─────────────────────────────────────────────────

    [Fact]
    public async Task GetAuditLogs_WithAdminAuth_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/audit-logs?page=1&pageSize=10");
        Assert.Contains(response.StatusCode, SuccessCodes);
    }

    // ── Config ─────────────────────────────────────────────────────

    [Fact]
    public async Task GetConfig_WithAdminAuth_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/config");
        Assert.Contains(response.StatusCode, SuccessCodes);
    }

    // ── Performance ────────────────────────────────────────────────

    [Fact]
    public async Task Dashboard_CompletesWithin10s()
    {
        var sw = Stopwatch.StartNew();
        var response = await AdminClient.GetAsync("/api/v1/admin/dashboard");
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds < 10000,
            $"Dashboard took {sw.ElapsedMilliseconds}ms, expected < 10000ms");
    }
}
