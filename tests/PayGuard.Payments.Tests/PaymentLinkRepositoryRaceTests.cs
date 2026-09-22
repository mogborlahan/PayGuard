using Microsoft.EntityFrameworkCore;
using Npgsql;
using PayGuard.Payments.Domain;
using PayGuard.Payments.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace PayGuard.Payments.Tests;

/// <summary>
/// R-1 (EscrowID_Hardening roadmap): concurrent-redemption race test against a REAL
/// PostgreSQL (spec §22 / acceptance Test 12, plus Test 19's concurrency half).
///
/// The atomic claim in PaymentLinkRepository.TryRedeemAsync is a raw-SQL conditional
/// UPDATE (compare-and-swap): exactly one concurrent caller may flip an ACTIVE,
/// unexpired link to USED. Unit tests mock the repository and can only assert the
/// CAS *contract*; these tests race the *actual SQL* against real Postgres to prove
/// the database-level guarantee. They fail if the CAS is ever reverted to a
/// read-then-write pattern (spec §22 forbids that).
///
/// Infrastructure: uses the payguard Postgres at localhost:5432 (docker compose /
/// CI service container), creating a dedicated throwaway database per run and
/// dropping it afterwards. Skips (not fails) when no Postgres is reachable, so
/// unit-test runs on machines without the stack still pass.
/// </summary>
public class PaymentLinkRepositoryRaceTests : IClassFixture<PostgresRaceFixture>
{
    private readonly PostgresRaceFixture _fixture;
    private readonly ITestOutputHelper _output;

    public PaymentLinkRepositoryRaceTests(PostgresRaceFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
    }

    private PaymentDbContext NewContext() => _fixture.CreateContext();

    private static PaymentLink NewActiveLink(EscrowLinkType linkType = EscrowLinkType.Directed, Guid? lockedBuyer = null) =>
        new(Guid.NewGuid(), "Race test link", "A link raced by concurrent redemption claims", "Electronics",
            1, 1000m, "NGN", DateTime.UtcNow.AddHours(6), 48,
            lockedBuyerId: lockedBuyer, linkType: linkType);

    /// <summary>
    /// Fires N concurrent TryRedeemAsync calls against one ACTIVE link — one
    /// DbContext per claimant, mirroring production where every HTTP request
    /// resolves its own scoped context from DI (a single context is not
    /// thread-safe and would serialize the race artificially).
    /// Returns how many won the claim (must be exactly 1).
    /// </summary>
    private async Task<int> RaceClaimsAsync(string tokenHash, int contenders)
    {
        var winnerBuyer = Guid.NewGuid();
        var winnerTxn = Guid.NewGuid();

        var tasks = Enumerable.Range(0, contenders).Select(async _ =>
        {
            await using var ctx = NewContext();
            return await new PaymentLinkRepository(ctx).TryRedeemAsync(tokenHash, winnerBuyer, winnerTxn);
        });
        var results = await Task.WhenAll(tasks);
        return results.Count(r => r);
    }

    [Fact]
    public async Task Concurrent_Redirected_Link_Claims_Exactly_One_Succeeds()
    {
        if (!_fixture.IsAvailable)
        {
            _output.WriteLine("SKIP: no PostgreSQL available (set PAYGUARD_TEST_PG or run docker compose).");
            return;
        }

        await using var ctx = NewContext();
        var repo = new PaymentLinkRepository(ctx);

        var link = NewActiveLink();
        await repo.AddAsync(link);
        var tokenHash = link.TokenHash;
        await ctx.DisposeAsync(); // seed context closed; claimants create their own

        const int contenders = 12;
        var winners = await RaceClaimsAsync(tokenHash, contenders);

        // Spec §22 / Test 12: exactly one redemption survives the race.
        Assert.Equal(1, winners);

        // Final state: Used with exactly one recorded buyer/transaction — read via
        // a fresh context (the seed context was disposed before the race).
        await using var verifyCtx = NewContext();
        var reloaded = await new PaymentLinkRepository(verifyCtx).GetByTokenHashAsync(tokenHash);
        Assert.NotNull(reloaded);
        Assert.Equal(PaymentLinkStatus.Used, reloaded!.Status);
        Assert.NotNull(reloaded.BuyerUserId);
        Assert.NotNull(reloaded.TransactionId);
    }

    [Fact]
    public async Task Concurrent_Open_Link_Claims_Exactly_One_Claimant_Recorded()
    {
        if (!_fixture.IsAvailable)
        {
            _output.WriteLine("SKIP: no PostgreSQL available (set PAYGUARD_TEST_PG or run docker compose).");
            return;
        }

        await using var ctx = NewContext();
        var repo = new PaymentLinkRepository(ctx);

        // OPEN link: no locked buyer — the atomic claim is the sole integrity
        // control (spec §5.3/§36); Test 19's concurrency half.
        var link = NewActiveLink(EscrowLinkType.Open);
        await repo.AddAsync(link);

        const int contenders = 12;
        var winnerBuyer = Guid.NewGuid();
        var winnerTxn = Guid.NewGuid();

        var tasks = Enumerable.Range(0, contenders).Select(async _ =>
        {
            await using var claimCtx = NewContext();
            return await new PaymentLinkRepository(claimCtx).TryRedeemAsync(link.TokenHash, winnerBuyer, winnerTxn);
        });
        var results = await Task.WhenAll(tasks);
        await ctx.DisposeAsync();

        Assert.Equal(1, results.Count(r => r));

        // The winning claimant is recorded atomically with the state flip (§5.3/§36).
        await using var verifyCtx = NewContext();
        var reloaded = await new PaymentLinkRepository(verifyCtx).GetByTokenHashAsync(link.TokenHash);
        Assert.NotNull(reloaded);
        Assert.Equal(PaymentLinkStatus.Used, reloaded!.Status);
        Assert.Null(reloaded.LockedBuyerId); // open link carries no intended buyer
        Assert.Equal(winnerBuyer, reloaded.BuyerUserId);
    }

    [Fact]
    public async Task Expired_Link_Is_Not_Claimable_Under_Race()
    {
        if (!_fixture.IsAvailable)
        {
            _output.WriteLine("SKIP: no PostgreSQL available (set PAYGUARD_TEST_PG or run docker compose).");
            return;
        }

        await using var ctx = NewContext();
        var repo = new PaymentLinkRepository(ctx);

        var link = new PaymentLink(Guid.NewGuid(), "Expired race link", "An expired link raced by claims", "Other",
            1, 1000m, "NGN", DateTime.UtcNow.AddSeconds(-1), 48);
        await repo.AddAsync(link);
        var tokenHash = link.TokenHash;
        await ctx.DisposeAsync();

        const int contenders = 8;
        var winners = await RaceClaimsAsync(tokenHash, contenders);

        // The CAS WHERE clause requires ExpiresAt > now — expiry is enforced
        // inside the same atomic statement (spec §22/§23).
        Assert.Equal(0, winners);
    }

    [Fact]
    public async Task Cancelled_Link_Is_Not_Claimable_Under_Race()
    {
        if (!_fixture.IsAvailable)
        {
            _output.WriteLine("SKIP: no PostgreSQL available (set PAYGUARD_TEST_PG or run docker compose).");
            return;
        }

        await using var ctx = NewContext();
        var repo = new PaymentLinkRepository(ctx);

        var link = NewActiveLink();
        link.Cancel();
        await repo.AddAsync(link);
        var tokenHash = link.TokenHash;
        await ctx.DisposeAsync();

        const int contenders = 8;
        var winners = await RaceClaimsAsync(tokenHash, contenders);

        // A cancelled link must never resurrect — the CAS requires Status = Active.
        Assert.Equal(0, winners);
    }
}

/// <summary>
/// Creates a throwaway Postgres database for the race tests (one per test-class run),
/// ensures the payment_links schema, and drops the database on dispose.
/// Connection: localhost:5432 payguard/payguard_dev (docker compose default, matching
/// src/PayGuard.Web/appsettings.json) — override with PAYGUARD_TEST_PG when needed.
/// </summary>
public class PostgresRaceFixture : IDisposable
{
    private const string DefaultAdminConnectionString =
        "Host=localhost;Port=5432;Database=postgres;Username=payguard;Password=payguard_dev";

    private static readonly string DatabaseName = $"payguard_race_{Guid.NewGuid():N}";

    public bool IsAvailable { get; }

    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private bool _disposed;

    /// <summary>
    /// Each test host sweeps once. A run that is killed (CI timeout, Ctrl-C, an agent command
    /// timing out) cannot execute <see cref="Dispose"/>, so its database survives — seventeen had
    /// accumulated on the shared dev Postgres before this was added. The happy path was never
    /// leaking (verified: the count is unchanged after a green run), so this only ever cleans up
    /// after an abnormal exit.
    /// </summary>
    private static int _swept;

    public PostgresRaceFixture()
    {
        _adminConnectionString =
            Environment.GetEnvironmentVariable("PAYGUARD_TEST_PG") is { Length: > 0 } custom
                ? SwapDatabase(custom, "postgres")
                : DefaultAdminConnectionString;
        _testConnectionString = SwapDatabase(_adminConnectionString, DatabaseName);

        IsAvailable = TryInitialize();
    }

    /// <summary>
    /// Drops this suite's leftover databases from previous aborted runs.
    ///
    /// A database is only ever dropped when nothing is connected to it, which is what makes this
    /// safe to run alongside another test host: a fixture that is mid-test holds a (pooled)
    /// connection, so it is skipped. As a second line of defence Postgres itself refuses to drop a
    /// database with an active backend, and a failure here is swallowed — a leaked database must
    /// never fail a test run.
    /// </summary>
    private static void SweepOrphanedDatabases(NpgsqlConnection admin)
    {
        if (Interlocked.Exchange(ref _swept, 1) == 1)
            return;

        try
        {
            var orphans = new List<string>();
            using (var query = new NpgsqlCommand(
                "SELECT datname FROM pg_database " +
                "WHERE datname LIKE 'payguard_race_%' " +
                "AND datname NOT IN (SELECT datname FROM pg_stat_activity WHERE datname IS NOT NULL)",
                admin))
            using (var reader = query.ExecuteReader())
            {
                while (reader.Read())
                    orphans.Add(reader.GetString(0));
            }

            foreach (var orphan in orphans)
            {
                try
                {
                    using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{orphan}\"", admin);
                    drop.ExecuteNonQuery();
                }
                catch
                {
                    // In use by another host after all — leave it; it will be collected later.
                }
            }
        }
        catch
        {
            // Best-effort housekeeping only.
        }
    }

    private bool TryInitialize()
    {
        try
        {
            using var admin = new NpgsqlConnection(_adminConnectionString);
            admin.Open();

            SweepOrphanedDatabases(admin);

            using (var create = new NpgsqlCommand(
                $"CREATE DATABASE \"{DatabaseName}\" TEMPLATE template0", admin))
            {
                create.ExecuteNonQuery();
            }

            EnsureSchema();
            return true;
        }
        catch (Exception)
        {
            // No reachable Postgres (local unit-test run without docker, etc.) —
            // tests check IsAvailable and skip rather than fail.
            return false;
        }
    }

    private void EnsureSchema()
    {
        var options = new DbContextOptionsBuilder<PaymentDbContext>()
            .UseNpgsql(_testConnectionString)
            .Options;
        using var ctx = new PaymentDbContext(options);
        ctx.Database.EnsureCreated();
    }

    public PaymentDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<PaymentDbContext>()
            .UseNpgsql(_testConnectionString)
            .Options);

    private static string SwapDatabase(string connectionString, string databaseName)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString)
        {
            Database = databaseName
        };
        return builder.ConnectionString;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (!IsAvailable) return;

        try
        {
            using var admin = new NpgsqlConnection(_adminConnectionString);
            admin.Open();
            // Terminate stray connections before dropping (SQLite-style lingering
            // contexts would block the drop otherwise).
            using (var kill = new NpgsqlCommand(
                       $"SELECT pg_terminate_backend(pid) FROM pg_stat_activity " +
                       $"WHERE datname = '{DatabaseName}' AND pid <> pg_backend_pid()", admin))
            {
                kill.ExecuteNonQuery();
            }
            using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{DatabaseName}\"", admin);
            drop.ExecuteNonQuery();
        }
        catch
        {
            // Best-effort cleanup — a leaked throwaway DB is not a test failure.
        }
    }
}
