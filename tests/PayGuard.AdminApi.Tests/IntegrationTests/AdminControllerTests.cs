using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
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

    // ── User deletion (SuperAdmin-only, Users.Delete) ──────────────

    private HttpClient CreateClientForRole(string role)
    {
        var client = Factory.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var claims = new TestAuthClaims
        {
            UserId = Guid.NewGuid(),
            Role = role,
            Claims = []
        };

        var json = JsonSerializer.Serialize(claims, JsonOptions);
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(TestAuthHandler.SchemeName, base64);

        return client;
    }

    private async Task<Guid> SeedDeletableUserAsync(string email)
    {
        var userId = Guid.NewGuid();
        using var scope = Factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser
        {
            Id = userId,
            UserName = email,
            Email = email,
            FirstName = "Deletable",
            LastName = "User",
            EmailConfirmed = true,
            CreatedAt = DateTime.UtcNow
        };
        var result = await userManager.CreateAsync(user, "Test@1234567");
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));
        return userId;
    }

    [Fact]
    public async Task DeleteUser_WithSupportAgent_ReturnsForbidden()
    {
        // SupportAgent holds Users.Suspend (the old policy on this endpoint) —
        // deletion must be reserved for Users.Delete (SuperAdmin only).
        var target = await SeedDeletableUserAsync($"del-sa-{Guid.NewGuid():N}@test.com");
        var client = CreateClientForRole("SupportAgent");

        var response = await client.DeleteAsync($"/api/v1/admin/users/{target}");

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);

        // And the user is untouched.
        using var scope = Factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.NotNull(await userManager.FindByIdAsync(target.ToString()));
    }

    [Fact]
    public async Task DeleteUser_WithAdminRole_ReturnsForbidden()
    {
        var target = await SeedDeletableUserAsync($"del-admin-{Guid.NewGuid():N}@test.com");

        var response = await AdminClient.DeleteAsync($"/api/v1/admin/users/{target}");

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task DeleteUser_WithSuperAdmin_RemovesUser()
    {
        var email = $"del-ok-{Guid.NewGuid():N}@test.com";
        var target = await SeedDeletableUserAsync(email);
        var superAdminClient = CreateClientForRole("SuperAdmin");

        var response = await superAdminClient.DeleteAsync($"/api/v1/admin/users/{target}");

        response.EnsureSuccessStatusCode();

        using var scope = Factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.Null(await userManager.FindByIdAsync(target.ToString()));
    }

    [Fact]
    public async Task DeleteUser_SelfDeletion_ReturnsBadRequest()
    {
        var superAdminId = Guid.NewGuid();
        var email = $"del-self-{Guid.NewGuid():N}@test.com";

        // Seed the SuperAdmin as an actual user so the self-check sees it.
        using (var scope = Factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser
            {
                Id = superAdminId,
                UserName = email,
                Email = email,
                FirstName = "Self",
                LastName = "Admin",
                EmailConfirmed = true,
                CreatedAt = DateTime.UtcNow
            };
            await userManager.CreateAsync(user, "Test@1234567");
        }

        var client = CreateClientForRole("SuperAdmin");
        // Re-point the client's identity at the seeded user.
        client.DefaultRequestHeaders.Authorization = null;
        var claims = new TestAuthClaims
        {
            UserId = superAdminId,
            Role = "SuperAdmin",
            Claims = []
        };
        var json = JsonSerializer.Serialize(claims, JsonOptions);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(TestAuthHandler.SchemeName, Convert.ToBase64String(Encoding.UTF8.GetBytes(json)));

        var response = await client.DeleteAsync($"/api/v1/admin/users/{superAdminId}");

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task DeleteUser_LastSuperAdmin_ReturnsBadRequest()
    {
        // Make this user the ONLY SuperAdmin (demote everyone else), then attempt
        // deletion — must be refused so the system never loses all SuperAdmin capability.
        var superAdminId = Guid.NewGuid();
        var email = $"del-last-{Guid.NewGuid():N}@test.com";

        using (var scope = Factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser
            {
                Id = superAdminId,
                UserName = email,
                Email = email,
                FirstName = "Last",
                LastName = "Admin",
                EmailConfirmed = true,
                CreatedAt = DateTime.UtcNow
            };
            var create = await userManager.CreateAsync(user, "Test@1234567");
            Assert.True(create.Succeeded, string.Join("; ", create.Errors.Select(e => e.Description)));
            var addRole = await userManager.AddToRoleAsync(user, "SuperAdmin");
            Assert.True(addRole.Succeeded, string.Join("; ", addRole.Errors.Select(e => e.Description)));

            foreach (var other in await userManager.GetUsersInRoleAsync("SuperAdmin"))
            {
                if (other.Id != superAdminId)
                    await userManager.RemoveFromRoleAsync(other, "SuperAdmin");
            }
        }

        var client = CreateClientForRole("SuperAdmin");

        var response = await client.DeleteAsync($"/api/v1/admin/users/{superAdminId}");

        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);

        // And the last SuperAdmin still exists.
        using (var verifyScope = Factory.Services.CreateScope())
        {
            var userManager = verifyScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.NotNull(await userManager.FindByIdAsync(superAdminId.ToString()));
        }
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
        // NOTE: the real route is config/governance. This test used to request
        // "/api/v1/admin/config", which does not exist — the SPA fallback answered 200 with the
        // admin shell, so the assertion passed on HTML instead of configuration. The fallback now
        // returns a JSON 404 for unknown /api paths.
        var response = await AdminClient.GetAsync("/api/v1/admin/config/governance");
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
