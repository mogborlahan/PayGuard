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
    string? Description,
    string? FileHash = null);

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
    string? AdminNotes,
    DisputeResolutionType? ResolutionType = null,
    int? BuyerBps = null,
    int? SellerBps = null);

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
    string? FaultParty = null,
    DateTime? EvidenceDeadline = null,
    DateTime? SlaDeadline = null,
    Guid? AssignedAdminId = null,
    DateTime? AppealDeadline = null,
    bool Escalated = false,
    bool Appealed = false,
    string? ResolutionType = null,
    int? ResolutionBuyerBps = null,
    int? ResolutionSellerBps = null,
    string? EvidenceMerkleRoot = null);

public record DisputeEvidenceResult(
    Guid Id,
    Guid UploadedBy,
    string FileUrl,
    string? Description,
    DateTime UploadedAt,
    string? FileHash = null);

#region Dispute Messages

/// <summary>Command to add a message to a dispute thread.</summary>
public record AddMessageCommand(
    Guid DisputeId,
    Guid SenderId,
    string Message,
    bool IsAdminMessage = false,
    string SenderRole = "USER",
    bool Flagged = false,
    string? FlaggedReason = null);

/// <summary>A message within a dispute thread.</summary>
public record DisputeMessageResult(
    Guid Id,
    Guid SenderId,
    string Message,
    bool IsAdminMessage,
    DateTime CreatedAt,
    string SenderRole = "USER",
    bool Flagged = false,
    string? FlaggedReason = null);

#endregion
