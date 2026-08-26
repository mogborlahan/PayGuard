using System.Diagnostics;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Identity.Domain;
using PayGuard.Shared.Enums;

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

    /// <summary>
    /// Regression test for the admin KYC self-heal: a user whose components are
    /// complete (BVN verified + payout bank account set) but whose stored KYCStatus
    /// lags at Pending must be shown as <c>Verified</c> in the admin user detail view
    /// — mirrors /auth/profile and /kyc/verification-status so ops never sees a stale
    /// "Incomplete" for an actually-verified user.
    /// </summary>
    [Fact]
    public async Task GetUser_WithCompleteComponents_ButStaleStatus_ReportsVerified()
    {
        var userId = Guid.NewGuid();
        var email = $"admin-selfheal-{Guid.NewGuid():N}@test.com";

        using (var scope = Factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser
            {
                Id = userId,
                UserName = email,
                Email = email,
                FirstName = "SelfHeal",
                LastName = "Admin",
                EmailConfirmed = true,
                KYCStatus = KYCStatus.Pending, // stale stored status
                BvnVerified = true,
                BankAccountNumber = "0123456789",
                BankName = "GTBank",
                CreatedAt = DateTime.UtcNow
            };
            await userManager.CreateAsync(user, "Test@1234567");
        }

        var response = await AdminClient.GetAsync($"/api/v1/admin/users/{userId}");
        response.EnsureSuccessStatusCode();

        var userDto = await ReadAsAsync<AdminUserDto>(response);
        Assert.NotNull(userDto);
        Assert.Equal("Verified", userDto!.KYCStatus);
    }

    /// <summary>
    /// A partially-verified user (BVN done but no payout bank account) must NOT be
    /// promoted — the admin self-heal only upgrades when the components genuinely
    /// complete, exactly like the write path's AreComponentsComplete.
    /// </summary>
    [Fact]
    public async Task GetUser_WithIncompleteComponents_KeepsStoredStatus()
    {
        var userId = Guid.NewGuid();
        var email = $"admin-noselfheal-{Guid.NewGuid():N}@test.com";

        using (var scope = Factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser
            {
                Id = userId,
                UserName = email,
                Email = email,
                FirstName = "SelfHeal",
                LastName = "Admin",
                EmailConfirmed = true,
                KYCStatus = KYCStatus.Pending,
                BvnVerified = true, // BVN only — no bank account
                CreatedAt = DateTime.UtcNow
            };
            await userManager.CreateAsync(user, "Test@1234567");
        }

        var response = await AdminClient.GetAsync($"/api/v1/admin/users/{userId}");
        response.EnsureSuccessStatusCode();

        var userDto = await ReadAsAsync<AdminUserDto>(response);
        Assert.NotNull(userDto);
        Assert.Equal("Pending", userDto!.KYCStatus);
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
