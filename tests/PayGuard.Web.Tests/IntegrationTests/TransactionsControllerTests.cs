namespace PayGuard.Web.Tests.IntegrationTests;

public class TransactionsControllerTests : IntegrationTestBase
{
    public TransactionsControllerTests(CustomWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task List_WithAuth_ReturnsOk()
    {
        var response = await BuyerClient.GetAsync("/api/v1/escrow");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task List_WithoutAuth_ReturnsUnauthorized()
    {
        var result = await AnonymousClient.GetAsync("/api/v1/escrow");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, result.StatusCode);
    }

    [Fact]
    public async Task GetById_NotFound_Returns404()
    {
        var response = await BuyerClient.GetAsync($"/api/v1/escrow/{Guid.NewGuid()}");
        await AssertNotFound(response);
    }

    [Fact]
    public async Task Create_WithValidData_ReturnsOk()
    {
        // Seed buyer + seller with verified KYC and Escrow IDs so escrow creation
        // passes the KYC gate AND the account-activation (EscrowId) gate in
        // EscrowService.CreateTransactionAsync.
        await EnsureUserAsync(BuyerId, "buyer@payguard.test", "Buyer", "User",
            Shared.Enums.KYCStatus.Verified, escrowId: TestBuyerEscrowId);
        await EnsureUserAsync(SellerId, "seller@payguard.test", "Seller", "User",
            Shared.Enums.KYCStatus.Verified, escrowId: TestSellerEscrowId);

        // Escrow creation is seller-only: the seller (caller) becomes BuyerId in the
        // transaction record, and the request specifies the counterparty seller.
        var request = new
        {
            sellerId = BuyerId,
            amount = 50000m,
            currency = "NGN",
            description = "Integration test transaction",
            timelineDays = 7
        };

        var response = await SellerClient.PostAsync("/api/v1/escrow", ToJson(request));
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Create_WithSelfAsSeller_ReturnsBadRequest()
    {
        // Seed both parties (as the sibling Create_WithValidData test does) so the
        // request deterministically reaches the service's BuyerId != SellerId guard
        // instead of tripping an unseeded-user exception under parallel load.
        await EnsureUserAsync(BuyerId, "buyer@payguard.test", "Buyer", "User",
            Shared.Enums.KYCStatus.Verified, escrowId: TestBuyerEscrowId);
        await EnsureUserAsync(SellerId, "seller@payguard.test", "Seller", "User",
            Shared.Enums.KYCStatus.Verified, escrowId: TestSellerEscrowId);

        var request = new
        {
            sellerId = SellerId, // Same as caller — should fail
            amount = 50000m,
            currency = "NGN",
            description = "Invalid transaction",
            timelineDays = 7
        };

        var response = await SellerClient.PostAsync("/api/v1/escrow", ToJson(request));
        await AssertBadRequest(response, "Buyer and seller must be different");
    }

    [Fact]
    public async Task Create_WithBuyerView_ReturnsForbidden()
    {
        var request = new
        {
            sellerId = SellerId,
            amount = 50000m,
            currency = "NGN",
            description = "Buyer cannot create escrows",
            timelineDays = 7
        };

        // Buyers accept payment links — escrow creation is restricted to sellers.
        var response = await BuyerClient.PostAsync("/api/v1/escrow", ToJson(request));
        await AssertForbidden(response);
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

        var response = await BuyerClient.PostAsync("/api/v1/escrow", ToJson(request));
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

        var result = await AnonymousClient.PostAsync("/api/v1/escrow", ToJson(request));
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, result.StatusCode);
    }
}
