using PayGuard.Shared.Enums;
using PayGuard.Shared.Extensions;

namespace PayGuard.Dispute.Application;

/// <summary>Command to open a new dispute on a transaction.</summary>
public record OpenDisputeCommand(Guid TransactionId, Guid OpenedBy, string Reason);
/// <summary>Command to add evidence (file URL) to an existing dispute.</summary>
public record AddEvidenceCommand(Guid DisputeId, Guid UploadedBy, string FileUrl, string? Description);
/// <summary>Command to escalate a dispute to "Under Review" status for admin attention.</summary>
public record EscalateDisputeCommand(Guid DisputeId, Guid EscalatedBy, string? Notes);
/// <summary>Command for an admin to resolve a dispute with a final resolution.</summary>
public record ResolveDisputeCommand(Guid DisputeId, Guid ResolvedBy, string Resolution, string? AdminNotes);
/// <summary>Command for an admin to dismiss a dispute with a reason.</summary>
public record DismissDisputeCommand(Guid DisputeId, Guid DismissedBy, string Reason, string? AdminNotes);

/// <summary>Complete dispute information including status, resolution, and evidence.</summary>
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

/// <summary>Evidence attached to a dispute, including file URL and upload metadata.</summary>
public record DisputeEvidenceResult(
    Guid Id,
    Guid UploadedBy,
    string FileUrl,
    string? Description,
    DateTime UploadedAt);

/// <summary>Service for managing the full dispute resolution lifecycle.</summary>
public interface IDisputeService
{
    Task<Result<DisputeResult>> OpenDisputeAsync(OpenDisputeCommand command);
    Task<Result<DisputeResult>> GetDisputeAsync(Guid id);
    Task<Result<IReadOnlyList<DisputeResult>>> GetDisputesByUserAsync(Guid userId);
    Task<Result<IReadOnlyList<DisputeResult>>> GetDisputesByTransactionAsync(Guid transactionId);
    Task<Result<IReadOnlyList<DisputeResult>>> GetDisputesByStatusAsync(DisputeStatus status);
    Task<Result<DisputeEvidenceResult>> AddEvidenceAsync(AddEvidenceCommand command);
    Task<Result<DisputeResult>> EscalateDisputeAsync(EscalateDisputeCommand command);
    Task<Result<DisputeResult>> ResolveDisputeAsync(ResolveDisputeCommand command);
    Task<Result<DisputeResult>> DismissDisputeAsync(DismissDisputeCommand command);
}
