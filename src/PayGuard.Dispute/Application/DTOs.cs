namespace PayGuard.Dispute.Application;

public record OpenDisputeCommand(
    Guid TransactionId,
    Guid OpenedBy,
    string Reason);

public record AddEvidenceCommand(
    Guid DisputeId,
    Guid UploadedBy,
    string FileUrl,
    string? Description);

public record EscalateDisputeCommand(
    Guid DisputeId,
    Guid EscalatedBy,
    string? Notes);

public record ResolveDisputeCommand(
    Guid DisputeId,
    Guid ResolvedBy,
    string Resolution,
    string? AdminNotes);

public record DismissDisputeCommand(
    Guid DisputeId,
    Guid DismissedBy,
    string Reason,
    string? AdminNotes);

public record DisputeResult(
    Guid Id,
    Guid TransactionId,
    string Status,
    string Reason,
    Guid OpenedBy,
    DateTime CreatedAt,
    Guid? ResolvedBy,
    DateTime? ResolvedAt,
    string? Resolution,
    string? AdminNotes,
    IReadOnlyList<DisputeEvidenceResult> Evidence);

public record DisputeEvidenceResult(
    Guid Id,
    Guid UploadedBy,
    string FileUrl,
    string? Description,
    DateTime UploadedAt);
