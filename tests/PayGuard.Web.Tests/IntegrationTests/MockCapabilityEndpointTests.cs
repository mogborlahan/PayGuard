using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace PayGuard.Web.Tests.IntegrationTests;

/// <summary>
/// Verifies the mock capability endpoint the web and mobile clients gate their mock UI on
/// (DD-T01). The contract the clients depend on is deliberately narrow:
/// <list type="bullet">
///   <item>it is reachable <b>unauthenticated</b>, so a client shell can gate before login;</item>
///   <item>it never 404s — a 404 would be ambiguous and force clients to guess;</item>
///   <item>it answers <c>false</c> in any non-dev environment unless <c>Mock:Enabled=true</c>,
///         which is the fail-closed default;</item>
///   <item>it is computed from the same predicate <c>[MockOnly]</c> uses, so the advertised
///         flag cannot disagree with what the server actually serves.</item>
/// </list>
/// </summary>
public class MockCapabilityEndpointTests : IntegrationTestBase
{
    // VersionPrefixConvention prepends api/v1/ to the controller's api/[controller] route.
    private const string StatusPath = "/api/v1/mockcapability/status";
    private const string GatedMockPath = "/api/v1/mock/counterparties";

    public MockCapabilityEndpointTests(CustomWebApplicationFactory factory) : base(factory) { }

    private async Task<bool> ReadEnabledAsync(HttpClient client)
    {
        var response = await client.GetAsync(StatusPath);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("enabled").GetBoolean();
    }

    [Fact]
    public async Task Status_IsReachableWithoutAuthentication()
    {
        // No auth header at all: the client shell must be able to gate before login.
        var client = Factory.CreateClient();

        var response = await client.GetAsync(StatusPath);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Status_NeverReturnsNotFound_InANonDevEnvironment()
    {
        var client = Factory.CreateClient();

        // The whole point of keeping this endpoint outside [MockOnly]: a 404 here could mean
        // "route missing" or "mock disabled", and clients cannot tell those apart.
        var response = await client.GetAsync(StatusPath);

        Assert.NotEqual(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Status_IsFalse_WhenMockIsNotEnabled()
    {
        var client = Factory.CreateClient();

        // The factory runs in the "Test" environment, which [MockOnly] treats as non-dev.
        Assert.False(await ReadEnabledAsync(client));
    }

    [Fact]
    public async Task Status_IsTrue_WhenMockIsExplicitlyEnabled()
    {
        using var mockFactory = Factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, cfg) =>
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Mock:Enabled"] = "true"
                })));

        var client = mockFactory.CreateClient();

        Assert.True(await ReadEnabledAsync(client));
    }

    [Fact]
    public async Task Status_AgreesWithTheGate_WhenMockIsEnabled()
    {
        using var mockFactory = Factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, cfg) =>
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Mock:Enabled"] = "true"
                })));

        var client = CreateAuthenticatedClient(mockFactory, BuyerId, "Buyer");

        Assert.True(await ReadEnabledAsync(client));

        // The flag is only useful if it predicts reality: enabled ⇒ the gated route answers.
        var gated = await client.GetAsync(GatedMockPath);
        Assert.Equal(HttpStatusCode.OK, gated.StatusCode);
    }

    [Fact]
    public async Task Status_AgreesWithTheGate_WhenMockIsDisabled()
    {
        var client = CreateAuthenticatedClient(Factory, BuyerId, "Buyer");

        Assert.False(await ReadEnabledAsync(client));

        // And the inverse: disabled ⇒ the gated route is absent, not merely failing.
        var gated = await client.GetAsync(GatedMockPath);
        Assert.Equal(HttpStatusCode.NotFound, gated.StatusCode);
    }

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
            new System.Net.Http.Headers.AuthenticationHeaderValue(TestAuthHandler.SchemeName, base64);

        return client;
    }
}
