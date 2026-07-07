namespace PayGuard.Web.Tests.IntegrationTests;

public class DisputeControllerTests : IntegrationTestBase
{
    public DisputeControllerTests(CustomWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task List_WithAuth_ReturnsOk()
    {
        var response = await BuyerClient.GetAsync("/api/v1/dispute");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task List_WithoutAuth_ReturnsUnauthorized()
    {
        var result = await AnonymousClient.GetAsync("/api/v1/dispute");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, result.StatusCode);
    }

    [Fact]
    public async Task GetById_NotFound_Returns404()
    {
        var response = await BuyerClient.GetAsync($"/api/v1/dispute/{Guid.NewGuid()}");
        await AssertNotFound(response);
    }
}
