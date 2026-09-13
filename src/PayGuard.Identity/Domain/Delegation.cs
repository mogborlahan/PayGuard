namespace PayGuard.Identity.Domain;

/// <summary>
/// Explicit, scoped grant of authority from one user (the delegator — e.g. a highly
/// trusted user) to another (the delegate), permitting the delegate to perform the
/// scoped operations in relation to the delegator's authority or reputation
/// (EscrowID_Hardening spec §9–§16, §31).
///
/// Security invariants enforced here and by callers:
/// - A delegation is created ONLY through an authenticated action by the delegator (§11) —
///   knowing a user's ID, escrow ID, username, or reputation never creates one.
/// - Scope is the minimum authority required (§12); any operation outside the scope
///   MUST be rejected even while the delegation is otherwise active (§12, Test 15).
/// - Non-transitive by default (§15): <see cref="AllowRedelegation"/> defaults to false;
///   when true, any re-delegation's scope must be a strict subset of this delegation's
///   scope and its expiry must not exceed this delegation's, and revoking this
///   delegation cascades to all descendants (D-5).
/// - Expiration and revocation govern NEW operations only; already-created transactions
///   remain governed by their own state machine (§13/§14 historical-validity clauses).
/// - Authorization is versioned: a delegation is stamped with the delegator's
///   <c>CredentialVersion</c> at issuance; rotation invalidates delegations under
///   older versions for new operations (§7, §30).
/// </summary>
public class Delegation
{
    /// <summary>Stable identifier — the §19 audit chain references this delegation by Id.</summary>
    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>The trusted user granting the authority (reputation owner).</summary>
    public Guid DelegatorUserId { get; private set; }

    /// <summary>The user receiving the permission.</summary>
    public Guid DelegateUserId { get; private set; }

    /// <summary>Why the permission exists (free-form, for audit and display).</summary>
    public string Purpose { get; private set; }

    /// <summary>Exactly what the delegate may do (see <see cref="DelegationScope"/>).</summary>
    public DelegationScope Scope { get; private set; }

    /// <summary>
    /// Whether the delegate may further delegate the granted authority (§15).
    /// Defaults to false — delegation MUST NOT be transitive unless explicitly granted,
    /// and any re-delegation is strictly bounded by this delegation's scope and expiry.
    /// </summary>
    public bool AllowRedelegation { get; private set; }

    /// <summary>
    /// Non-null when this delegation was created via re-delegation, pointing at the
    /// parent delegation whose scope/expiry bound it and whose revocation cascades
    /// to it (§15, §31). Null for direct delegator→delegate grants.
    /// </summary>
    public Guid? ParentDelegationId { get; private set; }

    /// <summary>
    /// The delegator's <c>CredentialVersion</c> at issuance (§10). Emergency rotation
    /// invalidates delegations stamped with a version older than the delegator's
    /// current version for NEW operations (§30).
    /// </summary>
    public int AuthorizationVersion { get; private set; }

    public DelegationStatus Status { get; private set; }
    public DateTime CreatedAt { get; private set; }

    /// <summary>Maximum lifetime — after this the delegation no longer authorizes NEW operations (§13).</summary>
    public DateTime ExpiresAt { get; private set; }

    /// <summary>Set on emergency/manual revocation by the delegator (§14). Null while active.</summary>
    public DateTime? RevokedAt { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    private Delegation()
    {
        Purpose = string.Empty;
    }

    /// <summary>
    /// Creates a delegation. Validity rules enforced at the boundary (spec §10–§13):
    /// self-delegation, empty purpose, missing scopes, and past expiries are rejected.
    /// Expiry ceiling / concurrency caps / step-up auth are issuance-governance concerns
    /// (§16) enforced by the issuing service, not the entity.
    /// </summary>
    public Delegation(
        Guid delegatorUserId,
        Guid delegateUserId,
        string purpose,
        DelegationScope scope,
        DateTime expiresAt,
        int authorizationVersion,
        bool allowRedelegation = false,
        Guid? parentDelegationId = null,
        bool testSeedAllowPastExpiry = false)
    {
        if (delegatorUserId == Guid.Empty || delegateUserId == Guid.Empty)
            throw new ArgumentException("Delegator and delegate user IDs are required");
        if (delegatorUserId == delegateUserId)
            throw new ArgumentException("A user cannot delegate authority to themselves");
        if (string.IsNullOrWhiteSpace(purpose))
            throw new ArgumentException("A delegation requires a stated purpose (§11)");
        if (scope == DelegationScope.None)
            throw new ArgumentException("A delegation requires at least one scope (§12) — grant the minimum authority required");
        if (expiresAt <= DateTime.UtcNow && !testSeedAllowPastExpiry)
            throw new ArgumentException("A delegation must expire in the future (§13)");

        DelegatorUserId = delegatorUserId;
        DelegateUserId = delegateUserId;
        Purpose = purpose.Trim();
        Scope = scope;
        AllowRedelegation = allowRedelegation;
        ParentDelegationId = parentDelegationId;
        AuthorizationVersion = Math.Max(authorizationVersion, 1);
        Status = DelegationStatus.Active;
        CreatedAt = DateTime.UtcNow;
        ExpiresAt = expiresAt;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>The delegation is usable for NEW operations (lazy expiry applied by callers).</summary>
    public bool IsActive(DateTime? asOf = null) =>
        Status == DelegationStatus.Active && ExpiresAt > (asOf ?? DateTime.UtcNow);

    /// <summary>True when this delegation grants the given scope (§12 scope check).
    /// <see cref="DelegationScope.None"/> is never considered granted — HasFlag(None)
    /// is trivially true for every flags value and would defeat the §12 scope gate.</summary>
    public bool GrantsScope(DelegationScope required) =>
        required != DelegationScope.None && Scope.HasFlag(required);

    /// <summary>True once the delegation's window has passed without revocation (§13).</summary>
    public bool IsExpired(DateTime? asOf = null) =>
        Status == DelegationStatus.Active && ExpiresAt <= (asOf ?? DateTime.UtcNow);

    /// <summary>
    /// True when the delegation was minted under an authorization version older than the
    /// delegator's current version — such a delegation can no longer authorize NEW
    /// operations (§7.2/§30). Already-created transactions are unaffected (§7.4).
    /// </summary>
    public bool IsStaleForVersion(int delegatorCurrentVersion) =>
        AuthorizationVersion < delegatorCurrentVersion;

    /// <summary>
    /// Lazy expiry: transitions an unrevoked delegation whose window has passed to
    /// Expired. Idempotent — callers may invoke on every read (§33 "expire lazily").
    /// </summary>
    public bool ExpireIfDue(DateTime? asOf = null)
    {
        if (!IsExpired(asOf)) return false;
        Status = DelegationStatus.Expired;
        UpdatedAt = DateTime.UtcNow;
        return true;
    }

    /// <summary>
    /// Revokes the delegation (delegator action, §14). Future operations using it fail
    /// immediately; already-created transactions remain governed by their own state
    /// machine (§14 historical-validity default). Idempotent.
    /// </summary>
    public void Revoke()
    {
        if (Status is DelegationStatus.Revoked or DelegationStatus.Expired) return;
        Status = DelegationStatus.Revoked;
        RevokedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// True when this delegation may legally parent a re-delegation with the given
    /// requested scope and expiry (§15): redelegation must be explicitly allowed, the
    /// child's scope must be a subset of this delegation's, and the child's expiry must
    /// not exceed this delegation's.
    /// </summary>
    public bool CanParentRedelegation(DelegationScope requestedScope, DateTime requestedExpiry, DateTime? asOf = null) =>
        AllowRedelegation &&
        IsActive(asOf) &&
        requestedScope != DelegationScope.None &&
        (Scope & requestedScope) == requestedScope &&
        requestedExpiry <= ExpiresAt;
}

/// <summary>
/// What the delegate may do (§12). Flags — a delegation may combine scopes, but
/// issuance SHOULD grant the minimum authority required. Any operation attempted
/// outside the granted scope MUST be rejected even while the delegation is otherwise
/// active, unexpired, and unrevoked (§12, Test 15).
/// </summary>
[Flags]
public enum DelegationScope
{
    /// <summary>No authority. Never valid for issuance (§12).</summary>
    None = 0,

    /// <summary>Create an escrow transaction on behalf of the delegator.</summary>
    CreateEscrow = 1 << 0,

    /// <summary>Create escrow (payment) links using the delegator's standing.</summary>
    CreateEscrowLink = 1 << 1,

    /// <summary>Attach the delegator's reputation to a transaction (sponsorship, §17).</summary>
    UseReputation = 1 << 2,

    /// <summary>Operate only on one specific, pre-agreed transaction.</summary>
    SpecificTransaction = 1 << 3,

    /// <summary>Operate only with one specific counterparty.</summary>
    SpecificCounterparty = 1 << 4,
}

/// <summary>Lifecycle states (§10/§13/§14).</summary>
public enum DelegationStatus
{
    /// <summary>Issued, within its window, not revoked.</summary>
    Active = 0,

    /// <summary>Window passed — can no longer authorize NEW operations (§13).</summary>
    Expired = 1,

    /// <summary>Manually revoked by the delegator — future operations fail (§14).</summary>
    Revoked = 2,
}
