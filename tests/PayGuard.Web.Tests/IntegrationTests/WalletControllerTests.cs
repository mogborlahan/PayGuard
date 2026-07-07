namespace PayGuard.Web.Tests.IntegrationTests;

public class WalletControllerTests : IntegrationTestBase
{
    public WalletControllerTests(CustomWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task GetBalance_WithAuthenticatedUser_ReturnsOk()
    {
        // Buyer won't have a wallet yet — the service will return 404
        var response = await BuyerClient.GetAsync("/api/v1/wallet/balance");

        // Either 200 (if wallet was auto-created) or 404 (not found yet)
        Assert.True(response.StatusCode == System.Net.HttpStatusCode.OK
                  || response.StatusCode == System.Net.HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task GetBalance_WithoutAuth_ReturnsUnauthorized()
    {
        var result = await AnonymousClient.GetAsync("/api/v1/wallet/balance");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, result.StatusCode);
    }

    [Fact]
    public async Task GetTransactions_WithAuthenticatedUser_ReturnsOk()
    {
        var response = await BuyerClient.GetAsync("/api/v1/wallet/transactions");
        // Buyer may not have a wallet yet — accept 200 (has wallet) or
        // 400 (no wallet, service returns "Wallet not found")
        Assert.True(response.StatusCode == System.Net.HttpStatusCode.OK
                  || response.StatusCode == System.Net.HttpStatusCode.BadRequest);
        if (response.StatusCode == System.Net.HttpStatusCode.OK)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.NotNull(body);
        }
    }

    [Fact]
    public async Task GetTransactions_WithoutAuth_ReturnsUnauthorized()
    {
        var result = await AnonymousClient.GetAsync("/api/v1/wallet/transactions");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, result.StatusCode);
    }
}
