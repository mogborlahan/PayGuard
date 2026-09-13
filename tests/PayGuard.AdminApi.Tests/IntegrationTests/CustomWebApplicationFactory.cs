using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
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

namespace PayGuard.AdminApi.Tests.IntegrationTests;

public class CustomWebApplicationFactory : WebApplicationFactory<Program>
{
    private bool _disposed;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Test");

        builder.ConfigureAppConfiguration((context, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Paystack:SecretKey"] = "test_secret_key",
                ["Paystack:PublicKey"] = "test_public_key"
            });
        });

        builder.ConfigureTestServices(services =>
        {
            RemoveNpgsqlServices(services);

            ReplaceWithInMemory<EscrowDbContext>(services, "AdminTestEscrow");
            ReplaceWithInMemory<PaymentDbContext>(services, "AdminTestPayment");
            ReplaceWithInMemory<NotificationDbContext>(services, "AdminTestNotification");
            ReplaceWithInMemory<DisputeDbContext>(services, "AdminTestDispute");
            ReplaceWithInMemory<KYCDbContext>(services, "AdminTestKYC");
            ReplaceWithInMemory<AdminDbContext>(services, "AdminTestAdmin");
            ReplaceWithInMemory<IdentityDbContext>(services, "AdminTestIdentity");

            // Mock Redis
            var redisMock = new Mock<IConnectionMultiplexer>();
            var dbMock = new Mock<IDatabase>();
            redisMock.Setup(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object?>()))
                     .Returns(dbMock.Object);
            redisMock.Setup(r => r.IsConnected).Returns(true);
            services.AddSingleton(redisMock.Object);

            services.AddScoped<ITokenBlacklistService>(_ => new NoOpTokenBlacklistService());
            services.AddScoped<IDistributedLockService>(_ => new NoOpDistributedLockService());

            // ── RabbitMQ/event bus + hosted services ──
            // AddEscrowModule registers IConnection as a singleton factory that EAGERLY
            // connects to RabbitMQ (4 attempts, ~38s without a broker), and Program.cs
            // registers several hosted services that consume it. Without replacing both,
            // the host hangs at startup and the factory surfaces ObjectDisposedException
            // on the service provider during teardown. Mirrors PayGuard.Web.Tests'
            // CustomWebApplicationFactory (which passes for the same reason).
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

            // Register TestAuthHandler
            services.AddAuthentication()
                .AddScheme<TestAuthHandlerOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            services.PostConfigure<AuthenticationOptions>(options =>
            {
                options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
            });

            // Register concrete services for DI
            services.AddScoped<PayGuard.AdminApi.Infrastructure.RedisTokenBlacklistService>();
            services.AddScoped<PayGuard.AdminApi.Infrastructure.DashboardService>();
        });
    }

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

    private static void ReplaceWithInMemory<T>(IServiceCollection services, string dbName)
        where T : DbContext
    {
        var toRemove = services
            .Where(d =>
            {
                if (d.ServiceType == typeof(DbContextOptions<T>))
                    return true;
                if (d.ServiceType == typeof(T))
                    return true;
                if (d.ServiceType is { IsGenericType: true })
                {
                    var args = d.ServiceType.GetGenericArguments();
                    // NOTE: this also catches EF Core pooling descriptors (IDbContextPool<T>,
                    // DbContextPool<T>) — they are all generic over T.
                    if (args.Any(a => a == typeof(T)))
                        return true;
                }
                return false;
            })
            .ToList();

        foreach (var descriptor in toRemove)
            services.Remove(descriptor);

        var databaseName = $"Test-{dbName}-{Guid.NewGuid():N}";
        services.AddDbContextPool<T>(options =>
            options.UseInMemoryDatabase(databaseName));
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

public class NoOpTokenBlacklistService : ITokenBlacklistService
{
    public Task<bool> IsJwtBlacklistedAsync(string jti) => Task.FromResult(false);
    public Task BlacklistJwtAsync(string jti, TimeSpan ttl) => Task.CompletedTask;
    public Task<bool> IsUserBlacklistedAsync(Guid userId) => Task.FromResult(false);
    public Task RevokeAllUserTokensAsync(Guid userId) => Task.CompletedTask;
    public Task ClearUserBlacklistAsync(Guid userId) => Task.CompletedTask;
}

/// <summary>
/// No-op distributed lock service for tests. Always succeeds.
/// </summary>
public class NoOpDistributedLockService : IDistributedLockService
{
    public Task<IAsyncDisposable?> AcquireLockAsync(string resource, TimeSpan expiry, CancellationToken cancellationToken = default)
    {
        return Task.FromResult<IAsyncDisposable?>(new NoOpLockHandle());
    }
}

public class NoOpLockHandle : IAsyncDisposable
{
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
