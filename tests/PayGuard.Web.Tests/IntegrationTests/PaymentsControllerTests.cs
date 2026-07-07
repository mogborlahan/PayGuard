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
}
