namespace PayGuard.Web.Tests.IntegrationTests;

/// <summary>
/// Integration tests for the <see cref="PayGuard.Web.Middleware.ApiVersioningMiddleware"/>.
/// Verifies X-API-Version, Deprecation, and Sunset headers are set correctly.
/// </summary>
public class ApiVersioningMiddlewareTests : IntegrationTestBase
{
    public ApiVersioningMiddlewareTests(CustomWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task ApiRequest_Includes_XApiVersionHeader()
    {
        // Arrange & Act
        var response = await AdminClient.GetAsync("/api/v1/admin/dashboard");

        // Assert
        Assert.True(response.Headers.TryGetValues("X-API-Version", out var values));
        Assert.Contains("1", values);
    }

    [Fact]
    public async Task ApiRequest_DoesNotInclude_DeprecationHeader_ForCurrentVersion()
    {
        // Arrange & Act
        var response = await AdminClient.GetAsync("/api/v1/admin/dashboard");

        // Assert
        Assert.False(response.Headers.Contains("Deprecation"));
    }

    [Fact]
    public async Task HealthEndpoint_Includes_XApiVersionHeader()
    {
        // Health endpoint is mapped at /api/health/ready, so it goes through
        // the API middleware and gets the X-API-Version header.
        // Arrange & Act
        var response = await AnonymousClient.GetAsync("/api/health/ready");

        // Assert
        Assert.True(response.Headers.TryGetValues("X-API-Version", out var values));
        Assert.Contains("1", values);
    }

    [Fact]
    public async Task NonApiRoute_DoesNotInclude_XApiVersionHeader()
    {
        // Arrange & Act
        var response = await AnonymousClient.GetAsync("/swagger/v1/swagger.json");

        // Assert
        // Non-API routes like Swagger should not get version headers
        Assert.False(response.Headers.Contains("X-API-Version"));
    }

    [Fact]
    public async Task ApiRequest_DoesNotThrow_ForNormalResponse()
    {
        // Ensures the middleware doesn't interfere with normal API responses.
        // Uses a valid customer endpoint (admin endpoints were moved to PayGuard.AdminApi).
        var response = await BuyerClient.GetAsync("/api/v1/dispute");
        response.EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task AuthenticationRequest_Includes_XApiVersionHeader()
    {
        // Auth endpoints also go through the API middleware
        var response = await AnonymousClient.PostAsync(
            "/api/v1/auth/login",
            new StringContent("{\"email\":\"test@example.com\",\"password\":\"test\"}",
                System.Text.Encoding.UTF8,
                "application/json"));

        var hasVersionHeader = response.Headers.TryGetValues("X-API-Version", out _);

        // The request will return 400 (validation) or 401 (auth fail), but
        // the version header should still be set by the middleware
        Assert.True(hasVersionHeader);
    }
}
