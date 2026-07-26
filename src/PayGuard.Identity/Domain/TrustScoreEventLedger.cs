using PayGuard.Shared.Enums;

namespace PayGuard.Identity.Domain;

/// <summary>
/// Append-only event ledger for trust score changes. Source of truth — never mutated.
/// Every score change has an entry here, enabling full reconstructability and appeals.
/// </summary>
public class TrustScoreEventLedger
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public ApplicationUser User { get; set; } = null!;
    public TrustScoreEventType EventType { get; set; }

    /// <summary>Unrounded delta before any cap (e.g., tier-drop cap absorbed some of it).</summary>
    public decimal RawScoreDelta { get; set; }

    /// <summary>Delta after caps were applied. What actually changed the score.</summary>
    public decimal AppliedScoreDelta { get; set; }

    /// <summary>The running standing score AFTER this event was applied (clamped 0-100).</summary>
    public int RunningStandingScoreAfter { get; set; }

    /// <summary>The displayed tier AFTER this event.</summary>
    public StandingTier RunningDisplayedTierAfter { get; set; }

    /// <summary>Severity of the dispute event, if applicable.</summary>
    public DisputeSeverity? DisputeSeverity { get; set; }

    /// <summary>Related transaction, if applicable.</summary>
    public Guid? RelatedTransactionId { get; set; }

    /// <summary>Related dispute, if applicable.</summary>
    public Guid? RelatedDisputeId { get; set; }

    /// <summary>Which scoring config version was active when this event was recorded.</summary>
    public Guid ScoringConfigVersionId { get; set; }

    /// <summary>Admin actor who made a manual adjustment, if applicable.</summary>
    public Guid? AdminActorId { get; set; }

    /// <summary>Human-readable explanation — powers the change log UI.</summary>
    public string ReasonText { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
