using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Domain;

public class TransactionEvent : BaseEntity
{
    public Guid TransactionId { get; private set; }
    public TransactionStatus FromStatus { get; private set; }
    public TransactionStatus ToStatus { get; private set; }
    public Guid ActorId { get; private set; }
    public string? Reason { get; private set; }

    /// <summary>Fraud detection score (0-100) at the time of this event. Null if not checked.</summary>
    public int? FraudScore { get; private set; }

    /// <summary>Fraud risk level (Low, Medium, High, Critical) at the time of this event. Null if not checked.</summary>
    public string? FraudLevel { get; private set; }

    /// <summary>Recommended action from fraud check (Allow, RequireAdditionalVerification, ManualReview, Block).</summary>
    public string? FraudAction { get; private set; }

    private TransactionEvent() { }

    public TransactionEvent(
        Guid transactionId,
        TransactionStatus fromStatus,
        TransactionStatus toStatus,
        Guid actorId,
        string? reason = null,
        int? fraudScore = null,
        string? fraudLevel = null,
        string? fraudAction = null)
    {
        TransactionId = transactionId;
        FromStatus = fromStatus;
        ToStatus = toStatus;
        ActorId = actorId;
        Reason = reason;
        FraudScore = fraudScore;
        FraudLevel = fraudLevel;
        FraudAction = fraudAction;
    }

    /// <summary>Attaches a fraud detection result to this event after creation.</summary>
    public void SetFraudResult(int? score, string? level, string? action)
    {
        FraudScore = score;
        FraudLevel = level;
        FraudAction = action;
        UpdatedAt = DateTime.UtcNow;
    }
}
