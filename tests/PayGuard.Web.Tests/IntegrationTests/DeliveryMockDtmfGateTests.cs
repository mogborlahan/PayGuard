namespace PayGuard.Web.Tests.IntegrationTests;

/// <summary>
/// Verifies the mock DTMF entry endpoint no longer accepts anonymous calls
/// (audit finding #5 — it was [AllowAnonymous]; it now requires a customer JWT
/// and is gated behind [MockOnly] + a strict rate limiter).
/// </summary>
public class DeliveryMockDtmfGateTests : IntegrationTestBase
{
    public DeliveryMockDtmfGateTests(CustomWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task MockEnterDtmf_WithoutAuth_ReturnsUnauthorized()
    {
        var request = new { callSid = "CA-test-sid", dtmfDigits = "1234", isDispatchLeg = true };

        var response = await AnonymousClient.PostAsync(
            "/api/v1/delivery/mock-enter-dtmf", ToJson(request));

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
