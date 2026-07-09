using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace PayGuard.Web.Tests.IntegrationTests;

public class AdminControllerTests : IntegrationTestBase
{
    public AdminControllerTests(CustomWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task GetDashboard_WithAdmin_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/dashboard");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GetDashboard_WithBuyer_ReturnsForbidden()
    {
        var response = await BuyerClient.GetAsync("/api/v1/admin/dashboard");
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetUsers_WithAdmin_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/users");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GetUsers_WithoutAuth_ReturnsUnauthorized()
    {
        var result = await AnonymousClient.GetAsync("/api/v1/admin/users");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, result.StatusCode);
    }

    [Fact]
    public async Task GetAuditLogs_WithAdmin_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/audit-logs");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GetAuditLogs_FilterByEntityType_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/audit-logs?entityType=Dispute");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GetAuditLogs_FilterByAction_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/audit-logs?action=Escalate");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GetAuditLogs_FilterByAdminId_ReturnsOk()
    {
        var response = await AdminClient.GetAsync($"/api/v1/admin/audit-logs?adminId={AdminId}");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GetAuditLogs_FilterByDateRange_ReturnsOk()
    {
        var fromDate = DateTime.UtcNow.AddHours(-1).ToString("O");
        var toDate = DateTime.UtcNow.AddHours(1).ToString("O");
        var response = await AdminClient.GetAsync($"/api/v1/admin/audit-logs?fromDate={fromDate}&toDate={toDate}");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GetAuditLogs_WithBuyer_ReturnsForbidden()
    {
        var response = await BuyerClient.GetAsync("/api/v1/admin/audit-logs");
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetConfigurations_WithAdmin_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/config");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GetTransactions_WithAdmin_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/transactions");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GetPendingDisputes_WithAdmin_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/disputes/pending");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GetPendingKyc_WithAdmin_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/kyc/pending");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GetPayments_WithAdmin_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/payments");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GetUser_NotFound_Returns404()
    {
        var response = await AdminClient.GetAsync($"/api/v1/admin/users/{Guid.NewGuid()}");
        await AssertNotFound(response);
    }

    [Fact]
    public async Task UpdateUserKycStatus_NotFound_Returns404()
    {
        var request = new { status = "Verified" };
        var response = await AdminClient.PutAsync($"/api/v1/admin/users/{Guid.NewGuid()}/kyc-status", ToJson(request));
        await AssertNotFound(response);
    }

    [Fact]
    public async Task UpdateUserTrustScore_NotFound_Returns404()
    {
        var request = new { trustScore = 50 };
        var response = await AdminClient.PutAsync($"/api/v1/admin/users/{Guid.NewGuid()}/trust-score", ToJson(request));
        await AssertNotFound(response);
    }

    [Fact]
    public async Task AddUserRole_NotFound_Returns404()
    {
        var request = new { role = "Buyer" };
        var response = await AdminClient.PostAsync($"/api/v1/admin/users/{Guid.NewGuid()}/roles", ToJson(request));
        await AssertNotFound(response);
    }

    [Fact]
    public async Task RemoveUserRole_NotFound_Returns404()
    {
        var response = await AdminClient.DeleteAsync($"/api/v1/admin/users/{Guid.NewGuid()}/roles/Buyer");
        await AssertNotFound(response);
    }

    [Fact]
    public async Task RevokeUserTokens_NotFound_Returns404()
    {
        var response = await AdminClient.PostAsync($"/api/v1/admin/users/{Guid.NewGuid()}/revoke-tokens", null);
        await AssertNotFound(response);
    }

    [Fact]
    public async Task DisableUser_NotFound_Returns404()
    {
        var request = new { reason = "Test disable" };
        var response = await AdminClient.PostAsync($"/api/v1/admin/users/{Guid.NewGuid()}/disable", ToJson(request));
        await AssertNotFound(response);
    }

    [Fact]
    public async Task EnableUser_NotFound_Returns404()
    {
        var response = await AdminClient.PostAsync($"/api/v1/admin/users/{Guid.NewGuid()}/enable", null);
        await AssertNotFound(response);
    }

    [Fact]
    public async Task GetTransaction_NotFound_Returns404()
    {
        var response = await AdminClient.GetAsync($"/api/v1/admin/transactions/{Guid.NewGuid()}");
        await AssertNotFound(response);
    }

    [Fact]
    public async Task CancelTransaction_NotFound_Returns400()
    {
        var request = new { reason = "Admin test cancel" };
        var response = await AdminClient.PostAsync($"/api/v1/admin/transactions/{Guid.NewGuid()}/cancel", ToJson(request));
        await AssertBadRequest(response);
    }

    [Fact]
    public async Task RefundTransaction_NotFound_Returns400()
    {
        var request = new { reason = "Admin test refund" };
        var response = await AdminClient.PostAsync($"/api/v1/admin/transactions/{Guid.NewGuid()}/refund", ToJson(request));
        await AssertBadRequest(response);
    }

    [Fact]
    public async Task ReleaseFunds_NotFound_Returns400()
    {
        var request = new { settlementRef = "TEST-REF-001" };
        var response = await AdminClient.PostAsync($"/api/v1/admin/transactions/{Guid.NewGuid()}/release", ToJson(request));
        await AssertBadRequest(response);
    }

    [Fact]
    public async Task GetDispute_NotFound_Returns404()
    {
        var response = await AdminClient.GetAsync($"/api/v1/admin/disputes/{Guid.NewGuid()}");
        await AssertNotFound(response);
    }

    [Fact]
    public async Task EscalateDispute_NotFound_Returns400()
    {
        var request = new { notes = "Test escalate" };
        var response = await AdminClient.PostAsync($"/api/v1/admin/disputes/{Guid.NewGuid()}/escalate", ToJson(request));
        await AssertBadRequest(response);
    }

    [Fact]
    public async Task ResolveDispute_NotFound_Returns400()
    {
        var request = new { resolution = "Refund", adminNotes = "Test" };
        var response = await AdminClient.PostAsync($"/api/v1/admin/disputes/{Guid.NewGuid()}/resolve", ToJson(request));
        await AssertBadRequest(response);
    }

    [Fact]
    public async Task DismissDispute_NotFound_Returns400()
    {
        var request = new { reason = "No evidence", adminNotes = "Test dismiss" };
        var response = await AdminClient.PostAsync($"/api/v1/admin/disputes/{Guid.NewGuid()}/dismiss", ToJson(request));
        await AssertBadRequest(response);
    }

    [Fact]
    public async Task GetPayment_NotFound_Returns404()
    {
        var response = await AdminClient.GetAsync($"/api/v1/admin/payments/{Guid.NewGuid()}");
        await AssertNotFound(response);
    }

    [Fact]
    public async Task FreezeWallet_NotFound_Returns400()
    {
        var request = new { reason = "Admin freeze test" };
        var response = await AdminClient.PostAsync($"/api/v1/admin/wallet/{Guid.NewGuid()}/freeze", ToJson(request));
        await AssertBadRequest(response);
    }

    [Fact]
    public async Task UnfreezeWallet_NotFound_Returns400()
    {
        var request = new { reason = "Admin unfreeze test" };
        var response = await AdminClient.PostAsync($"/api/v1/admin/wallet/{Guid.NewGuid()}/unfreeze", ToJson(request));
        await AssertBadRequest(response);
    }

    [Fact]
    public async Task GetConfiguration_NotFound_Returns404()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/config/nonexistent-key");
        await AssertNotFound(response);
    }

    [Fact]
    public async Task GetTransactions_WithInvalidStatus_Returns400()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/transactions?status=INVALID");
        await AssertBadRequest(response);
    }

    [Fact]
    public async Task GetPayments_WithInvalidStatus_Returns400()
    {
        var response = await AdminClient.GetAsync("/api/v1/admin/payments?status=INVALID");
        await AssertBadRequest(response);
    }

    [Fact]
    public async Task UpdateUserKycStatus_WithInvalidStatus_Returns400()
    {
        var request = new { status = "NotARealStatus" };
        var response = await AdminClient.PutAsync($"/api/v1/admin/users/{Guid.NewGuid()}/kyc-status", ToJson(request));
        await AssertBadRequest(response);
    }

    [Fact]
    public async Task AddUserRole_WithInvalidRole_Returns400()
    {
        var request = new { role = "NotARealRole" };
        var response = await AdminClient.PostAsync($"/api/v1/admin/users/{Guid.NewGuid()}/roles", ToJson(request));
        await AssertBadRequest(response);
    }

    [Fact]
    public async Task RemoveUserRole_WithInvalidRole_Returns400()
    {
        var response = await AdminClient.DeleteAsync($"/api/v1/admin/users/{Guid.NewGuid()}/roles/NotARealRole");
        await AssertBadRequest(response);
    }

    [Fact]
    public async Task AdminEndpoints_WithBuyer_ReturnsForbidden()
    {
        // Verify that admin endpoints reject non-admin users
        var endpoints = new[]
        {
            "/api/v1/admin/users",
            "/api/v1/admin/transactions",
            "/api/v1/admin/disputes/pending",
            "/api/v1/admin/kyc/pending",
            "/api/v1/admin/payments",
            "/api/v1/admin/config",
            "/api/v1/admin/audit-logs"
        };

        foreach (var endpoint in endpoints)
        {
            var response = await BuyerClient.GetAsync(endpoint);
            Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
        }
    }

    [Fact]
    public async Task AdminEndpoints_WithoutAuth_ReturnsUnauthorized()
    {
        var endpoints = new[]
        {
            "/api/v1/admin/users",
            "/api/v1/admin/transactions",
            "/api/v1/admin/disputes/pending",
            "/api/v1/admin/kyc/pending",
            "/api/v1/admin/payments",
            "/api/v1/admin/config",
            "/api/v1/admin/audit-logs"
        };

        foreach (var endpoint in endpoints)
        {
            var response = await AnonymousClient.GetAsync(endpoint);
            Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }
}
