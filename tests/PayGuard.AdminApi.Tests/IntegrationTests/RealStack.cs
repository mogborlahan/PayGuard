using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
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
/// Scoped to module persistence stacks plus the pieces of Program.cs's startup path worth
/// pinning, rather than starting a whole host: these tests are about what the database does, and a
/// host brings rate limiters, background services and provider wiring that only add noise here.
///
/// An earlier version of this comment claimed the migrations could not reproduce the schema the
/// host assumes, naming <c>dispute.dispute_messages</c> as existing only via the raw
/// <c>CREATE TABLE IF NOT EXISTS</c> bootstrap in Program.cs. That was wrong, and wrong in a way
/// worth recording: the harness only ran the Admin migrations, so a dispute table was of course
/// absent, and the absence was read as drift. Applying the Dispute migrations to an empty database
/// does create <c>dispute.dispute_messages</c> with every column the host uses — see
/// <c>MigrationsAloneCreateTheDisputeMessageTable</c>, which now asserts that instead of assuming
/// it, on a throwaway database it creates for the purpose so a reused database cannot make the
/// assertion pass vacuously. The raw bootstrap is belt-and-braces for databases that predate those
/// migrations.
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

    /// <summary>
    /// Creates an empty database on the same server and returns it with a connection string.
    ///
    /// "Do the migrations alone build the schema the host assumes?" can only be answered on a
    /// database that started empty. Measured against a reused one, the assertion holds whether or not
    /// the migrations create anything — the schema was already there — which is exactly the shape of
    /// the mistake this harness already made once. Callers must drop it again with
    /// <see cref="DropThrowawayDatabaseAsync"/>.
    /// </summary>
    public static async Task<(string Name, string ConnectionString)> CreateThrowawayDatabaseAsync()
    {
        var name = "pg_migcheck_" + Guid.NewGuid().ToString("N")[..12];

        await using (var connection = new NpgsqlConnection(AdminConnectionString))
        {
            await connection.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", connection);
            await create.ExecuteNonQueryAsync();
        }

        var builder = new NpgsqlConnectionStringBuilder(ConnectionString) { Database = name };
        return (name, builder.ConnectionString);
    }

    /// <summary>Drops a database created by <see cref="CreateThrowawayDatabaseAsync"/>.</summary>
    public static async Task DropThrowawayDatabaseAsync(string name)
    {
        // The pooled connections the migration opened outlive the context, so release them first.
        NpgsqlConnection.ClearAllPools();

        await using var connection = new NpgsqlConnection(AdminConnectionString);
        await connection.OpenAsync();
        await using var drop = new NpgsqlCommand(
            $"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", connection);
        await drop.ExecuteNonQueryAsync();
    }

    /// <summary>The same server, connected to the maintenance database so databases can be created.</summary>
    private static string AdminConnectionString =>
        new NpgsqlConnectionStringBuilder(ConnectionString) { Database = "postgres" }.ConnectionString;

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
