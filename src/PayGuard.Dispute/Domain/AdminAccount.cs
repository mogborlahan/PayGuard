namespace PayGuard.Dispute.Domain;

/// <summary>
/// An authenticated dispute-resolution administrator. Drives the senior escalation tier:
/// escalated/appealed disputes can only be proposed and approved by active senior admins,
/// while ordinary disputes admit any active admin. Mirrors the RBAC guard the controller's
/// [Authorize] policy provides, re-validated here at the service layer as defense in depth.
/// </summary>
public class AdminAccount
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Identity-provider user id for this admin.</summary>
    public Guid UserId { get; set; }

    /// <summary>False once the admin is deactivated — ineligible for any ruling.</summary>
    public bool Active { get; set; } = true;

    /// <summary>True if this admin may act on escalated/appealed disputes.</summary>
    public bool IsSenior { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
