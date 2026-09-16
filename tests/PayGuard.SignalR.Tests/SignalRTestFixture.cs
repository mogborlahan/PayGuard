using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Moq;
using RabbitMQ.Client;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayGuard.Admin.Infrastructure;
using PayGuard.AdminApi.Hubs;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Infrastructure;
using PayGuard.KYC.Infrastructure;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Web.Hubs;
using StackExchange.Redis;

namespace PayGuard.SignalR.Tests;

/// <summary>
/// Test fixture that hosts SignalR hubs from both PayGuard.Web (TransactionHub, NotificationHub)
/// and PayGuard.AdminApi (AdminHub) on Kestrel via WebApplicationFactory.
/// </summary>
public class SignalRTestFixture : IAsyncLifetime
{
    private WebApplicationFactory<PayGuard.Web.Program> _webFactory = null!;
    private WebApplicationFactory<PayGuard.AdminApi.Program> _adminFactory = null!;

    public IHubContext<TransactionHub> TransactionHubContext { get; private set; } = null!;
    public IHubContext<NotificationHub> NotificationHubContext { get; private set; } = null!;
    public IHubContext<AdminHub> AdminHubContext { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        // ── Web Factory (TransactionHub + NotificationHub) ──────────
        _webFactory = new SignalRWebFactory();
        CreateDefaultClient(_webFactory);

        TransactionHubContext = _webFactory.Services.GetRequiredService<IHubContext<TransactionHub>>();
        NotificationHubContext = _webFactory.Services.GetRequiredService<IHubContext<NotificationHub>>();

        // ── Admin Factory (AdminHub) ────────────────────────────────
        _adminFactory = new SignalRAdminFactory();
        CreateDefaultClient(_adminFactory);

        AdminHubContext = _adminFactory.Services.GetRequiredService<IHubContext<AdminHub>>();
    }

    public HttpMessageHandler CreateWebHandler() => _webFactory.Server.CreateHandler();
    public HttpMessageHandler CreateAdminHandler() => _adminFactory.Server.CreateHandler();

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

    private static void CreateDefaultClient<T>(WebApplicationFactory<T> factory) where T : class
    {
        factory.CreateDefaultClient();
    }

    /// <summary>
    /// Configures the service collection for test: replaces PostgreSQL with InMemory databases
    /// and mocks external services like Redis.
    /// </summary>
    internal static void ReplaceWithInMemoryServices(IServiceCollection services)
    {
        var dbName = $"SignalR_{Guid.NewGuid():N}";

        // Replace each DbContext with InMemory (targeted per-type, not blanket removal)
        ReplaceWithInMemory<EscrowDbContext>(services, $"escrow_{dbName}");
        ReplaceWithInMemory<PaymentDbContext>(services, $"payment_{dbName}");
        ReplaceWithInMemory<NotificationDbContext>(services, $"notif_{dbName}");
        ReplaceWithInMemory<DisputeDbContext>(services, $"dispute_{dbName}");
        ReplaceWithInMemory<KYCDbContext>(services, $"kyc_{dbName}");
        ReplaceWithInMemory<AdminDbContext>(services, $"admin_{dbName}");
        ReplaceWithInMemory<IdentityDbContext>(services, $"identity_{dbName}");

        // Mock Redis
        var redisMock = new Mock<IConnectionMultiplexer>();
        var dbMock = new Mock<IDatabase>();
        redisMock.Setup(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object?>()))
                 .Returns(dbMock.Object);
        redisMock.Setup(r => r.IsConnected).Returns(true);
        services.AddSingleton(redisMock.Object);

        // Register NoOp services
        services.AddScoped<ITokenBlacklistService>(_ => new NoOpTokenBlacklistService());
        services.AddScoped<IDistributedLockService>(_ => new NoOpDistributedLockService());

        // ── RabbitMQ/event bus + hosted services ──
        // AddEscrowModule registers IConnection as a singleton factory that EAGERLY
        // connects to RabbitMQ (4 attempts, ~38s without a broker), and both hosts
        // register hosted services that consume it. Without replacing both, the host
        // dies at startup and the factory surfaces only a secondary
        // ObjectDisposedException on the service provider during teardown. Mirrors
        // PayGuard.AdminApi.Tests' CustomWebApplicationFactory (which passes for
        // exactly this reason).
        var originalConnection = services.FirstOrDefault(d => d.ServiceType == typeof(IConnection));
        if (originalConnection is not null)
            services.Remove(originalConnection);
        var connectionMock = new Mock<IConnection>();
        connectionMock.Setup(c => c.IsOpen).Returns(false);
        services.AddSingleton(connectionMock.Object);
        services.AddSingleton<IEventBus>(_ => new Mock<IEventBus>().Object);

        var hostedServices = services
            .Where(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService))
            .ToList();
        foreach (var d in hostedServices)
            services.Remove(d);

        // Register TestAuthHandler as an optional scheme alongside JWT
        services.AddAuthentication()
            .AddScheme<TestAuthHandlerOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
    }

    /// <summary>
    /// Replaces DbContextOptions and DbContext registrations with InMemory database.
    /// Uses the same targeted approach as AdminApi.Tests CustomWebApplicationFactory.
    /// </summary>
    private static void ReplaceWithInMemory<T>(IServiceCollection services, string dbName) where T : DbContext
    {
        var toRemove = services
            .Where(d =>
            {
                if (d.ServiceType == typeof(DbContextOptions<T>))
                    return true;
                if (d.ServiceType == typeof(T))
                    return true;
                // Also remove generic wrappers like IDbContextFactory<T>
                if (d.ServiceType is { IsGenericType: true })
                {
                    var args = d.ServiceType.GetGenericArguments();
                    if (args.Any(a => a == typeof(T)))
                        return true;
                }
                return false;
            })
            .ToList();
        foreach (var d in toRemove)
            services.Remove(d);

        services.AddDbContext<T>(o => o.UseInMemoryDatabase(dbName));
    }

    /// <summary>
    /// Sets TestAuthHandler as the default authentication scheme so SignalR hubs
    /// with [Authorize] attributes accept connections using TestScheme auth headers.
    /// </summary>
    internal static void SetTestAuthAsDefaultScheme(IServiceCollection services)
    {
        services.PostConfigure<Microsoft.AspNetCore.Authentication.AuthenticationOptions>(options =>
        {
            options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
            options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
        });
    }

    public async Task DisposeAsync()
    {
        if (_webFactory is not null)
            await _webFactory.DisposeAsync();
        if (_adminFactory is not null)
            await _adminFactory.DisposeAsync();
    }
}

/// <summary>
/// WebApplicationFactory for PayGuard.Web that replaces real dependencies with test doubles.
/// </summary>
public class SignalRWebFactory : WebApplicationFactory<PayGuard.Web.Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Test");

        builder.ConfigureTestServices(services =>
        {
            SignalRTestFixture.ReplaceWithInMemoryServices(services);
            SignalRTestFixture.SetTestAuthAsDefaultScheme(services);
        });
    }
}

/// <summary>
/// WebApplicationFactory for PayGuard.AdminApi that replaces real dependencies with test doubles.
/// </summary>
public class SignalRAdminFactory : WebApplicationFactory<PayGuard.AdminApi.Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Test");

        builder.ConfigureTestServices(services =>
        {
            SignalRTestFixture.ReplaceWithInMemoryServices(services);
            SignalRTestFixture.SetTestAuthAsDefaultScheme(services);
        });
    }
}

public class NoOpTokenBlacklistService : ITokenBlacklistService
{
    public Task<bool> IsJwtBlacklistedAsync(string jti) => Task.FromResult(false);
    public Task BlacklistJwtAsync(string jti, TimeSpan ttl) => Task.CompletedTask;
    public Task<bool> IsUserBlacklistedAsync(Guid userId) => Task.FromResult(false);
    public Task RevokeAllUserTokensAsync(Guid userId) => Task.CompletedTask;
    public Task ClearUserBlacklistAsync(Guid userId) => Task.CompletedTask;
}

public class NoOpDistributedLockService : IDistributedLockService
{
    public Task<IAsyncDisposable?> AcquireLockAsync(string resource, TimeSpan expiry, CancellationToken cancellationToken = default)
        => Task.FromResult<IAsyncDisposable?>(new NoOpLockHandle());
}

public class NoOpLockHandle : IAsyncDisposable
{
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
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
