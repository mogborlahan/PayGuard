using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace PayGuard.AdminApi.Tests.IntegrationTests;

/// <summary>
/// Verifies the MustChangePassword enforcement: tokens carrying the
/// must_change_password claim are blocked from admin endpoints (403) but the
/// admin auth controller (verify / change-password) remains reachable.
/// </summary>
public class MustChangePasswordEnforcementTests : IntegrationTestBase
{
    public MustChangePasswordEnforcementTests(CustomWebApplicationFactory factory) : base(factory) { }

    private HttpClient CreateClientWithClaim(string type, string value)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var claims = new TestAuthClaims
        {
            UserId = AdminId,
            Role = "Admin",
            Claims = [new TestAuthClaim { Type = type, Value = value }]
        };

        var json = JsonSerializer.Serialize(claims, JsonOptions);
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(TestAuthHandler.SchemeName, base64);

        return client;
    }

    [Fact]
    public async Task AdminEndpoint_WithMustChangePasswordClaim_ReturnsForbidden()
    {
        var client = CreateClientWithClaim("must_change_password", "1");

        var response = await client.GetAsync("/api/v1/admin/dashboard");

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AdminEndpoint_WithoutMustChangePasswordClaim_IsNotBlocked()
    {
        // AdminClient (base class) carries no must_change_password claim.
        var response = await AdminClient.GetAsync("/api/v1/admin/dashboard");

        // Tolerates endpoint-level 401 (fabricated user may not exist in the
        // in-memory store) but must never be the filter's 403.
        Assert.NotEqual(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task VerifyToken_WithMustChangePasswordClaim_RemainsReachable()
    {
        var client = CreateClientWithClaim("must_change_password", "1");

        var response = await client.PostAsync("/api/v1/admin/auth/verify", null);

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsAsync<VerifyResponse>(response);
        Assert.NotNull(body);
        Assert.True(body!.MustChangePassword);
    }

    [Fact]
    public async Task ChangePassword_WithMustChangePasswordClaim_IsNotBlockedByFilter()
    {
        var client = CreateClientWithClaim("must_change_password", "1");

        var response = await client.PostAsync("/api/v1/admin/auth/change-password",
            ToJson(new { currentPassword = "Test@1234567", newPassword = "NewPass@123456" }));

        // The fabricated test identity does not exist in the store, so the endpoint
        // itself returns 401 — but it must NOT be the filter's 403.
        Assert.NotEqual(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    private sealed record VerifyResponse(
        string? Message,
        Guid? AdminId,
        List<string>? Roles,
        bool MustChangePassword);
}
