using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Identity.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.AdminApi.Tests.IntegrationTests;

/// <summary>
/// Verifies that MustChangePassword enforcement is LIVE (DB-backed), not just
/// claim-based: a flag set AFTER a token was issued must block that token too.
/// </summary>
public class MustChangePasswordLiveDbTests : IntegrationTestBase
{
    public MustChangePasswordLiveDbTests(CustomWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task AdminEndpoint_WhenFlagSetInDb_BlocksTokenWithoutClaim()
    {
        var userId = await SeedUserAsync(mustChangePassword: true);

        // Token carries NO must_change_password claim (as if issued before the flag was set).
        var client = CreateClientWithUserId(userId);

        var response = await client.GetAsync("/api/v1/admin/dashboard");

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AdminEndpoint_WhenFlagClearedInDb_DoesNotBlock()
    {
        var userId = await SeedUserAsync(mustChangePassword: false);

        var client = CreateClientWithUserId(userId);

        var response = await client.GetAsync("/api/v1/admin/dashboard");

        Assert.NotEqual(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task VerifyToken_SurfacesLiveDbState_WhenTokenHasNoClaim()
    {
        var userId = await SeedUserAsync(mustChangePassword: true);

        var client = CreateClientWithUserId(userId);

        var response = await client.PostAsync("/api/v1/admin/auth/verify", null);

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
        var body = await ReadAsAsync<VerifyResponse>(response);
        Assert.NotNull(body);
        Assert.True(body!.MustChangePassword);
    }

    private async Task<Guid> SeedUserAsync(bool mustChangePassword)
    {
        using var scope = Factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var userId = Guid.NewGuid();
        var email = $"live-{userId:N}@test.com";
        var user = new ApplicationUser
        {
            Id = userId,
            UserName = email,
            Email = email,
            FirstName = "Live",
            LastName = "Db",
            UserType = UserType.Backend,
            MustChangePassword = mustChangePassword,
            EmailVerified = true,
            CreatedAt = DateTime.UtcNow
        };

        var result = await userManager.CreateAsync(user, "Test@1234567");
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));

        // Give the user the Admin role so the dashboard policy authorizes the request.
        var roleResult = await userManager.AddToRoleAsync(user, "Admin");
        Assert.True(roleResult.Succeeded, string.Join("; ", roleResult.Errors.Select(e => e.Description)));

        return userId;
    }

    private HttpClient CreateClientWithUserId(Guid userId)
    {
        var client = Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });

        var claims = new TestAuthClaims
        {
            UserId = userId,
            Role = "Admin",
            Claims = []  // deliberately NO must_change_password claim
        };

        var json = JsonSerializer.Serialize(claims, JsonOptions);
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(TestAuthHandler.SchemeName, base64);

        return client;
    }

    private sealed record VerifyResponse(
        string? Message,
        Guid? AdminId,
        List<string>? Roles,
        bool MustChangePassword);
}
