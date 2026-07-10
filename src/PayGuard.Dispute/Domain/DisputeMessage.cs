using PayGuard.Shared.Abstractions;

namespace PayGuard.Dispute.Domain;

/// <summary>
/// A message within a dispute thread. Allows dispute participants and admins
/// to communicate asynchronously. Messages are immutable after creation.
/// </summary>
public class DisputeMessage : BaseEntity
{
    public Guid DisputeId { get; private set; }
    public Guid SenderId { get; private set; }
    public string Message { get; private set; }
    /// <summary>True if the sender is an admin (vs. a dispute participant).</summary>
    public bool IsAdminMessage { get; private set; }

    private DisputeMessage()
    {
        Message = string.Empty;
    }

    public DisputeMessage(Guid disputeId, Guid senderId, string message, bool isAdminMessage = false)
    {
        DisputeId = disputeId;
        SenderId = senderId;
        Message = message;
        IsAdminMessage = isAdminMessage;
    }
}
