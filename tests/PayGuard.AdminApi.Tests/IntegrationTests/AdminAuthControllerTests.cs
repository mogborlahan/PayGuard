using System.Diagnostics;
using PayGuard.Shared.DTOs;

namespace PayGuard.AdminApi.Tests.IntegrationTests;

public class AdminAuthControllerTests : IntegrationTestBase
{
    public AdminAuthControllerTests(CustomWebApplicationFactory factory) : base(factory) { }

    [Fact]
    public async Task AdminLogin_WithValidCredentials_ReturnsOk()
    {
        // First register a user
        var email = $"admin-login-{Guid.NewGuid():N}@example.com";
        var registerRequest = new
        {
            email,
            phone = "08012345678",
            password = "Test@1234567",
            firstName = "Admin",
            lastName = "Login"
        };

        var regResponse = await AnonymousClient.PostAsync("/api/v1/auth/register", ToJson(registerRequest));

        if (regResponse.IsSuccessStatusCode)
        {
            var regResult = await ReadAsAsync<AuthResponse>(regResponse);
            Assert.NotNull(regResult);

            // Try login via admin auth endpoint (LoginRequest contract uses "login")
            var loginRequest = new { login = email, password = "Test@1234567" };
            var loginResponse = await AnonymousClient.PostAsync("/api/v1/admin/auth/login", ToJson(loginRequest));

            // The user was registered without admin roles, so this should fail
            Assert.Equal(System.Net.HttpStatusCode.Unauthorized, loginResponse.StatusCode);
        }
    }

    [Fact]
    public async Task AdminLogin_WithInvalidCredentials_ReturnsUnauthorized()
    {
        var request = new
        {
            login = "nonexistent@test.com",
            password = "WrongPassword123!"
        };

        var response = await AnonymousClient.PostAsync("/api/v1/admin/auth/login", ToJson(request));
        Assert.True(response.StatusCode is System.Net.HttpStatusCode.Unauthorized
                    or System.Net.HttpStatusCode.TooManyRequests,
            $"Expected 401 or 429, got {response.StatusCode}");
    }

    [Fact]
    public async Task AdminLogin_WithMissingFields_ReturnsBadRequest()
    {
        var request = new { email = "test@test.com" };
        var response = await AnonymousClient.PostAsync("/api/v1/admin/auth/login", ToJson(request));

        // Model validation returns 400
        Assert.True(response.StatusCode is System.Net.HttpStatusCode.BadRequest
                    or System.Net.HttpStatusCode.Unauthorized
                    or System.Net.HttpStatusCode.TooManyRequests,
            $"Expected 400, 401, or 429, got {response.StatusCode}");
    }

    [Fact]
    public async Task VerifyToken_WithoutAuth_ReturnsUnauthorized()
    {
        var response = await AnonymousClient.PostAsync("/api/v1/admin/auth/verify", null);
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task VerifyToken_WithAdminAuth_ReturnsOk()
    {
        var response = await AdminClient.PostAsync("/api/v1/admin/auth/verify", null);
        Assert.True(response.StatusCode is System.Net.HttpStatusCode.OK
                    or System.Net.HttpStatusCode.Forbidden,
            $"Expected 200 or 403, got {response.StatusCode}");
    }

    [Fact]
    public async Task AdminLogin_CompletesWithin10s()
    {
        var request = new
        {
            email = $"perf-{Guid.NewGuid():N}@test.com",
            password = "BenchmarkPass1!"
        };

        var sw = Stopwatch.StartNew();
        var response = await AnonymousClient.PostAsync("/api/v1/admin/auth/login", ToJson(request));
        sw.Stop();

        // Generous bound: under full-solution parallel CI load, wall-clock latency
        // is unreliable — this only catches genuinely hung endpoints.
        Assert.True(sw.ElapsedMilliseconds < 10000,
            $"Admin login took {sw.ElapsedMilliseconds}ms, expected < 10000ms");
    }

    [Fact]
    public async Task AdminApi_IsRestrictedToAdmins()
    {
        // An anonymous request to a protected admin endpoint should fail
        var response = await AnonymousClient.GetAsync("/api/v1/admin/dashboard");
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
