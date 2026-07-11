using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Extensions;
using PayGuard.Web.DTOs;

namespace PayGuard.Web.Tests.IntegrationTests;

/// <summary>
/// Base class for WebApplicationFactory-based integration tests.
/// Provides authenticated HttpClients for Admin, Buyer, Seller, and Anonymous roles,
/// plus JSON helpers and seed-data utilities.
/// </summary>
public abstract class IntegrationTestBase : IClassFixture<CustomWebApplicationFactory>, IDisposable
{
    protected readonly CustomWebApplicationFactory Factory;
    protected readonly HttpClient AdminClient;
    protected readonly HttpClient BuyerClient;
    protected readonly HttpClient SellerClient;
    protected readonly HttpClient AnonymousClient;

    protected static readonly Guid AdminId = Guid.Parse("A1111111-1111-1111-1111-111111111111");
    protected static readonly Guid BuyerId = Guid.Parse("B2222222-2222-2222-2222-222222222222");
    protected static readonly Guid SellerId = Guid.Parse("C3333333-3333-3333-3333-333333333333");

    protected static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    protected IntegrationTestBase(CustomWebApplicationFactory factory)
    {
        Factory = factory;
        AdminClient = CreateAuthenticatedClient(AdminId, "Admin", new[]
        {
            "escrow:release", "escrow:cancel", "escrow:dispute", "escrow:auto-release",
            "wallet:transfer", "wallet:withdraw", "wallet:credit",
            "virtual-account:assign", "virtual-account:manage",
            "notifications:read"
        });
        BuyerClient = CreateAuthenticatedClient(BuyerId, "Buyer", new[]
        {
            "wallet:transfer", "escrow:dispute", "notifications:read"
        });
        SellerClient = CreateAuthenticatedClient(SellerId, "Seller", new[]
        {
            "escrow:release", "notifications:read"
        });
        AnonymousClient = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
    }

    private HttpClient CreateAuthenticatedClient(Guid userId, string role, string[] scopes)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var claims = new TestAuthClaims
        {
            UserId = userId,
            Role = role,
            Claims = scopes.Select(s => new TestAuthClaim { Type = "scope", Value = s }).ToList()
        };

        var json = JsonSerializer.Serialize(claims, JsonOptions);
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(TestAuthHandler.SchemeName, base64);

        return client;
    }

    // ── JSON Helpers ─────────────────────────────────────────────────────

    protected static StringContent ToJson(object value) =>
        new(JsonSerializer.Serialize(value, JsonOptions), Encoding.UTF8, "application/json");

    protected static async Task<T?> ReadAsAsync<T>(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(body, JsonOptions);
    }

    protected static async Task<ErrorResponse?> ReadErrorAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        if (string.IsNullOrEmpty(body)) return null;
        return JsonSerializer.Deserialize<ErrorResponse>(body, JsonOptions);
    }

    // ── Assertion Helpers ────────────────────────────────────────────────

    protected static async Task AssertOk<T>(HttpResponseMessage response, Action<T>? assertions = null)
    {
        response.EnsureSuccessStatusCode();
        var body = await ReadAsAsync<T>(response);
        Assert.NotNull(body);
        assertions?.Invoke(body!);
    }

    protected static async Task AssertBadRequest(HttpResponseMessage response, string? expectedError = null)
    {
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, response.StatusCode);
        var error = await ReadErrorAsync(response);
        if (expectedError is not null && error is not null)
            Assert.Contains(expectedError, error.Error);
    }

    protected static async Task AssertUnauthorized(HttpResponseMessage response)
    {
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    protected static async Task AssertForbidden(HttpResponseMessage response)
    {
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    protected static async Task AssertNotFound(HttpResponseMessage response, string? expectedError = null)
    {
        Assert.Equal(System.Net.HttpStatusCode.NotFound, response.StatusCode);
        var error = await ReadErrorAsync(response);
        if (expectedError is not null && error is not null)
            Assert.Contains(expectedError, error.Error);
    }

    public virtual void Dispose()
    {
        AdminClient.Dispose();
        BuyerClient.Dispose();
        SellerClient.Dispose();
        AnonymousClient.Dispose();
    }
}
