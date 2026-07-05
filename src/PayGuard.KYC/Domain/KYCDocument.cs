using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;

namespace PayGuard.KYC.Domain;

public class KYCDocument : BaseEntity
{
    public Guid UserId { get; private set; }
    public DocumentType DocumentType { get; private set; }
    public string FileUrl { get; private set; }
    public KYCStatus Status { get; private set; }
    public Guid? ReviewedBy { get; private set; }
    public DateTime? ReviewedAt { get; private set; }
    public string? RejectionReason { get; private set; }
    public string? Notes { get; private set; }

    private KYCDocument()
    {
        FileUrl = string.Empty;
    }

    public KYCDocument(Guid userId, DocumentType documentType, string fileUrl)
    {
        UserId = userId;
        DocumentType = documentType;
        FileUrl = fileUrl;
        Status = KYCStatus.Pending;
    }

    public void Approve(Guid reviewerId, string? notes = null)
    {
        Status = KYCStatus.Verified;
        ReviewedBy = reviewerId;
        ReviewedAt = DateTime.UtcNow;
        Notes = notes;
        UpdatedAt = DateTime.UtcNow;
    }

    public void Reject(Guid reviewerId, string reason, string? notes = null)
    {
        Status = KYCStatus.Rejected;
        ReviewedBy = reviewerId;
        ReviewedAt = DateTime.UtcNow;
        RejectionReason = reason;
        Notes = notes;
        UpdatedAt = DateTime.UtcNow;
    }
}
