using PayGuard.Shared.Extensions;

namespace PayGuard.KYC.Application;

/// <summary>Result containing KYC document information including review status.</summary>
public record KycDocumentResult(
    Guid Id,
    Guid UserId,
    string DocumentType,
    string FileUrl,
    string Status,
    DateTime UploadedAt,
    Guid? ReviewedBy,
    DateTime? ReviewedAt,
    string? RejectionReason,
    string? Notes);

/// <summary>Command to submit a new KYC document for verification.</summary>
public record SubmitDocumentCommand(
    Guid UserId,
    string DocumentType,
    string FileUrl);

/// <summary>Command for an admin to approve or reject a KYC document.</summary>
public record ReviewDocumentCommand(
    Guid DocumentId,
    Guid ReviewerId,
    bool Approved,
    string? RejectionReason,
    string? Notes);

/// <summary>Service for KYC document submission, review, and status management.</summary>
public interface IKYCService
{
    Task<Result<KycDocumentResult>> SubmitDocumentAsync(SubmitDocumentCommand command);
    Task<Result<IReadOnlyList<KycDocumentResult>>> GetUserDocumentsAsync(Guid userId);
    Task<Result<KycDocumentResult>> ReviewDocumentAsync(ReviewDocumentCommand command);
    Task<Result<IReadOnlyList<KycDocumentResult>>> GetPendingReviewsAsync();
}
