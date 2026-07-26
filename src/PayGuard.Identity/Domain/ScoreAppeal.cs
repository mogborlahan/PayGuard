using PayGuard.Shared.Enums;

namespace PayGuard.Identity.Domain;

/// <summary>
/// A user appeal against a trust score change (e.g., a dispute-resolved-against-user event).
/// Ledger events of type DISPUTE_RESOLVED_AGAINST_USER or MANUAL_ADMIN_ADJUSTMENT are appealable.
/// Admin reviews and either grants (compensating ledger entry) or denies the appeal.
/// </summary>
public class ScoreAppeal
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public ApplicationUser User { get; set; } = null!;

    /// <summary>The ledger event being appealed.</summary>
    public Guid RelatedEventId { get; set; }
    public TrustScoreEventLedger RelatedEvent { get; set; } = null!;

    /// <summary>Current status of the appeal.</summary>
    public ScoreAppealStatus Status { get; set; } = ScoreAppealStatus.Open;

    /// <summary>User's explanation for why the score change should be reversed.</summary>
    public string UserStatement { get; set; } = string.Empty;

    /// <summary>Admin review notes.</summary>
    public string? AdminNotes { get; set; }

    /// <summary>Admin who resolved the appeal (granted or denied).</summary>
    public Guid? ResolvedBy { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedAt { get; set; }
}
