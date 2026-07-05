using PayGuard.Shared.Abstractions;

namespace PayGuard.Dispute.Domain;

public class DisputeEvidence : BaseEntity
{
    public Guid DisputeId { get; private set; }
    public Guid UploadedBy { get; private set; }
    public string FileUrl { get; private set; }
    public string? Description { get; private set; }

    private DisputeEvidence()
    {
        FileUrl = string.Empty;
    }

    public DisputeEvidence(Guid disputeId, Guid uploadedBy, string fileUrl, string? description = null)
    {
        DisputeId = disputeId;
        UploadedBy = uploadedBy;
        FileUrl = fileUrl;
        Description = description;
    }
}
