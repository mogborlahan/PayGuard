using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.Identity.Application;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.Infrastructure;

namespace PayGuard.Identity.Tests;

/// <summary>
/// Audit contract tests for the delegation lifecycle (design-system §5.4/§5.5):
/// <see cref="DelegationService.CreateAsync"/> must write a hash-chained
/// <c>CreateDelegation</c> AuditLog row and <see cref="DelegationService.RevokeAsync"/>
/// a <c>RevokeDelegation</c> row, each with <b>EntityId = the delegation's id</b> —
/// the key the admin "View audit log" deep-link searches for. If one of these fails,
/// a delegation issued from mobile or web is invisible to the audit deep-link.
/// Uses a real DelegationRepository + AdminRepository over EF InMemory so rows are
/// asserted through the actual sinks (mirrors AuditContractTests in AdminApi.Tests).
/// </summary>
public class DelegationAuditContractTests
{
    private static readonly Guid DelegatorId = Guid.NewGuid();
    private static readonly Guid DelegateId = Guid.NewGuid();

    private readonly IdentityDbContext _identityDb;
    private readonly AdminDbContext _adminDb;
    private readonly DelegationService _service;
    private readonly string _validDelegatePublicId;

    public DelegationAuditContractTests()
    {
        _validDelegatePublicId = EscrowIdGenerator.Generate();
        _identityDb = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        _adminDb = new AdminDbContext(new DbContextOptionsBuilder<AdminDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        var delegator = NewUser(DelegatorId, "delegator");
        var delegateUser = NewUser(DelegateId, "delegate");
        // The service normalizes the public ID by stripping dashes before lookup,
        // so the stored escrow identity must be the normalized form.
        delegateUser.EscrowIdentityId = _validDelegatePublicId.Replace("-", "");
        _identityDb.Users.Add(delegator);
        _identityDb.Users.Add(delegateUser);
        _identityDb.SaveChanges();

        var repository = new DelegationRepository(_identityDb);
        var adminAudit = new AdminRepository(_adminDb, Mock.Of<ILogger<AdminRepository>>());

        _service = new DelegationService(
            repository,
            WiredUserManager(),
            Mock.Of<IEmailService>(),
            Mock.Of<IEventBus>(),
            Options.Create(new DelegationIssuanceOptions
            {
                MaxDelegationLifetime = TimeSpan.FromHours(24),
                MaxConcurrentActiveDelegations = 5,
                NotifyDelegator = false,
            }),
            Mock.Of<ILogger<DelegationService>>(),
            adminAudit);
    }

    private UserManager<ApplicationUser> WiredUserManager()
    {
        var users = _identityDb.Users.ToList();

        var userManagerMock = new Mock<UserManager<ApplicationUser>>(
            new Mock<IUserStore<ApplicationUser>>().Object, null!, null!, null!, null!, null!, null!, null!, null!)
        { CallBase = false };
        userManagerMock.Setup(m => m.FindByIdAsync(It.IsAny<string>()))
            .ReturnsAsync((string id) => users.First(u => u.Id.ToString() == id));
        userManagerMock.Setup(m => m.Users)
            .Returns(new TestAsyncEnumerable<ApplicationUser>(users));
        return userManagerMock.Object;
    }

    private static ApplicationUser NewUser(Guid id, string name)
    {
        var u = new ApplicationUser
        {
            Id = id,
            UserName = name,
            Email = $"{name}@test.local",
            FirstName = "Audit",
            LastName = name,
            CredentialVersion = 7,
            KYCStatus = Shared.Enums.KYCStatus.Verified,
            BvnVerified = true,
            BankAccountNumber = "0123456789",
        };
        return u;
    }

    private async Task<List<AuditLog>> GetRowsAsync(string action, string entityId)
    {
        return await _adminDb.AuditLogs
            .Where(l => l.Action == action && l.EntityId == entityId)
            .ToListAsync();
    }

    private DelegationService.CreateDelegationCommand NewCommand() =>
        new(DelegatorId, _validDelegatePublicId, "Audit contract coverage grant",
            DelegationScope.CreateEscrow, DateTime.UtcNow.AddHours(2));

    [Fact]
    public async Task CreateAsync_WritesCreateDelegationRow_WithDelegationIdAsEntityId()
    {
        var result = await _service.CreateAsync(NewCommand());

        Assert.True(result.IsSuccess, result.Error);
        var rows = await GetRowsAsync("CreateDelegation", result.Value!.Id.ToString());
        var row = Assert.Single(rows);
        Assert.Equal("Delegation", row.EntityType);
        Assert.Equal("User", row.ActorType);
        Assert.Equal(DelegatorId, row.AdminId);
        Assert.Contains(DelegateId.ToString("N"), row.Details);
    }

    [Fact]
    public async Task RevokeAsync_WritesRevokeDelegationRow_WithDelegationIdAsEntityId()
    {
        var created = await _service.CreateAsync(NewCommand());
        Assert.True(created.IsSuccess, created.Error);

        var result = await _service.RevokeAsync(created.Value!.Id, DelegatorId);

        Assert.True(result.IsSuccess);
        var rows = await GetRowsAsync("RevokeDelegation", created.Value!.Id.ToString());
        var row = Assert.Single(rows);
        Assert.Equal("Delegation", row.EntityType);
        Assert.Equal(DelegatorId, row.AdminId);
    }

    [Fact]
    public async Task RevokeAsync_ByNonDelegator_WritesNoAuditRow()
    {
        // Negative contract: a failed revoke must not log a RevokeDelegation row,
        // so the deep-link never points at an action that didn't happen.
        var created = await _service.CreateAsync(NewCommand());
        Assert.True(created.IsSuccess, created.Error);

        await _service.RevokeAsync(created.Value!.Id, Guid.NewGuid());

        Assert.Empty(await GetRowsAsync("RevokeDelegation", created.Value.Id.ToString()));
    }

    [Fact]
    public async Task CreateAsync_AuditSinkDown_StillIssuesDelegation()
    {
        // Best-effort guarantee: with a throwing sink the grant must still succeed —
        // the domain state change is critical, the audit row is not.
        var adminDb = new AdminDbContext(new DbContextOptionsBuilder<AdminDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var throwingSink = new ThrowingAdminRepository(adminDb, Mock.Of<ILogger<AdminRepository>>());

        var service = new DelegationService(
            new DelegationRepository(_identityDb),
            WiredUserManager(),
            Mock.Of<IEmailService>(),
            Mock.Of<IEventBus>(),
            Options.Create(new DelegationIssuanceOptions { NotifyDelegator = false }),
            Mock.Of<ILogger<DelegationService>>(),
            throwingSink);

        var result = await service.CreateAsync(NewCommand());

        Assert.True(result.IsSuccess, result.Error);
        var delegationId = result.Value!.Id.ToString();
        Assert.Empty(await _adminDb.AuditLogs
            .Where(l => l.EntityId == delegationId).ToListAsync());
    }

    private sealed class ThrowingAdminRepository(AdminDbContext context, ILogger<AdminRepository> logger)
        : AdminRepository(context, logger)
    {
        public override Task AddAuditLogAsync(AuditLog log)
            => throw new InvalidOperationException("audit sink down");
    }

    /// <summary>
    /// Regression test for the spurious 409 on GET /api/v1/delegations/granted
    /// (roadmap item 27b): RecordExpiredDelegations used to fire its
    /// GetRecentlyExpiredDelegations query fire-and-forget — an
    /// <c>IsCompletedSuccessfully</c> early-return that abandons the query against any
    /// REAL database (which never completes synchronously), leaving the next awaited
    /// EF call to race it on the shared scoped context. InMemory providers complete
    /// synchronously, which is exactly why the whole suite missed it.
    /// This fake repository forces asynchronous completion so the orphaned-task window
    /// exists here too: with the fixed (awaited) code the query is observed and
    /// nothing races; with the old code this test is flaky-by-design — the orphaned
    /// query surfaces as an AggregateException/InvalidOperationException on the
    /// service's subsequent repository call.
    /// </summary>
    [Fact]
    public async Task GetGrantedAsync_AsyncCompletingRepository_DoesNotOrphanQueries()
    {
        var adminDb = new AdminDbContext(new DbContextOptionsBuilder<AdminDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var delayedRepo = new AsyncOnlyDelegationRepository(_identityDb);

        var service = new DelegationService(
            delayedRepo,
            WiredUserManager(),
            Mock.Of<IEmailService>(),
            Mock.Of<IEventBus>(),
            Options.Create(new DelegationIssuanceOptions { NotifyDelegator = false }),
            Mock.Of<ILogger<DelegationService>>(),
            new AdminRepository(adminDb, Mock.Of<ILogger<AdminRepository>>()));

        // GetGrantedAsync internally runs the lazy-expiry sweep + audit re-query;
        // with the pre-fix code the sweep's re-query is abandoned mid-flight here.
        var result = await service.GetGrantedAsync(DelegatorId);

        Assert.True(result.IsSuccess, result.Error ?? "unexpected failure");
        Assert.Empty(result.Value!);
    }

    /// <summary>Repository whose queries never complete synchronously — mirrors a
    /// real database provider (Npgsql) where every EF call yields to the IO thread.
    /// ExpireDueAsync is overridden with the entity's lazy <see cref="Delegation.ExpireIfDue"/>
    /// semantics because the InMemory provider cannot translate ExecuteUpdateAsync
    /// (the real sweep's bulk-update primitive).</summary>
    private sealed class AsyncOnlyDelegationRepository : DelegationRepository
    {
        // Classic constructor (not a primary one): the context is both captured into
        // this state and passed to the base class, which CS9107 flags for primary
        // constructors as a possible double-capture.
        private readonly IdentityDbContext _ctx;

        public AsyncOnlyDelegationRepository(IdentityDbContext context) : base(context)
            => _ctx = context;
        public override async Task<int> ExpireDueAsync(DateTime? asOf = null)
        {
            await Task.Delay(1);
            var now = asOf ?? DateTime.UtcNow;
            var due = await _ctx.Delegations
                .Where(d => d.Status == DelegationStatus.Active && d.ExpiresAt <= now)
                .ToListAsync();
            foreach (var d in due)
            {
                d.ExpireIfDue(now); // same transition as the bulk update (§13)
            }
            await _ctx.SaveChangesAsync();
            return due.Count;
        }

        public override async Task<IReadOnlyList<Delegation>> GetRecentlyExpiredDelegations(DateTime? asOf = null)
        {
            await Task.Delay(1);
            return await base.GetRecentlyExpiredDelegations(asOf);
        }

        public override async Task<IReadOnlyList<Delegation>> GetGrantedByAsync(Guid delegatorUserId)
        {
            await Task.Delay(1);
            return await base.GetGrantedByAsync(delegatorUserId);
        }
    }
}
