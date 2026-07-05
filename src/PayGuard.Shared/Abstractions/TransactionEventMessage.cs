namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Standard event message payload published to RabbitMQ whenever an escrow
/// transaction transitions to a new state. Consumers (e.g., notification
/// service, audit service, reporting) subscribe to transaction.* routing keys.
/// </summary>
public record TransactionEventMessage(
    Guid TransactionId,
    string Reference,
    string EventType,
    string FromStatus,
    string ToStatus,
    decimal Amount,
    string Currency,
    Guid ActorId,
    string? Reason,
    DateTime OccurredAt)
{
    /// <summary>Optional fraud detection score (0-100). Null if not checked.</summary>
    public int? FraudScore { get; init; }

    /// <summary>Optional fraud risk level (Low, Medium, High, Critical). Null if not checked.</summary>
    public string? FraudLevel { get; init; }

    /// <summary>Optional recommended action from fraud check (Allow, RequireAdditionalVerification, ManualReview, Block).</summary>
    public string? FraudAction { get; init; }
};
