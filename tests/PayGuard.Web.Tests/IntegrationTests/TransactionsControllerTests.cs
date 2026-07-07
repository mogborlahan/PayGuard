namespace PayGuard.Web.Tests.IntegrationTests;

public class TransactionsControllerTests : IntegrationTestBase
{
    public TransactionsControllerTests(CustomWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task List_WithAuth_ReturnsOk()
    {
        var response = await BuyerClient.GetAsync("/api/v1/transactions");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task List_WithoutAuth_ReturnsUnauthorized()
    {
        var result = await AnonymousClient.GetAsync("/api/v1/transactions");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, result.StatusCode);
    }

    [Fact]
    public async Task GetById_NotFound_Returns404()
    {
        var response = await BuyerClient.GetAsync($"/api/v1/transactions/{Guid.NewGuid()}");
        await AssertNotFound(response);
    }

    [Fact]
    public async Task Create_WithValidData_ReturnsOk()
    {
        var request = new
        {
            sellerId = SellerId,
            amount = 50000m,
            currency = "NGN",
            description = "Integration test transaction",
            timelineDays = 7
        };

        var response = await BuyerClient.PostAsync("/api/v1/transactions", ToJson(request));
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Create_WithBuyerAsSeller_ReturnsBadRequest()
    {
        var request = new
        {
            sellerId = BuyerId, // Same as buyer — should fail
            amount = 50000m,
            currency = "NGN",
            description = "Invalid transaction",
            timelineDays = 7
        };

        var response = await BuyerClient.PostAsync("/api/v1/transactions", ToJson(request));
        await AssertBadRequest(response, "Buyer and seller must be different");
    }

    [Fact]
    public async Task Create_WithZeroAmount_ReturnsBadRequest()
    {
        var request = new
        {
            sellerId = SellerId,
            amount = 0m,
            currency = "NGN",
            description = "Zero amount",
            timelineDays = 7
        };

        var response = await BuyerClient.PostAsync("/api/v1/transactions", ToJson(request));
        // Amount=0 fails [Range(0.01, ...)] validation before reaching the controller
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Create_WithoutAuth_ReturnsUnauthorized()
    {
        var request = new
        {
            sellerId = SellerId,
            amount = 1000m,
            currency = "NGN",
            description = "No auth",
            timelineDays = 7
        };

        var result = await AnonymousClient.PostAsync("/api/v1/transactions", ToJson(request));
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, result.StatusCode);
    }
}
