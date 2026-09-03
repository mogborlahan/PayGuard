using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;

namespace PayGuard.Dispute.Domain;

public class Dispute : BaseEntity
{
    public Guid TransactionId { get; private set; }
    public Guid OpenedBy { get; private set; }
    public string Reason { get; private set; }
    public DisputeStatus Status { get; private set; }
    public Guid? ResolvedBy { get; private set; }
    public DateTime? ResolvedAt { get; private set; }
    public string? Resolution { get; private set; }
    public string? AdminNotes { get; private set; }

    // ── Trust Score Integration (§4) ────────────────────────────────
    /// <summary>Severity classification set at resolve time. Required by the scoring engine.</summary>
    public DisputeSeverity? Severity { get; private set; }

    /// <summary>Which party was found at fault. Required by the scoring engine.</summary>
    public FaultParty? FaultParty { get; private set; }

    private readonly List<DisputeEvidence> _evidence = [];
    public IReadOnlyCollection<DisputeEvidence> Evidence => _evidence.AsReadOnly();

    private readonly List<DisputeMessage> _messages = [];
    public IReadOnlyCollection<DisputeMessage> Messages => _messages.AsReadOnly();

    private Dispute()
    {
        Reason = string.Empty;
    }

    public Dispute(Guid transactionId, Guid openedBy, string reason)
    {
        TransactionId = transactionId;
        OpenedBy = openedBy;
        Reason = reason;
        Status = DisputeStatus.Open;
    }

    /// <summary>
    /// Creates a dispute with an explicit id. Used when the escrow module opens a
    /// dispute first (stamping the id on the transaction) and then persists the
    /// supporting Dispute record here, so the transaction's DisputeId always points
    /// at a real row in the Dispute module (admin + seller lists read this table).
    /// </summary>
    public Dispute(Guid id, Guid transactionId, Guid openedBy, string reason)
        : base(id)
    {
        TransactionId = transactionId;
        OpenedBy = openedBy;
        Reason = reason;
        Status = DisputeStatus.Open;
    }

    public void AddEvidence(Guid uploadedBy, string fileUrl, string? description = null)
    {
        if (Status is DisputeStatus.Resolved or DisputeStatus.Dismissed)
            throw new InvalidOperationException(
                $"Cannot add evidence to a dispute that is already {Status}");

        _evidence.Add(new DisputeEvidence(Id, uploadedBy, fileUrl, description));
        UpdatedAt = DateTime.UtcNow;
    }

    public void Escalate(Guid escalatedBy, string? notes = null)
    {
        if (Status != DisputeStatus.Open)
            throw new InvalidOperationException(
                $"Cannot escalate a dispute in status {Status}; only Open disputes can be escalated");

        Status = DisputeStatus.UnderReview;
        AdminNotes = notes;
        UpdatedAt = DateTime.UtcNow;
    }

    public void Resolve(Guid resolvedBy, string resolution, DisputeSeverity severity, FaultParty faultParty, string? notes = null)
    {
        if (Status is not (DisputeStatus.Open or DisputeStatus.UnderReview))
            throw new InvalidOperationException(
                $"Cannot resolve a dispute in status {Status}");

        Status = DisputeStatus.Resolved;
        ResolvedBy = resolvedBy;
        ResolvedAt = DateTime.UtcNow;
        Resolution = resolution;
        Severity = severity;
        FaultParty = faultParty;
        AdminNotes = notes;
        UpdatedAt = DateTime.UtcNow;
    }

    public void Dismiss(Guid dismissedBy, string reason, string? notes = null)
    {
        if (Status is not (DisputeStatus.Open or DisputeStatus.UnderReview))
            throw new InvalidOperationException(
                $"Cannot dismiss a dispute in status {Status}");

        Status = DisputeStatus.Dismissed;
        ResolvedBy = dismissedBy;
        ResolvedAt = DateTime.UtcNow;
        Resolution = reason;
        AdminNotes = notes;
        UpdatedAt = DateTime.UtcNow;
    }
}
