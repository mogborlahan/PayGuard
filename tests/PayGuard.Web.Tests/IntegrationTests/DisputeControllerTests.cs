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

    [Fact]
    public async Task OpenDispute_WithValidTransaction_ReturnsOk()
    {
        var transactionId = Guid.NewGuid();
        var payload = new { reason = "Item not as described" };

        // OpenDispute requires step-up auth — the NoOpStepUpService registered by
        // the test factory accepts any token, so provide a dummy one.
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/dispute/{transactionId}");
        request.Headers.Add("X-Step-Up-Token", "test-step-up-token");
        request.Content = ToJson(payload);

        var response = await BuyerClient.SendAsync(request);
        response.EnsureSuccessStatusCode();

        var result = await ReadAsAsync<DisputeResultDto>(response);
        Assert.NotNull(result);
        Assert.Equal("Open", result!.Status);
        Assert.Equal(transactionId, result.TransactionId);
        Assert.Equal(BuyerId, result.OpenedBy);
    }

    [Fact]
    public async Task OpenDispute_WithNullOrEmptyReason_ReturnsBadRequest()
    {
        var transactionId = Guid.NewGuid();
        var payload = new { reason = "" };

        var response = await BuyerClient.PostAsync(
            $"/api/v1/dispute/{transactionId}", ToJson(payload));
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AddEvidence_ToNonexistentDispute_Returns404()
    {
        var fakeId = Guid.NewGuid();
        var payload = new
        {
            fileUrl = "https://example.com/doc.pdf",
            description = "Test evidence"
        };

        var response = await BuyerClient.PostAsync(
            $"/api/v1/dispute/{fakeId}/evidence", ToJson(payload));
        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Admin_DisputeEndpoints_WithBuyer_ReturnsForbidden()
    {
        var fakeDisputeId = Guid.NewGuid();
        var payload = new { resolution = "Test", adminNotes = "Test" };

        // Admin dispute endpoints are at api/v1/dispute/{id}/resolve in the DisputeController
        // (not /api/v1/admin/disputes/... which was moved to PayGuard.AdminApi)
        var resolveResponse = await BuyerClient.PostAsync(
            $"/api/v1/dispute/{fakeDisputeId}/resolve", ToJson(payload));
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, resolveResponse.StatusCode);

        var dismissPayload = new { reason = "Test", adminNotes = "Test" };
        var dismissResponse = await BuyerClient.PostAsync(
            $"/api/v1/dispute/{fakeDisputeId}/dismiss", ToJson(dismissPayload));
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, dismissResponse.StatusCode);
    }

    [Fact]
    public async Task Admin_DisputeEndpoints_WithAnonymous_ReturnsUnauthorized()
    {
        var fakeDisputeId = Guid.NewGuid();
        var payload = new { resolution = "Test", adminNotes = "Test" };

        // Admin dispute endpoints are at api/v1/dispute/{id}/resolve in the DisputeController
        var resolveResponse = await AnonymousClient.PostAsync(
            $"/api/v1/dispute/{fakeDisputeId}/resolve", ToJson(payload));
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, resolveResponse.StatusCode);
    }

    [Fact]
    public async Task GetDisputeByTransaction_WithoutAuth_ReturnsUnauthorized()
    {
        var response = await AnonymousClient.GetAsync(
            $"/api/v1/dispute/transaction/{Guid.NewGuid()}");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetByTransaction_ReturnsForbidden_WhenTransactionDoesNotExist()
    {
        // GetByTransaction checks CanAccessTransactionAsync, which queries the
        // escrow service. Since no real transaction exists with a random GUID,
        // the check returns false and the controller returns Forbid().
        var response = await BuyerClient.GetAsync(
            $"/api/v1/dispute/transaction/{Guid.NewGuid()}");
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetPending_WithAdmin_ReturnsOk()
    {
        var response = await AdminClient.GetAsync("/api/v1/dispute/pending");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GetPending_WithBuyer_ReturnsForbidden()
    {
        var response = await BuyerClient.GetAsync("/api/v1/dispute/pending");
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Resolve_WithBuyer_ReturnsForbidden()
    {
        var response = await BuyerClient.PostAsync(
            $"/api/v1/dispute/{Guid.NewGuid()}/resolve",
            ToJson(new { resolution = "Refund", adminNotes = "Test" }));
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Dismiss_WithBuyer_ReturnsForbidden()
    {
        var response = await BuyerClient.PostAsync(
            $"/api/v1/dispute/{Guid.NewGuid()}/dismiss",
            ToJson(new { reason = "No evidence", adminNotes = "Test" }));
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task OpenDispute_WithoutAuth_ReturnsUnauthorized()
    {
        var response = await AnonymousClient.PostAsync(
            $"/api/v1/dispute/{Guid.NewGuid()}",
            ToJson(new { reason = "Test" }));
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ── DTOs for JSON deserialization ─────────────────────────────────────

    private record DisputeResultDto(
        Guid Id,
        Guid TransactionId,
        string Status,
        string Reason,
        Guid OpenedBy,
        DateTime CreatedAt,
        Guid? ResolvedBy,
        DateTime? ResolvedAt,
        string? Resolution,
        string? AdminNotes,
        IReadOnlyList<DisputeEvidenceResultDto> Evidence);

    private record DisputeEvidenceResultDto(
        Guid Id,
        Guid UploadedBy,
        string FileUrl,
        string? Description,
        DateTime UploadedAt);
}
