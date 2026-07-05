using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;

namespace PayGuard.Dispute.Domain;

public class Dispute : BaseEntity, IAggregateRoot
{
    public Guid TransactionId { get; private set; }
    public Guid OpenedBy { get; private set; }
    public string Reason { get; private set; }
    public DisputeStatus Status { get; private set; }
    public Guid? ResolvedBy { get; private set; }
    public DateTime? ResolvedAt { get; private set; }
    public string? Resolution { get; private set; }
    public string? AdminNotes { get; private set; }

    private readonly List<DisputeEvidence> _evidence = [];
    public IReadOnlyCollection<DisputeEvidence> Evidence => _evidence.AsReadOnly();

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

    public void AddEvidence(Guid uploadedBy, string fileUrl, string? description = null)
    {
        _evidence.Add(new DisputeEvidence(Id, uploadedBy, fileUrl, description));
        UpdatedAt = DateTime.UtcNow;
    }

    public void Escalate(Guid escalatedBy, string? notes = null)
    {
        Status = DisputeStatus.UnderReview;
        AdminNotes = notes;
        UpdatedAt = DateTime.UtcNow;
    }

    public void Resolve(Guid resolvedBy, string resolution, string? notes = null)
    {
        Status = DisputeStatus.Resolved;
        ResolvedBy = resolvedBy;
        ResolvedAt = DateTime.UtcNow;
        Resolution = resolution;
        AdminNotes = notes;
        UpdatedAt = DateTime.UtcNow;
    }

    public void Dismiss(Guid dismissedBy, string reason, string? notes = null)
    {
        Status = DisputeStatus.Dismissed;
        ResolvedBy = dismissedBy;
        ResolvedAt = DateTime.UtcNow;
        Resolution = reason;
        AdminNotes = notes;
        UpdatedAt = DateTime.UtcNow;
    }
}
