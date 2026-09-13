using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PayGuard.Identity.Application;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.Infrastructure;

namespace PayGuard.Identity.Tests;

/// <summary>
/// D-1 (EscrowID_Hardening roadmap): delegation issuance — spec §11/§12/§16.
/// Covers: §11 authenticated-delegator-only creation, §25 public-ID delegate
/// resolution, §16 expiry ceiling + concurrent-active cap, v1 re-delegation
/// rejection, delegator notification, listing lazy-expiry, §14 delegator-only
/// revocation. (Acceptance Test 7's "perform an operation within scope" half
/// lands with D-2's validation chain.)
/// </summary>
public class DelegationServiceTests
{
    private readonly Mock<DelegationRepository> _repository;
    private readonly Mock<UserManager<ApplicationUser>> _userManager;
    private readonly Mock<IEmailService> _emailService;
    private readonly Mock<IEventBus> _eventBus;
    private readonly DelegationIssuanceOptions _options;
    private readonly DelegationService _service;

    private static readonly Guid DelegatorId = Guid.NewGuid();
    private static readonly Guid DelegateId = Guid.NewGuid();
    private static readonly Guid SponsorId = Guid.NewGuid();

    private const string DelegatePublicId = "PG-DEL-VALID1"; // replaced in ctor with a checksum-valid one

    private readonly string _validDelegatePublicId;
    private readonly string _validSponsorPublicId;

    public DelegationServiceTests()
    {
        _repository = NewRepositoryMock();
        _userManager = MockUserManager();
        _emailService = new Mock<IEmailService>();
        _eventBus = new Mock<IEventBus>();
        _options = new DelegationIssuanceOptions
        {
            MaxDelegationLifetime = TimeSpan.FromHours(24),
            MaxConcurrentActiveDelegations = 5,
            NotifyDelegator = true,
        };
        _service = new DelegationService(
            _repository.Object,
            _userManager.Object,
            _emailService.Object,
            _eventBus.Object,
            Microsoft.Extensions.Options.Options.Create(_options),
            Mock.Of<ILogger<DelegationService>>());

        _validDelegatePublicId = EscrowIdGenerator.Generate();
        _validSponsorPublicId = EscrowIdGenerator.Generate();
    }

    private static ApplicationUser NewUser(Guid id, string name, bool kycComplete = true)
    {
        var u = new ApplicationUser
        {
            Id = id,
            UserName = name,
            Email = $"{name}@test.local",
            FirstName = "Test",
            LastName = name,
            CredentialVersion = 7,
        };
        if (kycComplete)
        {
            u.KYCStatus = Shared.Enums.KYCStatus.Verified;
            u.BvnVerified = true;
            u.BankAccountNumber = "0123456789";
        }
        return u;
    }

    private void SetupDelegator() =>
        _userManager.Setup(m => m.FindByIdAsync(DelegatorId.ToString()))
            .ReturnsAsync(NewUser(DelegatorId, "delegator"));

    private void SetupDelegateLookup()
    {
        var delegateUser = NewUser(DelegateId, "delegate");
        delegateUser.EscrowIdentityId = _validDelegatePublicId; // the lookup key the command targets
        var users = new List<ApplicationUser> { delegateUser };
        // UserManager.Users must support EF async operations (FirstOrDefaultAsync on EscrowIdentityId)
        _userManager.Setup(m => m.Users).Returns(new TestAsyncEnumerable<ApplicationUser>(users));
    }

    private DelegationService.CreateDelegationCommand NewCommand(
        string? publicId = null, DelegationScope? scope = null, DateTime? expiry = null) =>
        new(DelegatorId, publicId ?? _validDelegatePublicId, "Cover my shop orders this week",
            scope ?? DelegationScope.CreateEscrow, expiry);

    // ── §11/§25: creation ────────────────────────────────────────────────

    [Fact]
    public async Task CreateAsync_HappyPath_IssuesActiveDelegation()
    {
        SetupDelegator();
        SetupDelegateLookup();
        _repository.Setup(r => r.GetGrantedByAsync(DelegatorId)).ReturnsAsync([]);
        Delegation? added = null;
        _repository.Setup(r => r.AddAsync(It.IsAny<Delegation>()))
            .Callback<Delegation>(d => added = d)
            .Returns(Task.CompletedTask);

        var result = await _service.CreateAsync(NewCommand());

        Assert.True(result.IsSuccess);
        Assert.Equal(DelegationStatus.Active, added!.Status);
        Assert.Equal(DelegatorId, added.DelegatorUserId);
        Assert.Equal(DelegateId, added.DelegateUserId);
        Assert.Equal(DelegationScope.CreateEscrow, added.Scope);
        Assert.Equal(7, added.AuthorizationVersion); // stamped from delegator.CredentialVersion (§7.2)
        Assert.False(added.AllowRedelegation);       // default: non-transitive (§15/D-5)
        _eventBus.Verify(b => b.PublishAsync(It.IsAny<DelegationService.DelegationEventMessage>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateAsync_DelegateResolutionIsByPublicId_NotSubmittedId()
    {
        // §25: the client submits the delegate's PUBLIC Escrow ID; the server resolves
        // the internal account. Internal IDs submitted by clients are never trusted.
        SetupDelegator();
        SetupDelegateLookup();
        _repository.Setup(r => r.GetGrantedByAsync(DelegatorId)).ReturnsAsync([]);

        var result = await _service.CreateAsync(NewCommand());

        Assert.True(result.IsSuccess);
        _repository.Verify(r => r.AddAsync(It.Is<Delegation>(d => d.DelegateUserId == DelegateId)), Times.Once);
    }

    [Fact]
    public async Task CreateAsync_UnknownPublicId_Fails()
    {
        SetupDelegator();
        _userManager.Setup(m => m.Users).Returns(new TestAsyncEnumerable<ApplicationUser>(new List<ApplicationUser>()));

        var result = await _service.CreateAsync(NewCommand());

        Assert.False(result.IsSuccess);
        Assert.Contains("No account found", result.Error);
        _repository.Verify(r => r.AddAsync(It.IsAny<Delegation>()), Times.Never);
    }

    [Fact]
    public async Task CreateAsync_MalformedPublicId_Fails()
    {
        SetupDelegator();

        var result = await _service.CreateAsync(NewCommand(publicId: "not-an-escrow-id"));

        Assert.False(result.IsSuccess);
        Assert.Contains("Invalid delegate Escrow ID", result.Error);
    }

    [Fact]
    public async Task CreateAsync_SelfDelegation_Fails()
    {
        // §11: the delegator's own Escrow ID targets themselves.
        var delegator = NewUser(DelegatorId, "delegator");
        delegator.EscrowIdentityId = _validDelegatePublicId; // self-delegation: the target IS the delegator
        _userManager.Setup(m => m.FindByIdAsync(DelegatorId.ToString())).ReturnsAsync(delegator);
        var users = new List<ApplicationUser> { delegator };
        _userManager.Setup(m => m.Users).Returns(new TestAsyncEnumerable<ApplicationUser>(users));

        var result = await _service.CreateAsync(NewCommand());

        Assert.False(result.IsSuccess);
        Assert.Contains("cannot delegate authority to themselves", result.Error);
    }

    [Fact]
    public async Task CreateAsync_DelegateNotKycComplete_Fails()
    {
        SetupDelegator();
        var delegateUser = NewUser(DelegateId, "delegate", kycComplete: false);
        delegateUser.EscrowIdentityId = _validDelegatePublicId;
        var users = new List<ApplicationUser> { delegateUser };
        _userManager.Setup(m => m.Users).Returns(new TestAsyncEnumerable<ApplicationUser>(users));

        var result = await _service.CreateAsync(NewCommand());

        Assert.False(result.IsSuccess);
        Assert.Contains("KYC", result.Error);
    }

    [Fact]
    public async Task CreateAsync_MissingPurpose_Fails()
    {
        // The entity's §11 guard is the backstop; the service surfaces it as a failure
        // rather than an exception path leaking to clients.
        SetupDelegator();
        SetupDelegateLookup();
        _repository.Setup(r => r.GetGrantedByAsync(DelegatorId)).ReturnsAsync([]);

        var result = await _service.CreateAsync(
            NewCommand() with { Purpose = "   " });

        Assert.False(result.IsSuccess);
    }

    // ── §16: issuance governance ─────────────────────────────────────────

    [Fact]
    public async Task CreateAsync_PastExpiry_Fails()
    {
        SetupDelegator();
        SetupDelegateLookup();
        _repository.Setup(r => r.GetGrantedByAsync(DelegatorId)).ReturnsAsync([]);

        var result = await _service.CreateAsync(NewCommand(expiry: DateTime.UtcNow.AddHours(-1)));

        Assert.False(result.IsSuccess);
        Assert.Contains("future", result.Error);
    }

    [Fact]
    public async Task CreateAsync_ExpiryBeyondCeiling_FailsWithClearError()
    {
        // §16 done-when: "ceiling violations fail with clear errors" — the ceiling is
        // enforced as a rejection, not a silent clamp.
        SetupDelegator();
        SetupDelegateLookup();
        _repository.Setup(r => r.GetGrantedByAsync(DelegatorId)).ReturnsAsync([]);

        var result = await _service.CreateAsync(
            NewCommand(expiry: DateTime.UtcNow.AddHours(72)));

        Assert.False(result.IsSuccess);
        Assert.Contains("ceiling", result.Error, StringComparison.OrdinalIgnoreCase);
        _repository.Verify(r => r.AddAsync(It.IsAny<Delegation>()), Times.Never);
    }

    [Fact]
    public async Task CreateAsync_ExpiryWithinCeiling_Succeeds()
    {
        SetupDelegator();
        SetupDelegateLookup();
        _repository.Setup(r => r.GetGrantedByAsync(DelegatorId)).ReturnsAsync([]);

        var result = await _service.CreateAsync(NewCommand(expiry: DateTime.UtcNow.AddHours(10)));

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task CreateAsync_ConcurrentActiveCapReached_FailsWithClearError()
    {
        // §16 blast-radius cap: 5 active delegations → the 6th is rejected.
        SetupDelegator();
        SetupDelegateLookup();
        var active = Enumerable.Range(0, 5).Select(_ => new Delegation(
            DelegatorId, Guid.NewGuid(), "existing grant", DelegationScope.CreateEscrow,
            DateTime.UtcNow.AddHours(5), authorizationVersion: 7)).ToList();
        _repository.Setup(r => r.GetGrantedByAsync(DelegatorId)).ReturnsAsync(active);

        var result = await _service.CreateAsync(NewCommand());

        Assert.False(result.IsSuccess);
        Assert.Contains("maximum", result.Error, StringComparison.OrdinalIgnoreCase);
        _repository.Verify(r => r.AddAsync(It.IsAny<Delegation>()), Times.Never);
    }

    [Fact]
    public async Task CreateAsync_ExpiredGrantsDoNotCountTowardCap()
    {
        // The cap counts ACTIVE delegations only — expired grants don't block issuance.
        SetupDelegator();
        SetupDelegateLookup();
        // Seeded with testSeedAllowPastExpiry via the entity seam would set Status Active
        // with past expiry; IsActive(now) is false, so the cap is not reached.
        var expiredRow = new Delegation(
            DelegatorId, Guid.NewGuid(), "old grant", DelegationScope.CreateEscrow,
            DateTime.UtcNow.AddSeconds(-1), authorizationVersion: 7,
            testSeedAllowPastExpiry: true);
        _repository.Setup(r => r.GetGrantedByAsync(DelegatorId)).ReturnsAsync([expiredRow]);

        var result = await _service.CreateAsync(NewCommand());

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task CreateAsync_NotifiesDelegator()
    {
        // §16: delegator notification on creation — the §27.10 detection aid.
        SetupDelegator();
        SetupDelegateLookup();
        _repository.Setup(r => r.GetGrantedByAsync(DelegatorId)).ReturnsAsync([]);

        await _service.CreateAsync(NewCommand());

        _emailService.Verify(e => e.SendEmailAsync(
            "delegator@test.local",
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateAsync_NotificationFailure_DoesNotFailIssuance()
    {
        SetupDelegator();
        SetupDelegateLookup();
        _repository.Setup(r => r.GetGrantedByAsync(DelegatorId)).ReturnsAsync([]);
        _emailService.Setup(e => e.SendEmailAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("smtp down"));

        var result = await _service.CreateAsync(NewCommand());

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task CreateAsync_PublishesAuditEvent()
    {
        // §28: delegation creation is a named audit event; the event bus carries it
        // to the audit consumer with the authorization version for §30 rotation checks.
        SetupDelegator();
        SetupDelegateLookup();
        _repository.Setup(r => r.GetGrantedByAsync(DelegatorId)).ReturnsAsync([]);

        await _service.CreateAsync(NewCommand());

        _eventBus.Verify(b => b.PublishAsync(
            It.Is<DelegationService.DelegationEventMessage>(m =>
                m.EventType == "delegation.created" && m.AuthorizationVersion == 7),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── §15/roadmap D-5: non-transitivity & bounded re-delegation ────────

    private static readonly Guid CarolId = Guid.NewGuid();
    private readonly string _validCarolPublicId = EscrowIdGenerator.Generate();

    private void SetupCarolLookup()
    {
        var carol = NewUser(CarolId, "carol");
        carol.EscrowIdentityId = _validCarolPublicId;
        _userManager.Setup(m => m.Users)
            .Returns(new TestAsyncEnumerable<ApplicationUser>(new List<ApplicationUser> { carol }));
    }

    /// <summary>Test 17: without allowRedelegation the grant is non-transitive — the
    /// delegate cannot extend the same authority onward.</summary>
    [Fact]
    public async Task Redelegate_WhenParentDoesNotAllowRedelegation_Fails()
    {
        // Bob delegates to Alice WITHOUT allowRedelegation (the §15 default).
        var parent = new Delegation(
            DelegatorId, DelegateId, "original grant", DelegationScope.CreateEscrow,
            DateTime.UtcNow.AddHours(6), authorizationVersion: 7, allowRedelegation: false);
        _repository.Setup(r => r.GetByIdAsync(parent.Id)).ReturnsAsync(parent);

        // Alice (the parent's delegate, DelegateId) tries to re-delegate Bob's
        // authority to Carol.
        _userManager.Setup(m => m.FindByIdAsync(DelegateId.ToString()))
            .ReturnsAsync(NewUser(DelegateId, "alice"));
        SetupCarolLookup();
        _repository.Setup(r => r.GetGrantedByAsync(DelegateId)).ReturnsAsync([]);

        var result = await _service.CreateAsync(new DelegationService.CreateDelegationCommand(
            DelegatorUserId: DelegateId, // Alice (the delegate) is issuing the re-delegation
            DelegatePublicId: _validCarolPublicId,
            Purpose: "re-delegate to carol",
            Scope: DelegationScope.CreateEscrow,
            RequestedExpiry: DateTime.UtcNow.AddHours(3),
            AllowRedelegation: false,
            ParentDelegationId: parent.Id));

        Assert.False(result.IsSuccess);
        Assert.Contains("Re-delegation denied", result.Error);
        _repository.Verify(r => r.AddAsync(It.IsAny<Delegation>()), Times.Never);
    }

    /// <summary>Test 18 half 1: scope ⊆ parent is enforced — a child scope wider
    /// than the parent's is rejected.</summary>
    [Fact]
    public async Task Redelegate_ScopeExceedingParent_Fails()
    {
        // Bob → Alice: scope = {CreateEscrow, CreateEscrowLink}.
        var parentScope = DelegationScope.CreateEscrow | DelegationScope.CreateEscrowLink;
        var parent = new Delegation(
            DelegatorId, DelegateId, "original grant", parentScope,
            DateTime.UtcNow.AddHours(6), authorizationVersion: 7, allowRedelegation: true);
        _repository.Setup(r => r.GetByIdAsync(parent.Id)).ReturnsAsync(parent);

        _userManager.Setup(m => m.FindByIdAsync(DelegateId.ToString()))
            .ReturnsAsync(NewUser(DelegateId, "alice"));
        SetupCarolLookup();
        _repository.Setup(r => r.GetGrantedByAsync(DelegateId)).ReturnsAsync([]);

        // Alice tries scope {A, B, C} — C (UseReputation) is outside the parent.
        var overScope = parentScope | DelegationScope.UseReputation;
        var result = await _service.CreateAsync(new DelegationService.CreateDelegationCommand(
            DelegatorUserId: DelegateId,
            DelegatePublicId: _validCarolPublicId,
            Purpose: "re-delegate to carol",
            Scope: overScope,
            RequestedExpiry: DateTime.UtcNow.AddHours(3),
            ParentDelegationId: parent.Id));

        Assert.False(result.IsSuccess);
        Assert.Contains("Re-delegation denied", result.Error);
        _repository.Verify(r => r.AddAsync(It.IsAny<Delegation>()), Times.Never);
    }

    /// <summary>Test 18 half 1: expiry ≤ parent is enforced — a child that outlives
    /// its parent is rejected.</summary>
    [Fact]
    public async Task Redelegate_ExpiryExceedingParent_Fails()
    {
        var parent = new Delegation(
            DelegatorId, DelegateId, "original grant", DelegationScope.CreateEscrow,
            DateTime.UtcNow.AddHours(4), authorizationVersion: 7, allowRedelegation: true);
        _repository.Setup(r => r.GetByIdAsync(parent.Id)).ReturnsAsync(parent);

        _userManager.Setup(m => m.FindByIdAsync(DelegateId.ToString()))
            .ReturnsAsync(NewUser(DelegateId, "alice"));
        SetupCarolLookup();
        _repository.Setup(r => r.GetGrantedByAsync(DelegateId)).ReturnsAsync([]);

        var result = await _service.CreateAsync(new DelegationService.CreateDelegationCommand(
            DelegatorUserId: DelegateId,
            DelegatePublicId: _validCarolPublicId,
            Purpose: "re-delegate to carol",
            Scope: DelegationScope.CreateEscrow,
            RequestedExpiry: DateTime.UtcNow.AddHours(5), // > parent's 4h
            ParentDelegationId: parent.Id));

        Assert.False(result.IsSuccess);
        Assert.Contains("Re-delegation denied", result.Error);
    }

    /// <summary>Test 18 half 2: bounded re-delegation SUCCEEDS — scope ⊆ parent,
    /// expiry ≤ parent, ParentDelegationId set, root's authorization version inherited.</summary>
    [Fact]
    public async Task Redelegate_WithinParentBounds_Succeeds()
    {
        var parent = new Delegation(
            DelegatorId, DelegateId, "original grant",
            DelegationScope.CreateEscrow | DelegationScope.CreateEscrowLink,
            DateTime.UtcNow.AddHours(6), authorizationVersion: 7, allowRedelegation: true);
        _repository.Setup(r => r.GetByIdAsync(parent.Id)).ReturnsAsync(parent);

        _userManager.Setup(m => m.FindByIdAsync(DelegateId.ToString()))
            .ReturnsAsync(NewUser(DelegateId, "alice"));
        SetupCarolLookup();
        _repository.Setup(r => r.GetGrantedByAsync(DelegateId)).ReturnsAsync([]);

        Delegation? added = null;
        _repository.Setup(r => r.AddAsync(It.IsAny<Delegation>()))
            .Callback<Delegation>(d => added = d)
            .Returns(Task.CompletedTask);

        var result = await _service.CreateAsync(new DelegationService.CreateDelegationCommand(
            DelegatorUserId: DelegateId,
            DelegatePublicId: _validCarolPublicId,
            Purpose: "re-delegate to carol",
            Scope: DelegationScope.CreateEscrow, // ⊆ parent
            RequestedExpiry: DateTime.UtcNow.AddHours(3), // ≤ parent's 6h
            ParentDelegationId: parent.Id));

        Assert.True(result.IsSuccess);
        Assert.Equal(parent.Id, added!.ParentDelegationId);
        Assert.Equal(CarolId, added.DelegateUserId);
        // The child inherits the ROOT's authorization stamp, not Alice's current
        // version — Bob's rotation invalidates the whole chain (§30).
        Assert.Equal(parent.AuthorizationVersion, added.AuthorizationVersion);
        // Result surfaces the parent linkage for §19 chain reconstruction.
        Assert.Equal(parent.Id, result.Value!.ParentDelegationId);
    }

    /// <summary>Test 17: only the parent's DELEGATE may re-delegate it.</summary>
    [Fact]
    public async Task Redelegate_ByNonDelegateOfParent_Fails()
    {
        var parent = new Delegation(
            DelegatorId, DelegateId, "original grant", DelegationScope.CreateEscrow,
            DateTime.UtcNow.AddHours(6), authorizationVersion: 7, allowRedelegation: true);
        _repository.Setup(r => r.GetByIdAsync(parent.Id)).ReturnsAsync(parent);

        var stranger = Guid.NewGuid();
        _userManager.Setup(m => m.FindByIdAsync(stranger.ToString()))
            .ReturnsAsync(NewUser(stranger, "stranger"));
        SetupCarolLookup();
        _repository.Setup(r => r.GetGrantedByAsync(stranger)).ReturnsAsync([]);

        var result = await _service.CreateAsync(new DelegationService.CreateDelegationCommand(
            DelegatorUserId: stranger,
            DelegatePublicId: _validCarolPublicId,
            Purpose: "re-delegate to carol",
            Scope: DelegationScope.CreateEscrow,
            RequestedExpiry: DateTime.UtcNow.AddHours(3),
            ParentDelegationId: parent.Id));

        Assert.False(result.IsSuccess);
        Assert.Contains("Only the delegate of the parent delegation", result.Error);
    }

    /// <summary>Test 18 half 3: root revocation cascades — Carol's re-delegation
    /// dies with Bob's original grant.</summary>
    [Fact]
    public async Task RevokeRoot_CascadesToDescendantRedelegations()
    {
        // Bob → Alice (root), Alice → Carol (child).
        var root = new Delegation(
            DelegatorId, DelegateId, "root grant", DelegationScope.CreateEscrow,
            DateTime.UtcNow.AddHours(6), authorizationVersion: 7, allowRedelegation: true);
        var child = new Delegation(
            DelegateId, CarolId, "re-delegated to carol", DelegationScope.CreateEscrow,
            DateTime.UtcNow.AddHours(3), authorizationVersion: 7, allowRedelegation: false,
            parentDelegationId: root.Id);

        _repository.Setup(r => r.GetByIdAsync(root.Id)).ReturnsAsync(root);
        _repository.Setup(r => r.GetChildrenAsync(root.Id)).ReturnsAsync([child]);
        _repository.Setup(r => r.GetChildrenAsync(child.Id)).ReturnsAsync([]);

        var result = await _service.RevokeAsync(root.Id, DelegatorId);

        Assert.True(result.IsSuccess);
        Assert.Equal(DelegationStatus.Revoked, root.Status);
        Assert.Equal(DelegationStatus.Revoked, child.Status); // cascade ✓
        _repository.Verify(r => r.UpdateAsync(child), Times.Once);
        // Both the root and the descendant publish revocation events.
        _eventBus.Verify(b => b.PublishAsync(
            It.Is<DelegationService.DelegationEventMessage>(m =>
                m.EventType == "delegation.revoked"),
            It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    /// <summary>D-5 chain validation: a delegate reached via a VALID active
    /// re-delegation chain may operate under the root sponsor's authority.</summary>
    [Fact]
    public async Task ValidateForOperationAsync_ValidRedelegationChain_Succeeds()
    {
        SetupValidationActor();
        SetupSponsorLookup();

        // Bob (SponsorId) → Alice (DelegateId) → Carol (CarolId).
        var root = new Delegation(
            SponsorId, DelegateId, "root", DelegationScope.UseReputation,
            DateTime.UtcNow.AddHours(6), authorizationVersion: 7, allowRedelegation: true);
        var leaf = new Delegation(
            DelegateId, CarolId, "leaf", DelegationScope.UseReputation,
            DateTime.UtcNow.AddHours(3), authorizationVersion: 7, allowRedelegation: false,
            parentDelegationId: root.Id);

        // The actor is CAROL: direct lookup (sponsor → Carol) misses; the chain walk
        // finds Carol's leaf whose root is the sponsor.
        var carol = NewUser(CarolId, "carol");
        _userManager.Setup(m => m.FindByIdAsync(CarolId.ToString())).ReturnsAsync(carol);
        _repository.Setup(r => r.GetActiveAsync(SponsorId, CarolId, It.IsAny<DateTime?>()))
            .ReturnsAsync((Delegation?)null);
        _repository.Setup(r => r.GetReceivedByAsync(CarolId)).ReturnsAsync([leaf]);
        _repository.Setup(r => r.GetByIdAsync(root.Id)).ReturnsAsync(root);

        var result = await _service.ValidateForOperationAsync(
            new DelegationService.ValidateForOperationCommand(
                CarolId, _validSponsorPublicId, DelegationScope.UseReputation));

        Assert.True(result.IsSuccess);
        Assert.Equal(leaf.Id, result.Value!.Delegation.Id);
        Assert.Equal(SponsorId, result.Value.SponsorUserId);
    }

    /// <summary>D-5: a chain whose root is REVOKED no longer authorizes new
    /// operations (rotation/revocation at the root kills the whole chain, §15).</summary>
    [Fact]
    public async Task ValidateForOperationAsync_RevokedRootChain_Fails()
    {
        SetupValidationActor();
        SetupSponsorLookup();

        var root = new Delegation(
            SponsorId, DelegateId, "root", DelegationScope.UseReputation,
            DateTime.UtcNow.AddHours(6), authorizationVersion: 7, allowRedelegation: true);
        root.Revoke();
        var leaf = new Delegation(
            DelegateId, CarolId, "leaf", DelegationScope.UseReputation,
            DateTime.UtcNow.AddHours(3), authorizationVersion: 7, allowRedelegation: false,
            parentDelegationId: root.Id);

        var carol = NewUser(CarolId, "carol");
        _userManager.Setup(m => m.FindByIdAsync(CarolId.ToString())).ReturnsAsync(carol);
        _repository.Setup(r => r.GetActiveAsync(SponsorId, CarolId, It.IsAny<DateTime?>()))
            .ReturnsAsync((Delegation?)null);
        _repository.Setup(r => r.GetReceivedByAsync(CarolId)).ReturnsAsync([leaf]);
        _repository.Setup(r => r.GetByIdAsync(root.Id)).ReturnsAsync(root);
        // Diagnostics branch: the generic miss must also survive the granted-list read.
        _repository.Setup(r => r.GetGrantedByAsync(SponsorId)).ReturnsAsync([]);

        var result = await _service.ValidateForOperationAsync(
            new DelegationService.ValidateForOperationCommand(
                CarolId, _validSponsorPublicId, DelegationScope.UseReputation));

        Assert.True(result.IsFailure);
        Assert.Contains("not delegated authority", result.Error);
    }

    // ── §14: revocation ──────────────────────────────────────────────────

    [Fact]
    public async Task RevokeAsync_ByDelegator_Succeeds()
    {
        var delegation = new Delegation(
            DelegatorId, DelegateId, "grant", DelegationScope.CreateEscrow,
            DateTime.UtcNow.AddHours(2), authorizationVersion: 7);
        _repository.Setup(r => r.GetByIdAsync(delegation.Id)).ReturnsAsync(delegation);

        var result = await _service.RevokeAsync(delegation.Id, DelegatorId);

        Assert.True(result.IsSuccess);
        Assert.Equal(DelegationStatus.Revoked, delegation.Status);
        Assert.NotNull(delegation.RevokedAt);
        _repository.Verify(r => r.UpdateAsync(delegation), Times.Once);
        _eventBus.Verify(b => b.PublishAsync(
            It.Is<DelegationService.DelegationEventMessage>(m => m.EventType == "delegation.revoked"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task RevokeAsync_ByDelegateOrThirdParty_Fails()
    {
        // §14/§27.4: only the delegator revokes; a leaked delegation id confers nothing.
        var delegation = new Delegation(
            DelegatorId, DelegateId, "grant", DelegationScope.CreateEscrow,
            DateTime.UtcNow.AddHours(2), authorizationVersion: 7);
        _repository.Setup(r => r.GetByIdAsync(delegation.Id)).ReturnsAsync(delegation);

        var result = await _service.RevokeAsync(delegation.Id, Guid.NewGuid());

        Assert.False(result.IsSuccess);
        Assert.Equal(DelegationStatus.Active, delegation.Status); // untouched
        _repository.Verify(r => r.UpdateAsync(It.IsAny<Delegation>()), Times.Never);
    }

    [Fact]
    public async Task RevokeAsync_UnknownId_Fails()
    {
        _repository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>())).ReturnsAsync((Delegation?)null);

        var result = await _service.RevokeAsync(Guid.NewGuid(), DelegatorId);

        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task RevokeAsync_AlreadyRevoked_IsIdempotentSuccess()
    {
        var delegation = new Delegation(
            DelegatorId, DelegateId, "grant", DelegationScope.CreateEscrow,
            DateTime.UtcNow.AddHours(2), authorizationVersion: 7);
        delegation.Revoke();
        _repository.Setup(r => r.GetByIdAsync(delegation.Id)).ReturnsAsync(delegation);

        var result = await _service.RevokeAsync(delegation.Id, DelegatorId);

        Assert.True(result.IsSuccess);
        _eventBus.Verify(b => b.PublishAsync(It.IsAny<DelegationService.DelegationEventMessage>(),
            It.IsAny<CancellationToken>()), Times.Never); // no duplicate event
    }

    /// <summary>
    /// Test 16 (mid-flight revoke, service half): a delegation that VALIDATED a
    /// created transaction can be revoked afterwards — new operations using it fail
    /// immediately, while the already-created transaction is untouched (its own
    /// state machine governs it; the entity carries inert creation-only stamps,
    /// covered in TransactionSponsorshipTests).
    /// </summary>
    [Fact]
    public async Task RevokeMidFlight_BlocksNewOperations_HistoryUnaffected()
    {
        SetupValidationActor();
        SetupSponsorLookup();

        // Transaction #1 is created while the delegation is active — the chain passes.
        var delegation = NewActiveDelegation();
        _repository.Setup(r => r.GetActiveAsync(SponsorId, DelegateId, It.IsAny<DateTime?>()))
            .ReturnsAsync(delegation);

        var before = await _service.ValidateForOperationAsync(NewValidationCommand());
        Assert.True(before.IsSuccess); // Transaction #1 authorized

        // ── Bob revokes mid-flight (§14) ──
        _repository.Setup(r => r.GetByIdAsync(delegation.Id)).ReturnsAsync(delegation);
        var revoke = await _service.RevokeAsync(delegation.Id, SponsorId);
        Assert.True(revoke.IsSuccess);

        // The active lookup now returns nothing → Alice cannot create Transaction #2.
        _repository.Setup(r => r.GetActiveAsync(SponsorId, DelegateId, It.IsAny<DateTime?>()))
            .ReturnsAsync((Delegation?)null);
        _repository.Setup(r => r.GetGrantedByAsync(SponsorId))
            .ReturnsAsync(new List<Delegation> { delegation });

        var after = await _service.ValidateForOperationAsync(NewValidationCommand());
        Assert.True(after.IsFailure);
        Assert.Contains("revoked", after.Error);

        // Transaction #1 (already created) is governed by its own state machine —
        // the delegation object is the only thing that changed.
        Assert.Equal(DelegationStatus.Revoked, delegation.Status);
    }

    // ── listings (§16 management surface) ────────────────────────────────

    [Fact]
    public async Task GetGrantedAsync_MapsDelegateUserInfo()
    {
        SetupDelegator();
        var delegation = new Delegation(
            DelegatorId, DelegateId, "grant", DelegationScope.CreateEscrowLink,
            DateTime.UtcNow.AddHours(2), authorizationVersion: 7);
        _repository.Setup(r => r.GetGrantedByAsync(DelegatorId)).ReturnsAsync([delegation]);
        _userManager.Setup(m => m.FindByIdAsync(DelegateId.ToString()))
            .ReturnsAsync(NewUser(DelegateId, "delegate"));

        var result = await _service.GetGrantedAsync(DelegatorId);

        Assert.True(result.IsSuccess);
        var row = Assert.Single(result.Value!);
        Assert.Equal(DelegateId, row.DelegateUserId);
        Assert.Equal("delegate", row.DelegateUsername);
    }

    [Fact]
    public async Task GetReceivedAsync_MapsDelegatorUserInfo()
    {
        var delegateUser = NewUser(DelegateId, "delegate");
        _userManager.Setup(m => m.FindByIdAsync(DelegateId.ToString())).ReturnsAsync(delegateUser);
        var delegation = new Delegation(
            DelegatorId, DelegateId, "grant", DelegationScope.CreateEscrowLink,
            DateTime.UtcNow.AddHours(2), authorizationVersion: 7);
        _repository.Setup(r => r.GetReceivedByAsync(DelegateId)).ReturnsAsync([delegation]);

        var result = await _service.GetReceivedAsync(DelegateId);

        Assert.True(result.IsSuccess);
        var row = Assert.Single(result.Value!);
        Assert.Equal(DelegatorId, row.DelegatorUserId);
    }

    // ── D-2: §18 validation chain (roadmap D-2; Tests 7-op-half, 8, 9, 10, 15) ──

    private void SetupValidationActor() =>
        _userManager.Setup(m => m.FindByIdAsync(DelegateId.ToString()))
            .ReturnsAsync(NewUser(DelegateId, "delegate"));

    private void SetupSponsorLookup(int credentialVersion = 7)
    {
        var sponsor = NewUser(SponsorId, "sponsor");
        sponsor.EscrowIdentityId = _validSponsorPublicId; // the public ID the command targets
        sponsor.CredentialVersion = credentialVersion;
        _userManager.Setup(m => m.Users)
            .Returns(new TestAsyncEnumerable<ApplicationUser>(new List<ApplicationUser> { sponsor }));
    }

    private static Delegation NewActiveDelegation(DelegationScope scope = DelegationScope.UseReputation,
        int authorizationVersion = 7) => new(
        SponsorId, DelegateId, "sponsor my shop orders", scope,
        DateTime.UtcNow.AddHours(4), authorizationVersion);

    private DelegationService.ValidateForOperationCommand NewValidationCommand() =>
        new(DelegateId, _validSponsorPublicId, DelegationScope.UseReputation);

    [Fact]
    public async Task ValidateForOperationAsync_HappyPath_ReturnsValidatedDelegation()
    {
        // Test 7's "Alice performs an in-scope operation" half: a valid, active,
        // correctly-scoped, unrevoked, version-current delegation passes the §18 chain.
        SetupValidationActor();
        SetupSponsorLookup();
        var delegation = NewActiveDelegation();
        _repository.Setup(r => r.GetActiveAsync(SponsorId, DelegateId, It.IsAny<DateTime?>()))
            .ReturnsAsync(delegation);

        var result = await _service.ValidateForOperationAsync(NewValidationCommand());

        Assert.True(result.IsSuccess);
        Assert.Equal(delegation.Id, result.Value!.Delegation.Id);
        Assert.Equal(SponsorId, result.Value.SponsorUserId);
        Assert.Equal(7, result.Value.SponsorCredentialVersion);
    }

    [Fact]
    public async Task ValidateForOperationAsync_NoDelegation_Fails()
    {
        // Test 8: Alice attempts to use Bob's reputation without Bob's authorization.
        SetupValidationActor();
        SetupSponsorLookup();
        _repository.Setup(r => r.GetActiveAsync(SponsorId, DelegateId, It.IsAny<DateTime?>()))
            .ReturnsAsync((Delegation?)null);
        _repository.Setup(r => r.GetGrantedByAsync(SponsorId)).ReturnsAsync([]);

        var result = await _service.ValidateForOperationAsync(NewValidationCommand());

        Assert.False(result.IsSuccess);
        Assert.Contains("has not delegated", result.Error);
    }

    [Fact]
    public async Task ValidateForOperationAsync_ExpiredDelegation_FailsAndPersistsLazyExpiry()
    {
        // Test 9: Bob delegates to Alice, the delegation expires, Alice attempts to use it.
        // The row is still marked Active (the sweep hasn't run) — §33 lazy expiry on read
        // expires it here and persists the transition.
        SetupValidationActor();
        SetupSponsorLookup();
        _repository.Setup(r => r.GetActiveAsync(SponsorId, DelegateId, It.IsAny<DateTime?>()))
            .ReturnsAsync((Delegation?)null);
        var dueRow = new Delegation(
            SponsorId, DelegateId, "sponsor my shop orders", DelegationScope.UseReputation,
            DateTime.UtcNow.AddSeconds(-1), authorizationVersion: 7,
            testSeedAllowPastExpiry: true); // Status=Active with a passed window
        _repository.Setup(r => r.GetGrantedByAsync(SponsorId)).ReturnsAsync([dueRow]);

        var result = await _service.ValidateForOperationAsync(NewValidationCommand());

        Assert.False(result.IsSuccess);
        Assert.Contains("expired", result.Error);
        Assert.Equal(DelegationStatus.Expired, dueRow.Status); // lazy expiry applied
        _repository.Verify(r => r.UpdateAsync(dueRow), Times.Once); // persisted
    }

    [Fact]
    public async Task ValidateForOperationAsync_RevokedDelegation_Fails()
    {
        // Test 10: Bob delegates to Alice, Bob revokes, Alice attempts to use it — rejected.
        SetupValidationActor();
        SetupSponsorLookup();
        _repository.Setup(r => r.GetActiveAsync(SponsorId, DelegateId, It.IsAny<DateTime?>()))
            .ReturnsAsync((Delegation?)null);
        var revoked = NewActiveDelegation();
        revoked.Revoke();
        _repository.Setup(r => r.GetGrantedByAsync(SponsorId)).ReturnsAsync([revoked]);

        var result = await _service.ValidateForOperationAsync(NewValidationCommand());

        Assert.False(result.IsSuccess);
        Assert.Contains("revoked", result.Error);
    }

    [Fact]
    public async Task ValidateForOperationAsync_ScopeViolation_Fails()
    {
        // Test 15: Bob grants CREATE_ESCROW_LINK only; Alice attempts an operation
        // requiring USE_REPUTATION — rejected even though the delegation is active,
        // unexpired, and unrevoked.
        SetupValidationActor();
        SetupSponsorLookup();
        var delegation = NewActiveDelegation(scope: DelegationScope.CreateEscrowLink);
        _repository.Setup(r => r.GetActiveAsync(SponsorId, DelegateId, It.IsAny<DateTime?>()))
            .ReturnsAsync(delegation);

        var result = await _service.ValidateForOperationAsync(NewValidationCommand());

        Assert.False(result.IsSuccess);
        Assert.Contains("scope", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ValidateForOperationAsync_StaleAuthorizationVersion_Fails()
    {
        // Test 11 delegation half: the sponsor rotated (CredentialVersion 7 → 8), so a
        // delegation minted under version 7 can no longer authorize NEW operations (§7.2/§30).
        SetupValidationActor();
        SetupSponsorLookup(credentialVersion: 8);
        var delegation = NewActiveDelegation(authorizationVersion: 7);
        _repository.Setup(r => r.GetActiveAsync(SponsorId, DelegateId, It.IsAny<DateTime?>()))
            .ReturnsAsync(delegation);

        var result = await _service.ValidateForOperationAsync(NewValidationCommand());

        Assert.False(result.IsSuccess);
        Assert.Contains("rotation", result.Error);
    }

    [Fact]
    public async Task ValidateForOperationAsync_SponsorResolvedByPublicId_NotSubmittedId()
    {
        // §25: the client submits the sponsor's PUBLIC Escrow ID; the server resolves the
        // internal account. The chain must be validated against the resolved sponsor.
        SetupValidationActor();
        SetupSponsorLookup();
        var delegation = NewActiveDelegation();
        _repository.Setup(r => r.GetActiveAsync(SponsorId, DelegateId, It.IsAny<DateTime?>()))
            .ReturnsAsync(delegation);

        var result = await _service.ValidateForOperationAsync(NewValidationCommand());

        Assert.True(result.IsSuccess);
        _repository.Verify(r => r.GetActiveAsync(SponsorId, DelegateId, It.IsAny<DateTime?>()), Times.Once);
    }

    [Fact]
    public async Task ValidateForOperationAsync_MalformedSponsorId_Fails()
    {
        SetupValidationActor();

        var result = await _service.ValidateForOperationAsync(
            NewValidationCommand() with { SponsorPublicId = "not-an-escrow-id" });

        Assert.False(result.IsSuccess);
        Assert.Contains("Invalid sponsor Escrow ID", result.Error);
        _repository.Verify(r => r.GetActiveAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<DateTime?>()), Times.Never);
    }

    [Fact]
    public async Task ValidateForOperationAsync_UnknownSponsor_Fails()
    {
        SetupValidationActor();
        _userManager.Setup(m => m.Users)
            .Returns(new TestAsyncEnumerable<ApplicationUser>(new List<ApplicationUser>()));

        var result = await _service.ValidateForOperationAsync(NewValidationCommand());

        Assert.False(result.IsSuccess);
        Assert.Contains("No account found for the sponsor", result.Error);
    }

    [Fact]
    public async Task ValidateForOperationAsync_SelfSponsorship_Fails()
    {
        // A user cannot sponsor their own transaction — delegations are always to someone
        // else (§11 self-delegation rejection carries into validation).
        var delegateUser = NewUser(DelegateId, "delegate");
        delegateUser.EscrowIdentityId = _validSponsorPublicId; // the sponsor public ID IS the delegate's own
        _userManager.Setup(m => m.FindByIdAsync(DelegateId.ToString())).ReturnsAsync(delegateUser);
        _userManager.Setup(m => m.Users)
            .Returns(new TestAsyncEnumerable<ApplicationUser>(new List<ApplicationUser> { delegateUser }));

        var result = await _service.ValidateForOperationAsync(NewValidationCommand());

        Assert.False(result.IsSuccess);
        Assert.Contains("cannot sponsor", result.Error);
    }

    [Fact]
    public async Task ValidateForOperationAsync_DelegateAccountNotFound_Fails()
    {
        _userManager.Setup(m => m.FindByIdAsync(DelegateId.ToString()))
            .ReturnsAsync((ApplicationUser?)null);

        var result = await _service.ValidateForOperationAsync(NewValidationCommand());

        Assert.False(result.IsSuccess);
        Assert.Contains("Authenticated account not found", result.Error);
    }

    // ── test plumbing ────────────────────────────────────────────────────

    private static Mock<DelegationRepository> NewRepositoryMock()
    {
        var ctx = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        return new Mock<DelegationRepository>(ctx);
    }

    private static Mock<UserManager<ApplicationUser>> MockUserManager()
    {
        var store = new Mock<IUserStore<ApplicationUser>>();
        return new Mock<UserManager<ApplicationUser>>(
            store.Object,
            Mock.Of<IOptions<IdentityOptions>>(),
            Mock.Of<IPasswordHasher<ApplicationUser>>(),
            new List<IUserValidator<ApplicationUser>>(),
            new List<IPasswordValidator<ApplicationUser>>(),
            Mock.Of<ILookupNormalizer>(),
            Mock.Of<IdentityErrorDescriber>(),
            Mock.Of<IServiceProvider>(),
            Mock.Of<ILogger<UserManager<ApplicationUser>>>());
    }
}
