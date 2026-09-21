using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PayGuard.Admin.Infrastructure;
using StackExchange.Redis;

namespace PayGuard.AdminApi.Tests.IntegrationTests;

/// <summary>
/// Harness for running governance-critical tests against a real Postgres and a real Redis.
///
/// The rest of the suite runs on the in-memory EF provider with <c>IConnectionMultiplexer</c>
/// mocked out, which is fast and hermetic but is not the database: it ignores Npgsql-level
/// behaviour (unique indexes, transactional semantics, <c>character varying(64)</c> truncation) and
/// cannot catch a query that only works because the provider is lenient. The config-governance
/// fixes are exactly the kind of thing that needs the real thing — reading an unmasked secret for a
/// fail-closed comparison only means something if the read path is the live repository's.
///
/// Opt-in, because it needs infrastructure: set <c>PAYGUARD_TEST_REAL_STACK=true</c> with
/// <c>ConnectionStrings__Default</c> and <c>ConnectionStrings__Redis</c> pointing at reachable
/// services (CI provides them as job services). When unset, the tests that use it are skipped.
///
/// Deliberately scoped to the Admin module rather than starting the whole Admin host, because the
/// migrations do not reproduce the schema the host's startup path assumes (the raw
/// <c>CREATE TABLE IF NOT EXISTS dispute.dispute_messages</c> bootstrap in Program.cs is not backed
/// by a migration, so a database built from migrations alone still fails the first dispute query).
/// Booting the full host against a migrated database therefore needs that drift resolved first.
/// </summary>
public static class RealStack
{
    public static bool Enabled { get; } = string.Equals(
        Environment.GetEnvironmentVariable("PAYGUARD_TEST_REAL_STACK"),
        "true",
        StringComparison.OrdinalIgnoreCase);

    public static string ConnectionString =>
        Environment.GetEnvironmentVariable("PAYGUARD_TEST_POSTGRES")
        ?? Environment.GetEnvironmentVariable("ConnectionStrings__Default")
        ?? "Host=localhost;Port=5432;Database=payguard;Username=payguard;Password=payguard_ci";

    public static string RedisConnectionString =>
        Environment.GetEnvironmentVariable("PAYGUARD_TEST_REDIS")
        ?? Environment.GetEnvironmentVariable("ConnectionStrings__Redis")
        ?? "localhost:6379,abortConnect=False";

    private static readonly object Gate = new();
    private static IServiceProvider? _adminServices;
    private static IConnectionMultiplexer? _redis;

    /// <summary>
    /// A container with the Admin module's persistence stack on real Npgsql, after applying the
    /// Admin migrations. Cached: the schema is created once per run.
    /// </summary>
    public static IServiceProvider AdminServices()
    {
        lock (Gate)
        {
            if (_adminServices is not null) return _adminServices;

            var services = new ServiceCollection();
            services.AddLogging(b => b.SetMinimumLevel(LogLevel.Warning));
            services.AddDbContext<AdminDbContext>(o => o.UseNpgsql(ConnectionString));
            services.AddScoped<AdminRepository>();
            services.AddScoped<ConfigValidationService>();
            services.AddScoped<ApprovalService>();
            services.AddScoped<ConfigurationService>();

            var provider = services.BuildServiceProvider();

            using (var scope = provider.CreateScope())
                scope.ServiceProvider.GetRequiredService<AdminDbContext>().Database.Migrate();

            _adminServices = provider;
            return provider;
        }
    }

    public static IConnectionMultiplexer Redis()
    {
        lock (Gate)
        {
            return _redis ??= ConnectionMultiplexer.Connect(RedisConnectionString);
        }
    }

    /// <summary>Runs <paramref name="work"/> in a fresh scope of the real-stack container.</summary>
    public static async Task<T> RunAdminAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        using var scope = AdminServices().CreateScope();
        return await work(scope.ServiceProvider);
    }
}

/// <summary>
/// A <see cref="FactAttribute"/> that skips itself unless the real Postgres/Redis harness is
/// switched on, so the default (hermetic) test run stays green without the infrastructure.
/// </summary>
public sealed class RealStackFactAttribute : FactAttribute
{
    public RealStackFactAttribute()
    {
        if (!RealStack.Enabled)
        {
            Skip = "Real-stack test. Set PAYGUARD_TEST_REAL_STACK=true with " +
                   "ConnectionStrings__Default and ConnectionStrings__Redis to run it.";
        }
    }
}
