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

    /// <summary>
    /// The date when this document expires (e.g., 1 year after verification).
    /// Null for documents that have not been verified or have no expiry.
    /// </summary>
    public DateTime? ExpiresAt { get; private set; }

    /// <summary>
    /// The date when this document was actually marked as expired by the expiry background service.
    /// </summary>
    public DateTime? ExpiredAt { get; private set; }

    /// <summary>
    /// When a user resubmits a rejected document, the new document references
    /// the old one via this ID for audit trail purposes.
    /// </summary>
    public Guid? PreviousVersionId { get; private set; }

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

    /// <summary>
    /// Creates a new KYCDocument as a resubmission of a rejected document.
    /// The old document remains in the database for audit purposes.
    /// </summary>
    public KYCDocument(Guid userId, DocumentType documentType, string fileUrl, Guid previousVersionId)
        : this(userId, documentType, fileUrl)
    {
        PreviousVersionId = previousVersionId;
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

    /// <summary>
    /// Marks this document as expired (called by KycDocumentExpiryService).
    /// </summary>
    public void MarkExpired()
    {
        Status = KYCStatus.Expired;
        ExpiredAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Sets the expiry date for this document (typically set when document is verified).
    /// </summary>
    public void SetExpiryDate(DateTime expiresAt)
    {
        ExpiresAt = expiresAt;
    }
}
