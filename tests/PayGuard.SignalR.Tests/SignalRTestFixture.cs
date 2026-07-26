// Deprecation suppressions:
// ASPDEPR004/ASPDEPR008: WebHostBuilder/TestServer constructors are deprecated in .NET 10
// but remain functional. These will be migrated to WebApplicationFactory in a future update.
#pragma warning disable ASPDEPR004, ASPDEPR008

using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayGuard.AdminApi.Hubs;
using PayGuard.Web.Hubs;

namespace PayGuard.SignalR.Tests;

/// <summary>
/// Test fixture that hosts SignalR hubs from both PayGuard.Web (TransactionHub, NotificationHub)
/// and PayGuard.AdminApi (AdminHub) on separate in-memory TestServers.
/// </summary>
public class SignalRTestFixture : IAsyncLifetime
{
    private TestServer _webServer = null!;
    private TestServer _adminServer = null!;

    public IHubContext<TransactionHub> TransactionHubContext { get; private set; } = null!;
    public IHubContext<NotificationHub> NotificationHubContext { get; private set; } = null!;
    public IHubContext<AdminHub> AdminHubContext { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        // ── Web Server (TransactionHub + NotificationHub) ──────────
        var webBuilder = new WebHostBuilder()
            .ConfigureServices(services =>
            {
                services.AddAuthentication(TestAuthHandler.SchemeName)
                    .AddScheme<TestAuthHandlerOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
                services.AddAuthorization();
                services.AddSignalR();
                services.AddCors(o => o.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));
            })
            .Configure(app =>
            {
                app.UseCors();
                app.UseRouting();
                app.UseAuthentication();
                app.UseAuthorization();
                app.UseEndpoints(endpoints =>
                {
                    endpoints.MapHub<TransactionHub>("/hubs/transaction");
                    endpoints.MapHub<NotificationHub>("/hubs/notification");
                });
            });

        _webServer = new TestServer(webBuilder);
        TransactionHubContext = _webServer.Services.GetRequiredService<IHubContext<TransactionHub>>();
        NotificationHubContext = _webServer.Services.GetRequiredService<IHubContext<NotificationHub>>();

        // ── Admin Server (AdminHub) ────────────────────────────────
        var adminBuilder = new WebHostBuilder()
            .ConfigureServices(services =>
            {
                services.AddAuthentication(TestAuthHandler.SchemeName)
                    .AddScheme<TestAuthHandlerOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
                services.AddAuthorization(options =>
                {
                    // AdminHub has [Authorize(Policy = "AdminOnly")]
                    options.AddPolicy("AdminOnly", policy =>
                        policy.RequireRole("SuperAdmin", "SupportAgent", "Admin"));
                });
                services.AddSignalR();
                services.AddCors(o => o.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));
            })
            .Configure(app =>
            {
                app.UseCors();
                app.UseRouting();
                app.UseAuthentication();
                app.UseAuthorization();
                app.UseEndpoints(endpoints =>
                {
                    endpoints.MapHub<AdminHub>("/hubs/admin");
                });
            });

        _adminServer = new TestServer(adminBuilder);
        AdminHubContext = _adminServer.Services.GetRequiredService<IHubContext<AdminHub>>();
    }

    public HttpMessageHandler CreateWebHandler() => _webServer.CreateHandler();
    public HttpMessageHandler CreateAdminHandler() => _adminServer.CreateHandler();

    public string CreateUserAuthHeader() => CreateTestAuthHeader("User");
    public string CreateAdminAuthHeader() => CreateTestAuthHeader("Admin");

    private static string CreateTestAuthHeader(string role)
    {
        var claims = new { userId = Guid.NewGuid(), role, claims = Array.Empty<object>() };
        var json = JsonSerializer.Serialize(claims, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
        var base64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        return $"TestScheme {base64}";
    }

    public async Task DisposeAsync()
    {
        _webServer?.Dispose();
        _adminServer?.Dispose();
    }
}

// ── TestAuthHandler ──────────────────────────────────────
public class TestAuthHandler : AuthenticationHandler<TestAuthHandlerOptions>
{
    public const string SchemeName = "TestScheme";

    public TestAuthHandler(
        IOptionsMonitor<TestAuthHandlerOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder) { }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var authHeader = Request.Headers.Authorization.ToString();
        if (string.IsNullOrEmpty(authHeader) || !authHeader.StartsWith(SchemeName))
            return Task.FromResult(AuthenticateResult.NoResult());

        try
        {
            var payload = authHeader[SchemeName.Length..].Trim();
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
            var data = JsonSerializer.Deserialize<TestAuthClaims>(json, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true
            });

            if (data is null)
                return Task.FromResult(AuthenticateResult.Fail("Invalid test auth claims"));

            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, data.UserId.ToString()),
                new(ClaimTypes.Name, data.Role?.ToLowerInvariant() ?? "test-user"),
                new(ClaimTypes.Role, data.Role ?? "User"),
            };

            var identity = new ClaimsIdentity(claims, SchemeName);
            var principal = new ClaimsPrincipal(identity);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
        }
        catch (Exception ex)
        {
            return Task.FromResult(AuthenticateResult.Fail($"Test auth failed: {ex.Message}"));
        }
    }
}

public class TestAuthHandlerOptions : AuthenticationSchemeOptions { }

public class TestAuthClaims
{
    public Guid UserId { get; set; }
    public string? Role { get; set; }
}
