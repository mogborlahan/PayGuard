using PayGuard.Shared.Abstractions;

namespace PayGuard.Dispute.Domain;

public class DisputeEvidence : BaseEntity
{
    public Guid DisputeId { get; private set; }
    public Guid UploadedBy { get; private set; }
    public string FileUrl { get; private set; }
    public string? Description { get; private set; }

    /// <summary>SHA-256 of the file content, computed at upload time.</summary>
    public string? FileHash { get; private set; }

    private DisputeEvidence()
    {
        FileUrl = string.Empty;
    }

    public DisputeEvidence(Guid disputeId, Guid uploadedBy, string fileUrl, string? description = null, string? fileHash = null)
    {
        DisputeId = disputeId;
        UploadedBy = uploadedBy;
        FileUrl = fileUrl;
        Description = description;
        FileHash = fileHash;
    }
}
