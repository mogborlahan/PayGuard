namespace PayGuard.KYC.Application;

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

public record SubmitDocumentCommand(
    Guid UserId,
    string DocumentType,
    string FileUrl);

public record ReviewDocumentCommand(
    Guid DocumentId,
    Guid ReviewerId,
    bool Approved,
    string? RejectionReason,
    string? Notes);
