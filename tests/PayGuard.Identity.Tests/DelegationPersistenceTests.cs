using Microsoft.EntityFrameworkCore;
using Npgsql;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace PayGuard.Identity.Tests;

/// <summary>
/// D-0 (EscrowID_Hardening roadmap): persistence tests for the delegations table
/// against REAL PostgreSQL — schema round-trip, the §18 validation-chain query,
/// the §15 cascade-descendant query, and the §13 lazy-expiry sweep.
///
/// Uses the payguard Postgres at localhost:5432 (docker compose default), creating a
/// dedicated throwaway database per run. Skips when no Postgres is reachable so
/// unit-test runs without the stack still pass (same pattern as
/// PaymentLinkRepositoryRaceTests in PayGuard.Payments.Tests).
/// </summary>
public class DelegationPersistenceTests : IClassFixture<IdentityPostgresFixture>
{
    private readonly IdentityPostgresFixture _fixture;
    private readonly ITestOutputHelper _output;

    public DelegationPersistenceTests(IdentityPostgresFixture fixture, ITestOutputHelper output)
    {
        _fixture = fixture;
        _output = output;
    }

    private IdentityDbContext NewContext() => _fixture.CreateContext();

    private static Delegation NewDelegation(
        Guid delegator, Guid delegateUser,
        DelegationScope scope = DelegationScope.UseReputation,
        DateTime? expiresAt = null,
        bool allowRedelegation = false,
        Guid? parentId = null) =>
        new(delegator, delegateUser, "Persistence test delegation", scope,
            expiresAt ?? DateTime.UtcNow.AddHours(2), 1, allowRedelegation, parentId,
            testSeedAllowPastExpiry: expiresAt is not null && expiresAt <= DateTime.UtcNow);

    // ── Round-trip ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Add_And_RoundTrip_PreservesAllFields()
    {
        if (!_fixture.IsAvailable)
        {
            _output.WriteLine("SKIP: no PostgreSQL available.");
            return;
        }

        var delegator = Guid.NewGuid();
        var delegateUser = Guid.NewGuid();
        var expires = DateTime.UtcNow.AddHours(3);

        var delegation = NewDelegation(delegator, delegateUser,
            scope: DelegationScope.CreateEscrow | DelegationScope.UseReputation,
            expiresAt: expires, allowRedelegation: true);

        await using (var ctx = NewContext())
        {
            await new DelegationRepository(ctx).AddAsync(delegation);
        }

        await using var verifyCtx = NewContext();
        var loaded = await new DelegationRepository(verifyCtx).GetByIdAsync(delegation.Id);

        Assert.NotNull(loaded);
        Assert.Equal(delegator, loaded!.DelegatorUserId);
        Assert.Equal(delegateUser, loaded.DelegateUserId);
        Assert.Equal(DelegationScope.CreateEscrow | DelegationScope.UseReputation, loaded.Scope);
        Assert.True(loaded.AllowRedelegation);
        Assert.Null(loaded.ParentDelegationId);
        Assert.Equal(1, loaded.AuthorizationVersion);
        Assert.Equal(DelegationStatus.Active, loaded.Status);
        Assert.True(loaded.IsActive());
    }

    // ── §18 validation-chain query ─────────────────────────────────────────

    [Fact]
    public async Task GetActive_ReturnsLongestLivedActiveDelegation()
    {
        if (!_fixture.IsAvailable)
        {
            _output.WriteLine("SKIP: no PostgreSQL available.");
            return;
        }

        var delegator = Guid.NewGuid();
        var delegateUser = Guid.NewGuid();

        await using var ctx = NewContext();
        var repo = new DelegationRepository(ctx);

        await repo.AddAsync(NewDelegation(delegator, delegateUser, expiresAt: DateTime.UtcNow.AddMinutes(30)));
        await repo.AddAsync(NewDelegation(delegator, delegateUser, expiresAt: DateTime.UtcNow.AddHours(2)));

        var active = await repo.GetActiveAsync(delegator, delegateUser);

        Assert.NotNull(active);
        Assert.True(active!.ExpiresAt > DateTime.UtcNow.AddMinutes(90)); // the 2h one
    }

    [Fact]
    public async Task GetActive_WhenRevoked_ReturnsNull()
    {
        if (!_fixture.IsAvailable)
        {
            _output.WriteLine("SKIP: no PostgreSQL available.");
            return;
        }

        var delegator = Guid.NewGuid();
        var delegateUser = Guid.NewGuid();

        await using var ctx = NewContext();
        var repo = new DelegationRepository(ctx);

        var delegation = NewDelegation(delegator, delegateUser);
        await repo.AddAsync(delegation);
        delegation.Revoke();
        await repo.UpdateAsync(delegation);

        Assert.Null(await repo.GetActiveAsync(delegator, delegateUser)); // Test 10 groundwork
    }

    [Fact]
    public async Task GetActive_WhenNoDelegation_ReturnsNull()
    {
        if (!_fixture.IsAvailable)
        {
            _output.WriteLine("SKIP: no PostgreSQL available.");
            return;
        }

        await using var ctx = NewContext();
        Assert.Null(await new DelegationRepository(ctx).GetActiveAsync(Guid.NewGuid(), Guid.NewGuid()));
    }

    // ── §16 cap support + management queries ───────────────────────────────

    [Fact]
    public async Task GetGrantedBy_ReturnsOnlyThatDelegatorsGrants()
    {
        if (!_fixture.IsAvailable)
        {
            _output.WriteLine("SKIP: no PostgreSQL available.");
            return;
        }

        var delegator = Guid.NewGuid();
        await using var ctx = NewContext();
        var repo = new DelegationRepository(ctx);

        await repo.AddAsync(NewDelegation(delegator, Guid.NewGuid()));
        await repo.AddAsync(NewDelegation(delegator, Guid.NewGuid(), scope: DelegationScope.CreateEscrow));
        await repo.AddAsync(NewDelegation(Guid.NewGuid(), Guid.NewGuid())); // other delegator

        var granted = await repo.GetGrantedByAsync(delegator);

        Assert.Equal(2, granted.Count);
        Assert.All(granted, d => Assert.Equal(delegator, d.DelegatorUserId));
    }

    // ── §15 cascade-revocation query ───────────────────────────────────────

    [Fact]
    public async Task GetChildren_ReturnsDirectDescendantsOnly()
    {
        if (!_fixture.IsAvailable)
        {
            _output.WriteLine("SKIP: no PostgreSQL available.");
            return;
        }

        await using var ctx = NewContext();
        var repo = new DelegationRepository(ctx);

        var root = NewDelegation(Guid.NewGuid(), Guid.NewGuid(), allowRedelegation: true);
        await repo.AddAsync(root);

        var child = NewDelegation(root.DelegateUserId, Guid.NewGuid(), parentId: root.Id);
        await repo.AddAsync(child);
        var grandchild = NewDelegation(child.DelegateUserId, Guid.NewGuid(), parentId: Guid.NewGuid());
        await repo.AddAsync(grandchild);

        var children = await repo.GetChildrenAsync(root.Id);

        Assert.Single(children);
        Assert.Equal(child.Id, children[0].Id);
    }

    // ── §13 lazy-expiry sweep ──────────────────────────────────────────────

    [Fact]
    public async Task ExpireDue_OnlyExpiresPastWindowRows()
    {
        if (!_fixture.IsAvailable)
        {
            _output.WriteLine("SKIP: no PostgreSQL available.");
            return;
        }

        var delegator = Guid.NewGuid();
        var delegateUser = Guid.NewGuid();
        await using var ctx = NewContext();
        var repo = new DelegationRepository(ctx);

        var due = NewDelegation(delegator, delegateUser, expiresAt: DateTime.UtcNow.AddSeconds(-5));
        var notDue = NewDelegation(delegator, delegateUser, expiresAt: DateTime.UtcNow.AddHours(5));
        var alreadyRevoked = NewDelegation(delegator, delegateUser, expiresAt: DateTime.UtcNow.AddSeconds(-5));
        alreadyRevoked.Revoke();
        await repo.AddAsync(due);
        await repo.AddAsync(notDue);
        await repo.AddAsync(alreadyRevoked);

        var expiredCount = await repo.ExpireDueAsync();

        Assert.Equal(1, expiredCount);

        // Reload via fresh contexts: ExecuteUpdateAsync bypasses the change tracker,
        // so the seeded in-memory entities still show their pre-sweep status.
        await using (var verifyCtx = NewContext())
        {
            var verifyRepo = new DelegationRepository(verifyCtx);
            var reloadedDue = await verifyRepo.GetByIdAsync(due.Id);
            Assert.Equal(DelegationStatus.Expired, reloadedDue!.Status);
            var reloadedNotDue = await verifyRepo.GetByIdAsync(notDue.Id);
            Assert.Equal(DelegationStatus.Active, reloadedNotDue!.Status);
            var reloadedRevoked = await verifyRepo.GetByIdAsync(alreadyRevoked.Id);
            Assert.Equal(DelegationStatus.Revoked, reloadedRevoked!.Status);
        }
    }
}

/// <summary>
/// Throwaway Postgres database for identity persistence tests (one per test-class run).
/// Connection: localhost:5432 payguard/payguard_dev — override with PAYGUARD_TEST_PG.
/// Note: EnsureCreated builds the model directly (no migration history needed), which
/// is exactly what these schema round-trip tests require.
/// </summary>
public class IdentityPostgresFixture : IDisposable
{
    private const string DefaultAdminConnectionString =
        "Host=localhost;Port=5432;Database=postgres;Username=payguard;Password=payguard_dev";

    private static readonly string DatabaseName = $"payguard_identity_{Guid.NewGuid():N}";

    public bool IsAvailable { get; }

    private readonly string _adminConnectionString;
    private readonly string _testConnectionString;
    private bool _disposed;

    public IdentityPostgresFixture()
    {
        _adminConnectionString =
            Environment.GetEnvironmentVariable("PAYGUARD_TEST_PG") is { Length: > 0 } custom
                ? SwapDatabase(custom, "postgres")
                : DefaultAdminConnectionString;
        _testConnectionString = SwapDatabase(_adminConnectionString, DatabaseName);

        IsAvailable = TryInitialize();
    }

    private bool TryInitialize()
    {
        try
        {
            using var admin = new NpgsqlConnection(_adminConnectionString);
            admin.Open();
            using (var create = new NpgsqlCommand(
                $"CREATE DATABASE \"{DatabaseName}\" TEMPLATE template0", admin))
            {
                create.ExecuteNonQuery();
            }

            var options = new DbContextOptionsBuilder<IdentityDbContext>()
                .UseNpgsql(_testConnectionString)
                .Options;
            using var ctx = new IdentityDbContext(options);
            ctx.Database.EnsureCreated();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public IdentityDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<IdentityDbContext>()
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
            // Best-effort cleanup.
        }
    }
}
