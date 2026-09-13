using Microsoft.EntityFrameworkCore;
using PayGuard.Identity.Domain;

namespace PayGuard.Identity.Infrastructure;

/// <summary>
/// Persistence for delegations (EscrowID_Hardening spec §10/§31, roadmap D-0).
/// Query helpers cover the three access paths later sprints build on:
/// the §18 validation chain (D-2), §15 cascade revocation (D-5), and lazy expiry (D-2/D-4).
/// </summary>
public class DelegationRepository
{
    private readonly IdentityDbContext _context;

    public DelegationRepository(IdentityDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// Persists a new delegation. Uniqueness is not enforced on (delegator, delegate) —
    /// a delegator may hold several scoped grants to the same delegate; the §16
    /// concurrent-active cap is the issuing service's governance concern (D-1).
    /// </summary>
    public virtual async Task AddAsync(Delegation delegation)
    {
        await _context.Delegations.AddAsync(delegation);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// The §18 validation-chain lookup: the active delegation from delegator to
    /// delegate. When multiple exist (e.g. different scopes), the longest-lived active
    /// match wins deterministically. Returns null when none exists — "no delegation"
    /// (Test 8). Expired/revoked rows are not returned; callers may load them
    /// separately via GetByIdAsync for precise error messaging (Tests 9/10).
    /// </summary>
    public virtual async Task<Delegation?> GetActiveAsync(
        Guid delegatorUserId, Guid delegateUserId, DateTime? asOf = null)
    {
        var now = asOf ?? DateTime.UtcNow;
        return await _context.Delegations
            .Where(d => d.DelegatorUserId == delegatorUserId
                        && d.DelegateUserId == delegateUserId
                        && d.Status == DelegationStatus.Active
                        && d.ExpiresAt > now)
            .OrderByDescending(d => d.ExpiresAt)
            .FirstOrDefaultAsync();
    }

    /// <summary>All delegations platform-wide, newest first (admin inspection, G-2).</summary>
    public virtual async Task<IReadOnlyList<Delegation>> GetAllAsync() =>
        await _context.Delegations
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync();

    /// <summary>All delegations a user has GRANTED, newest first (§16 cap checks, management UI).</summary>
    public virtual async Task<IReadOnlyList<Delegation>> GetGrantedByAsync(Guid delegatorUserId) =>
        await _context.Delegations
            .Where(d => d.DelegatorUserId == delegatorUserId)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync();

    /// <summary>All delegations a user has RECEIVED, newest first (management UI).</summary>
    public virtual async Task<IReadOnlyList<Delegation>> GetReceivedByAsync(Guid delegateUserId) =>
        await _context.Delegations
            .Where(d => d.DelegateUserId == delegateUserId)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync();

    /// <summary>
    /// Every delegation directly derived from the given parent (§15/D-5). Cascade
    /// revocation walks this repeatedly (BFS) to invalidate the whole re-delegation
    /// subtree when the root is revoked.
    /// </summary>
    public virtual async Task<IReadOnlyList<Delegation>> GetChildrenAsync(Guid parentDelegationId) =>
        await _context.Delegations
            .Where(d => d.ParentDelegationId == parentDelegationId)
            .ToListAsync();

    public virtual async Task<Delegation?> GetByIdAsync(Guid id) =>
        await _context.Delegations.FirstOrDefaultAsync(d => d.Id == id);

    /// <summary>
    /// Lazy-expiry sweep: transitions every still-Active delegation past its window to
    /// Expired (§13). Called opportunistically; individual reads also expire lazily
    /// via <see cref="Delegation.ExpireIfDue"/>. Returns the number expired.
    /// </summary>
    public virtual async Task<int> ExpireDueAsync(DateTime? asOf = null)
    {
        var now = asOf ?? DateTime.UtcNow;
        return await _context.Delegations
            .Where(d => d.Status == DelegationStatus.Active && d.ExpiresAt <= now)
            .ExecuteUpdateAsync(s => s
                .SetProperty(d => d.Status, DelegationStatus.Expired)
                .SetProperty(d => d.UpdatedAt, now));
    }

    /// <summary>Persists status changes (revoke/cascade/lazy-expiry on a tracked entity).</summary>
    public virtual async Task UpdateAsync(Delegation delegation)
    {
        _context.Delegations.Update(delegation);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// §28 audit-detail helper: returns delegations that were Active and have now
    /// passed their expiry window (i.e. what ExpireDueAsync just flipped to Expired).
    /// The bulk update in ExpireDueAsync bypasses the change tracker, so the sweep
    /// caller re-queries to capture what just expired for the audit trail.
    /// </summary>
    public virtual async Task<IReadOnlyList<Delegation>> GetRecentlyExpiredDelegations(DateTime? asOf = null)
    {
        var now = asOf ?? DateTime.UtcNow;
        return await _context.Delegations
            .Where(d => d.Status == DelegationStatus.Expired && d.ExpiresAt <= now && d.ExpiresAt > now.AddMinutes(-5))
            .OrderByDescending(d => d.ExpiresAt)
            .ToListAsync();
    }
}
