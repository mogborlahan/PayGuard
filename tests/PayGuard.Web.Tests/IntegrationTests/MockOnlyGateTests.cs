using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace PayGuard.Web.Tests.IntegrationTests;

/// <summary>
/// Verifies the [MockOnly] gate (audit finding #7): mock endpoints return 404 when
/// Mock:Enabled is unset in a non-Development/Staging environment. The test factory
/// runs in "Test", which the gate treats as a non-dev environment — exactly the
/// fail-closed behavior production gets. A factory override with Mock:Enabled=true
/// proves the explicit opt-in path stays reachable.
/// </summary>
public class MockOnlyGateTests : IntegrationTestBase
{
    public MockOnlyGateTests(CustomWebApplicationFactory factory) : base(factory) { }

    private static HttpClient CreateAuthenticatedClient(WebApplicationFactory<Program> factory, Guid userId, string role)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var claims = new TestAuthClaims
        {
            UserId = userId,
            Role = role,
            Claims = []
        };

        var json = JsonSerializer.Serialize(claims, JsonOptions);
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(TestAuthHandler.SchemeName, base64);

        return client;
    }

    [Fact]
    public async Task MockEndpoint_WithoutMockConfig_ReturnsNotFound()
    {
        var client = CreateAuthenticatedClient(Factory, BuyerId, "Buyer");

        var response = await client.GetAsync("/api/v1/mock/counterparties");

        // [Authorize] passes (authenticated) but [MockOnly] 404s without Mock:Enabled.
        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task MockEndpoint_WithMockEnabledTrue_IsReachable()
    {
        using var mockFactory = Factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, cfg) =>
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Mock:Enabled"] = "true"
                })));

        var client = CreateAuthenticatedClient(mockFactory, BuyerId, "Buyer");

        var response = await client.GetAsync("/api/v1/mock/counterparties");

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task MockEnterDtmf_Authenticated_WithoutMockConfig_ReturnsNotFound()
    {
        var client = CreateAuthenticatedClient(Factory, BuyerId, "Buyer");
        var request = new { callSid = "CA-test-sid", dtmfDigits = "1234", isDispatchLeg = true };

        var response = await client.PostAsync(
            "/api/v1/delivery/mock-enter-dtmf", ToJson(request));

        // Complements DeliveryMockDtmfGateTests: anonymous → 401, authenticated → 404
        // (MockOnly gate) when Mock:Enabled is unset in a non-dev environment.
        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
    }
}
