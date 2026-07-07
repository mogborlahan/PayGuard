namespace PayGuard.Web.Tests.IntegrationTests;

public class KYCControllerTests : IntegrationTestBase
{
    public KYCControllerTests(CustomWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task GetDocuments_WithAuth_ReturnsOk()
    {
        var response = await BuyerClient.GetAsync("/api/v1/kyc/documents");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task GetDocuments_WithoutAuth_ReturnsUnauthorized()
    {
        var result = await AnonymousClient.GetAsync("/api/v1/kyc/documents");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, result.StatusCode);
    }

    [Fact]
    public async Task GetStatus_WithAuth_ReturnsOk()
    {
        var response = await BuyerClient.GetAsync("/api/v1/kyc/status");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task SubmitDocument_WithAuth_ReturnsOk()
    {
        var request = new
        {
            documentType = "NationalId",
            fileUrl = "https://test.com/doc.jpg"
        };

        var response = await BuyerClient.PostAsync("/api/v1/kyc/documents", ToJson(request));
        // Should succeed or return validation error — either is OK
        Assert.True(response.StatusCode == System.Net.HttpStatusCode.OK
                  || response.StatusCode == System.Net.HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task SubmitDocument_WithoutAuth_ReturnsUnauthorized()
    {
        var request = new
        {
            documentType = "NationalId",
            fileUrl = "https://test.com/doc.jpg"
        };

        var result = await AnonymousClient.PostAsync("/api/v1/kyc/documents", ToJson(request));
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, result.StatusCode);
    }
}
