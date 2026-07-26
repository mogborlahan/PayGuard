using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;

namespace PayGuard.Admin.Domain;

/// <summary>
/// Aspect of the system that can be overridden via break-glass access.
/// </summary>
public enum BreakGlassAspect
{
    Registration = 0,
    Transactions = 1,
    Withdrawals = 2,
    KycVendor = 3,
    PaymentVendor = 4,
    IvrVendor = 5,
    LockdownOverride = 6,
    All = 99
}

/// <summary>
/// Status of a break-glass access session.
/// </summary>
public enum BreakGlassStatus
{
    Active = 0,
    Expired = 1,
    Revoked = 2
}

/// <summary>
/// Represents an emergency break-glass access session.
/// When normal controls (lockdown, adapter health checks, maker-checker thresholds)
/// are blocking critical operations, a SuperAdmin can activate break-glass to
/// temporarily bypass those controls for a specific aspect of the system.
/// All break-glass activations are:
/// - Time-limited (auto-expire after configured duration, default 60 minutes)
/// - Thoroughly audited (every action logged)
/// - Notified to all SuperAdmins in real-time
/// - Automatically revoked after expiry
/// </summary>
public class BreakGlassAccess : BaseEntity
{
    /// <summary>The admin who activated break-glass.</summary>
    public Guid RequestedBy { get; private set; }

    /// <summary>The aspect of the system being overridden.</summary>
    public BreakGlassAspect Aspect { get; private set; }

    /// <summary>Justification for the break-glass activation.</summary>
    public string Reason { get; private set; }

    /// <summary>Current status of this session.</summary>
    public BreakGlassStatus Status { get; private set; }

    /// <summary>When the break-glass access expires (auto-expiry).</summary>
    public DateTime ExpiresAt { get; private set; }

    /// <summary>If revoked, who revoked it.</summary>
    public Guid? RevokedBy { get; private set; }

    /// <summary>If revoked, the reason for revocation.</summary>
    public string? RevocationReason { get; private set; }

    /// <summary>When the session was revoked/expired.</summary>
    public DateTime? ResolvedAt { get; private set; }

    /// <summary>If true, this activation is a test/drill (no actual bypass).</summary>
    public bool IsDrill { get; private set; }

    private BreakGlassAccess()
    {
        Reason = string.Empty;
    }

    public BreakGlassAccess(
        Guid requestedBy,
        BreakGlassAspect aspect,
        string reason,
        int durationMinutes = 60,
        bool isDrill = false)
    {
        RequestedBy = requestedBy;
        Aspect = aspect;
        Reason = reason;
        Status = BreakGlassStatus.Active;
        ExpiresAt = DateTime.UtcNow.AddMinutes(Math.Clamp(durationMinutes, 15, 480));
        IsDrill = isDrill;
    }

    /// <summary>
    /// Revokes this break-glass session before its natural expiry.
    /// </summary>
    public Result Revoke(Guid revokedBy, string reason)
    {
        if (Status != BreakGlassStatus.Active)
            return Result.Failure($"Cannot revoke a break-glass session with status '{Status}'.");

        Status = BreakGlassStatus.Revoked;
        RevokedBy = revokedBy;
        RevocationReason = reason;
        ResolvedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
        return Result.Success();
    }

    /// <summary>
    /// Marks this session as expired (called by background service or on access check).
    /// </summary>
    public Result Expire()
    {
        if (Status != BreakGlassStatus.Active)
            return Result.Failure($"Cannot expire a break-glass session with status '{Status}'.");

        Status = BreakGlassStatus.Expired;
        ResolvedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
        return Result.Success();
    }

    /// <summary>
    /// Checks if this session is still active (not expired and not revoked).
    /// </summary>
    public bool IsActive() =>
        Status == BreakGlassStatus.Active && DateTime.UtcNow < ExpiresAt;
}
