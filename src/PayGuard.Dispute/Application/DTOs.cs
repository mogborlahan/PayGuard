using PayGuard.Shared.Enums;

namespace PayGuard.Dispute.Application;

public record OpenDisputeCommand(
    Guid TransactionId,
    Guid OpenedBy,
    string Reason,
    Guid? DisputeId = null);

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
    DisputeSeverity Severity,
    FaultParty FaultParty,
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
    IReadOnlyList<DisputeEvidenceResult> Evidence,
    IReadOnlyList<DisputeMessageResult> Messages,
    string? Severity = null,
    string? FaultParty = null);

public record DisputeEvidenceResult(
    Guid Id,
    Guid UploadedBy,
    string FileUrl,
    string? Description,
    DateTime UploadedAt);

#region Dispute Messages

/// <summary>Command to add a message to a dispute thread.</summary>
public record AddMessageCommand(
    Guid DisputeId,
    Guid SenderId,
    string Message,
    bool IsAdminMessage = false);

/// <summary>A message within a dispute thread.</summary>
public record DisputeMessageResult(
    Guid Id,
    Guid SenderId,
    string Message,
    bool IsAdminMessage,
    DateTime CreatedAt);

#endregion
