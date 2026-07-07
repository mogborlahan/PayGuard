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
}
