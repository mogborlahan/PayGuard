using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PayGuard.Admin.Infrastructure;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Infrastructure;
using PayGuard.KYC.Infrastructure;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Abstractions;
using RabbitMQ.Client;
using StackExchange.Redis;

namespace PayGuard.Web.Tests.IntegrationTests;

/// <summary>
/// WebApplicationFactory that replaces external services (Redis, PostgreSQL) with
/// in-memory/fake implementations, enabling full HTTP pipeline integration tests
/// without external infrastructure dependencies.
/// </summary>
public class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    private bool _disposed;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Test");

        // ── 0.1. Override configuration for test environment ──────────────
        builder.ConfigureAppConfiguration((context, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Paystack:SecretKey"] = "test_secret_key_paystack_hmac_2024",
                ["Paystack:PublicKey"] = "test_public_key",
                // The IVR webhook fails closed without a configured secret (an unsigned callback
                // could mark a delivery confirmed), so the harness supplies one to exercise the
                // authenticated path.
                ["Ivr:WebhookSecret"] = "test_ivr_webhook_secret_2026"
            });
        });

        builder.ConfigureTestServices(services =>
        {
            // ── 0. Remove ALL Npgsql provider service descriptors ──
            RemoveNpgsqlServices(services);

            // ── 1. Replace all DbContexts with InMemory ──
            // Note: Order matters — remove Npgsql services before replacing
            // DbContexts to avoid stale registrations.
            ReplaceWithInMemory<EscrowDbContext>(services, "Escrow");
            ReplaceWithInMemory<PaymentDbContext>(services, "Payment");
            ReplaceWithInMemory<NotificationDbContext>(services, "Notification");
            ReplaceWithInMemory<DisputeDbContext>(services, "Dispute");
            ReplaceWithInMemory<KYCDbContext>(services, "KYC");
            ReplaceWithInMemory<AdminDbContext>(services, "Admin");
            ReplaceWithInMemory<IdentityDbContext>(services, "Identity");

            // ── 2. Replace Redis IConnectionMultiplexer with mock ──
            var redisMock = new Mock<IConnectionMultiplexer>();
            var dbMock = new Mock<IDatabase>();

            redisMock.Setup(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object?>()))
                     .Returns(dbMock.Object);
            redisMock.Setup(r => r.IsConnected).Returns(true);

            services.AddSingleton(redisMock.Object);

            // ── 3. Replace Redis-dependent services with no-ops ──
            services.AddScoped<IDistributedLockService>(_ => new NoOpDistributedLockService());
            services.AddScoped<ITokenBlacklistService>(_ => new NoOpTokenBlacklistService());
            services.AddScoped<IStepUpService>(_ => new NoOpStepUpService());

            // ── 4. Remove RabbitMQ dependencies ────────────────────────
            // Explicitly remove the original IConnection registration (a lambda
            // that eagerly connects to RabbitMQ via CreateConnectionAsync()).
            var originalConnection = services.FirstOrDefault(
                d => d.ServiceType == typeof(IConnection));
            if (originalConnection is not null)
                services.Remove(originalConnection);

            // Add a mock IConnection so no real RabbitMQ connection is attempted
            var connectionMock = new Mock<IConnection>();
            connectionMock.Setup(c => c.IsOpen).Returns(false);
            services.AddSingleton(connectionMock.Object);

            // Replace IEventBus with a stub to avoid RabbitMQ dependency
            services.AddSingleton<IEventBus>(_ => new Mock<IEventBus>().Object);

            // Remove ALL background hosted services. Integration tests exercise the
            // HTTP pipeline synchronously; several hosted services consume RabbitMQ
            // (via IConnection) or Redis and crash asynchronously on the mocks — e.g.
            // a loose Moq IConnection returns null from CreateModel(), so consumers
            // NRE on a background thread and intermittently fail ARBITRARY tests in
            // the full-solution pre-push gate. The services' behavior is unit-tested
            // directly (KycDocumentExpiryServiceTests, PaymentLinkExpiryServiceTests,
            // TrustScoreCalculationServiceTests, DisputeAutoEscalationServiceTests,
            // etc.), so removing them from the host is safe. The sweep is
            // future-proof: any newly-registered hosted service is removed too.
            RemoveAllHostedServices(services);

            // ── 5. Replace Paystack client with mock ──
            var paystackMock = new Mock<IPaystackClient>();
            services.AddScoped(_ => paystackMock.Object);

            // ── 6. Register TestAuthHandler as the auth scheme ──
            // Must use AddScheme<>() to register the handler type, otherwise
            // the middleware can't resolve it and requests fail.
            // Use PostConfigure to ensure defaults override Program.cs's JWT setup.
            services.AddAuthentication()
                .AddScheme<TestAuthHandlerOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            services.PostConfigure<AuthenticationOptions>(options =>
            {
                options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
            });

            // ── 8. Register concrete types the controllers depend on ──
            // Several controllers (AuthController, AdminController) take concrete
            // service types rather than interfaces. We need explicit registrations
            // or forwards so DI can resolve them at runtime.
            services.AddScoped<PayGuard.Web.Infrastructure.RedisStepUpService>();
            // RedisTokenBlacklistService only depends on IConnectionMultiplexer (mocked)
            // and ILogger<T>. Register it directly so DI resolves it properly.
            services.AddScoped<PayGuard.Web.Infrastructure.RedisTokenBlacklistService>();
        });
    }

    /// <summary>
    /// Removes all service descriptors whose type names reference Npgsql
    /// or PostgreSQL. These are registered by the module DI extensions'
    /// UseNpgsql() calls and must be removed before adding InMemory
    /// registrations to prevent "single database provider" errors.
    /// </summary>
    private static void RemoveNpgsqlServices(IServiceCollection services)
    {
        var toRemove = services
            .Where(d =>
            {
                var name = d.ServiceType?.FullName ??
                           d.ImplementationType?.FullName ??
                           d.ImplementationInstance?.GetType().FullName;
                return name is not null &&
                       (name.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) ||
                        name.Contains("PostgreSQL", StringComparison.OrdinalIgnoreCase));
            })
            .ToList();

        foreach (var descriptor in toRemove)
            services.Remove(descriptor);
    }

    /// <summary>
    /// Removes all existing registrations for a DbContext type and replaces
    /// them with a fresh InMemory-backed registration.
    ///
    /// Crucially, this also removes generic services parameterized with the
    /// DbContext type (e.g., DbContextPool&lt;T&gt;) that may have captured the
    /// original Npgsql options action in a closure.
    /// </summary>
    private static void ReplaceWithInMemory<T>(IServiceCollection services, string dbName)
        where T : DbContext
    {
        var toRemove = services
            .Where(d =>
            {
                // 1. Direct type match: DbContextOptions<T>
                if (d.ServiceType == typeof(DbContextOptions<T>))
                    return true;

                // 2. Direct type match: T itself
                if (d.ServiceType == typeof(T))
                    return true;

                // 3. Generic types parameterized with T
                //    e.g., DbContextPool<T>, ScopedFactory<T>
                if (d.ServiceType is { IsGenericType: true })
                {
                    var args = d.ServiceType.GetGenericArguments();
                    if (args.Any(a => a == typeof(T)))
                        return true;
                }

                return false;
            })
            .ToList();

        foreach (var descriptor in toRemove)
            services.Remove(descriptor);

        // Capture the database name outside the lambda so all DbContext
        // instances from this factory share the same in-memory database.
        var databaseName = $"Test-{dbName}-{Guid.NewGuid():N}";
        // Pool to mirror production registration (AddDbContextPool) — pooled contexts
        // require identical options, which the fixed database name satisfies.
        services.AddDbContextPool<T>(options =>
            options.UseInMemoryDatabase(databaseName));
    }

    /// <summary>
    /// Removes every IHostedService registration from the service collection.
    /// Background services are not needed for HTTP-pipeline integration tests, and
    /// those that depend on RabbitMQ/Redis crash asynchronously on the mocked
    /// infrastructure, intermittently failing unrelated tests under parallel load.
    /// </summary>
    private static void RemoveAllHostedServices(IServiceCollection services)
    {
        var hostedServices = services
            .Where(d => d.ServiceType == typeof(Microsoft.Extensions.Hosting.IHostedService))
            .ToList();
        foreach (var descriptor in hostedServices)
            services.Remove(descriptor);
    }

    protected override void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            _disposed = true;
            base.Dispose(disposing);
        }
    }
}

// ── No-op Service Implementations ──────────────────────────────────────

public class NoOpDistributedLockService : IDistributedLockService
{
    public Task<IAsyncDisposable?> AcquireLockAsync(string resource, TimeSpan expiry,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IAsyncDisposable?>(new NoOpLockHandle());
}

public class NoOpLockHandle : IAsyncDisposable
{
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

public class NoOpTokenBlacklistService : ITokenBlacklistService
{
    public Task<bool> IsJwtBlacklistedAsync(string jti) => Task.FromResult(false);
    public Task BlacklistJwtAsync(string jti, TimeSpan ttl) => Task.CompletedTask;
    public Task<bool> IsUserBlacklistedAsync(Guid userId) => Task.FromResult(false);
    public Task RevokeAllUserTokensAsync(Guid userId) => Task.CompletedTask;
    public Task ClearUserBlacklistAsync(Guid userId) => Task.CompletedTask;
}

public class NoOpStepUpService : IStepUpService
{
    public Task<string> InitiateStepUpAsync(Guid userId, string email, string phone,
        CancellationToken cancellationToken = default) => Task.FromResult("email,sms");

    public Task<string?> VerifyStepUpOtpAsync(Guid userId, string otp,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<string?>("test-step-up-token");

    public Task<bool> ValidateStepUpTokenAsync(Guid userId, string token, string? actionType = null,
        CancellationToken cancellationToken = default) => Task.FromResult(true);
}
