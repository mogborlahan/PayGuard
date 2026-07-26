using PayGuard.Shared.Enums;

namespace PayGuard.Dispute.Domain;

/// <summary>
/// Bridges the dispute-resolution outcome to the trust score engine.
/// Records which party was at fault, the severity classification, and whether
/// the penalty has been applied to the user's score (guards against double-application).
/// </summary>
public class DisputeFaultLink
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid DisputeId { get; set; }
    public Dispute Dispute { get; set; } = null!;
    public Guid UserId { get; set; }
    public FaultParty FaultParty { get; set; }
    public DisputeSeverity Severity { get; set; }
    public DateTime ResolutionDate { get; set; }
    public bool AppliedToScore { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
