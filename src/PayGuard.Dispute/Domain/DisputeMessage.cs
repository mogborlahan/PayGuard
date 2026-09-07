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

    /// <summary>Sender classification: USER, ADMIN or SYSTEM (system lifecycle events).</summary>
    public string SenderRole { get; private set; }

    /// <summary>True if moderation flagged the message (off-platform contact / profanity).</summary>
    public bool Flagged { get; private set; }

    /// <summary>Comma-separated moderation reasons, e.g. POSSIBLE_OFF_PLATFORM_CONTACT.</summary>
    public string? FlaggedReason { get; private set; }

    private DisputeMessage()
    {
        Message = string.Empty;
        SenderRole = "USER";
    }

    public DisputeMessage(Guid disputeId, Guid senderId, string message, bool isAdminMessage = false,
        string senderRole = "USER", bool flagged = false, string? flaggedReason = null)
    {
        DisputeId = disputeId;
        SenderId = senderId;
        Message = message;
        IsAdminMessage = isAdminMessage;
        SenderRole = string.IsNullOrWhiteSpace(senderRole) ? "USER" : senderRole;
        Flagged = flagged;
        FlaggedReason = flaggedReason;
    }
}
