namespace PayGuard.Web.Tests.IntegrationTests;

public class PaymentsControllerTests : IntegrationTestBase
{
    public PaymentsControllerTests(CustomWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task GetByTransaction_NotFound_Returns404()
    {
        var response = await BuyerClient.GetAsync($"/api/v1/payments/{Guid.NewGuid()}");
        await AssertNotFound(response);
    }

    [Fact]
    public async Task GetByTransaction_WithoutAuth_ReturnsUnauthorized()
    {
        var result = await AnonymousClient.GetAsync($"/api/v1/payments/{Guid.NewGuid()}");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, result.StatusCode);
    }

    [Fact]
    public async Task GetReceipt_NotFound_Returns404()
    {
        var response = await BuyerClient.GetAsync($"/api/v1/payments/{Guid.NewGuid()}/receipt");
        await AssertNotFound(response);
    }

    [Fact]
    public async Task GetVirtualAccount_WithoutAssignment_Returns404()
    {
        var response = await BuyerClient.GetAsync("/api/v1/payments/virtual-account");
        await AssertNotFound(response);
    }

    [Fact]
    public async Task AssignVirtualAccount_WithoutScope_ReturnsForbidden()
    {
        // Buyer lacks the 'virtual-account:assign' scope
        var request = new { email = "test@example.com", firstName = "Test", lastName = "User", phone = "+2348000000000" };
        var response = await BuyerClient.PostAsync("/api/v1/payments/virtual-account/assign", ToJson(request));
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetVirtualAccount_WithoutAuth_ReturnsUnauthorized()
    {
        var response = await AnonymousClient.GetAsync("/api/v1/payments/virtual-account");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Initialize_WithoutAuth_ReturnsUnauthorized()
    {
        var response = await AnonymousClient.PostAsync("/api/v1/payments/initialize", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Verify_WithoutAuth_ReturnsUnauthorized()
    {
        var response = await AnonymousClient.PostAsync("/api/v1/payments/verify", new StringContent("{}", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task DeactivateVirtualAccount_WithoutScope_ReturnsForbidden()
    {
        // Buyer lacks the 'virtual-account:manage' scope
        var response = await BuyerClient.PostAsync("/api/v1/payments/virtual-account/deactivate", null);
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }
}
