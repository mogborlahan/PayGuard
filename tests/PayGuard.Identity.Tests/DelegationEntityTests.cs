using PayGuard.Identity.Domain;
using Xunit;

namespace PayGuard.Identity.Tests;

/// <summary>
/// D-0 (EscrowID_Hardening roadmap): unit tests for the Delegation aggregate's
/// domain rules (spec §10–§15). Persistence behavior is covered by the Postgres
/// round-trip tests in <see cref="DelegationPersistenceTests"/>.
/// </summary>
public class DelegationEntityTests
{
    private static readonly Guid Delegator = Guid.NewGuid();
    private static readonly Guid Delegate = Guid.NewGuid();

    private static Delegation NewDelegation(
        DelegationScope scope = DelegationScope.UseReputation,
        DateTime? expiresAt = null,
        bool allowRedelegation = false,
        Guid? parentDelegationId = null,
        int authorizationVersion = 3) =>
        new(Delegator, Delegate, "Vouching for a marketplace transaction", scope,
            expiresAt ?? DateTime.UtcNow.AddHours(2), authorizationVersion,
            allowRedelegation, parentDelegationId,
            testSeedAllowPastExpiry: expiresAt is not null && expiresAt <= DateTime.UtcNow);

    // ── Issuance guards (§10–§12) ──────────────────────────────────────────

    [Fact]
    public void Constructor_SelfDelegation_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new Delegation(Delegator, Delegator, "self", DelegationScope.UseReputation, DateTime.UtcNow.AddHours(1), 1));
    }

    [Fact]
    public void Constructor_EmptyPurpose_Throws()
    {
        // §11 — a delegation must be explicit; a purposeless grant is not auditable.
        Assert.Throws<ArgumentException>(() =>
            new Delegation(Delegator, Delegate, "   ", DelegationScope.UseReputation, DateTime.UtcNow.AddHours(1), 1));
    }

    [Fact]
    public void Constructor_NoScope_Throws()
    {
        // §12 — grant the minimum authority required; zero authority is not a grant.
        Assert.Throws<ArgumentException>(() =>
            new Delegation(Delegator, Delegate, "purpose", DelegationScope.None, DateTime.UtcNow.AddHours(1), 1));
    }

    [Fact]
    public void Constructor_PastExpiry_Throws()
    {
        Assert.Throws<ArgumentException>(() =>
            new Delegation(Delegator, Delegate, "purpose", DelegationScope.UseReputation, DateTime.UtcNow.AddMinutes(-1), 1));
    }

    [Fact]
    public void Constructor_Defaults_AreHardened()
    {
        var d = NewDelegation();

        // §15: non-transitive by default.
        Assert.False(d.AllowRedelegation);
        // §10/§31: direct grants have no parent.
        Assert.Null(d.ParentDelegationId);
        Assert.Equal(DelegationStatus.Active, d.Status);
        Assert.Null(d.RevokedAt);
    }

    // ── Scope checks (§12, Test 15 groundwork) ─────────────────────────────

    [Fact]
    public void GrantsScope_CombinedScopes_FlagSemantics()
    {
        var d = NewDelegation(scope: DelegationScope.CreateEscrow | DelegationScope.CreateEscrowLink);

        Assert.True(d.GrantsScope(DelegationScope.CreateEscrow));
        Assert.True(d.GrantsScope(DelegationScope.CreateEscrowLink));
        Assert.False(d.GrantsScope(DelegationScope.UseReputation)); // Test 15 groundwork
        Assert.False(d.GrantsScope(DelegationScope.SpecificCounterparty));
    }

    [Fact]
    public void GrantsScope_None_IsNeverGranted()
    {
        var d = NewDelegation(scope: DelegationScope.UseReputation);
        Assert.False(d.GrantsScope(DelegationScope.None));
    }

    // ── Expiry (§13) ───────────────────────────────────────────────────────

    [Fact]
    public void IsExpired_ActiveWithinWindow_False()
    {
        var d = NewDelegation(expiresAt: DateTime.UtcNow.AddMinutes(5));
        Assert.False(d.IsExpired());
        Assert.True(d.IsActive());
    }

    [Fact]
    public void ExpireIfDue_TransitionsToExpired_AndIsIdempotent()
    {
        var d = NewDelegation(expiresAt: DateTime.UtcNow.AddSeconds(-1));

        Assert.True(d.ExpireIfDue());
        Assert.Equal(DelegationStatus.Expired, d.Status);
        Assert.False(d.IsActive());

        // Idempotent: second call is a no-op.
        Assert.False(d.ExpireIfDue());
        Assert.Equal(DelegationStatus.Expired, d.Status);
    }

    [Fact]
    public void ExpiredDelegation_DoesNotAuthorizeNewOperations()
    {
        var d = NewDelegation(expiresAt: DateTime.UtcNow.AddSeconds(-1));
        d.ExpireIfDue();

        // §13 — all operations NEWLY relying on it must fail. A stale Active status
        // alone is insufficient; callers check IsActive().
        Assert.False(d.IsActive());
    }

    // ── Revocation (§14) ───────────────────────────────────────────────────

    [Fact]
    public void Revoke_SetsStatusAndTimestamp()
    {
        var d = NewDelegation();
        d.Revoke();

        Assert.Equal(DelegationStatus.Revoked, d.Status);
        Assert.NotNull(d.RevokedAt);
        Assert.False(d.IsActive());
    }

    [Fact]
    public void Revoke_IsIdempotent_AndPreservesFirstRevocationTime()
    {
        var d = NewDelegation();
        d.Revoke();
        var firstRevokedAt = d.RevokedAt;
        d.Revoke();

        Assert.Equal(DelegationStatus.Revoked, d.Status);
        Assert.Equal(firstRevokedAt, d.RevokedAt);
    }

    [Fact]
    public void Revoke_AnExpiredDelegation_IsANoop()
    {
        var d = NewDelegation(expiresAt: DateTime.UtcNow.AddSeconds(-1));
        d.ExpireIfDue();
        d.Revoke();

        Assert.Equal(DelegationStatus.Expired, d.Status);
        Assert.Null(d.RevokedAt);
    }

    // ── Rotation staleness (§7.2/§30) ──────────────────────────────────────

    [Fact]
    public void IsStaleForVersion_OlderVersion_IsStale()
    {
        var d = NewDelegation(authorizationVersion: 3);

        Assert.True(d.IsStaleForVersion(4));  // delegator rotated to 4
        Assert.False(d.IsStaleForVersion(3)); // same version
    }

    // ── Re-delegation bounds (§15) ─────────────────────────────────────────

    [Fact]
    public void CanParentRedelegation_WhenNotExplicitlyAllowed_False()
    {
        var d = NewDelegation(allowRedelegation: false);
        Assert.False(d.CanParentRedelegation(DelegationScope.UseReputation, d.ExpiresAt));
    }

    [Fact]
    public void CanParentRedelegation_ScopeWithinBounds_True()
    {
        var d = NewDelegation(
            scope: DelegationScope.CreateEscrow | DelegationScope.UseReputation,
            allowRedelegation: true);

        var subset = DelegationScope.UseReputation;
        Assert.True(d.CanParentRedelegation(subset, d.ExpiresAt));
    }

    [Fact]
    public void CanParentRedelegation_ScopeExceedsParent_False()
    {
        // Test 18 groundwork: re-delegating scope {A, B} + C beyond the parent is rejected.
        var d = NewDelegation(scope: DelegationScope.CreateEscrow, allowRedelegation: true);

        var superset = DelegationScope.CreateEscrow | DelegationScope.UseReputation;
        Assert.False(d.CanParentRedelegation(superset, d.ExpiresAt));
    }

    [Fact]
    public void CanParentRedelegation_ExpiryExceedsParent_False()
    {
        // Test 18 groundwork: re-delegating beyond the parent's expiry is rejected.
        var d = NewDelegation(allowRedelegation: true);
        Assert.False(d.CanParentRedelegation(DelegationScope.UseReputation, d.ExpiresAt.AddMinutes(1)));
    }

    [Fact]
    public void CanParentRedelegation_RevokedParent_False()
    {
        var d = NewDelegation(allowRedelegation: true);
        d.Revoke();

        Assert.False(d.CanParentRedelegation(DelegationScope.UseReputation, d.ExpiresAt));
    }
}
