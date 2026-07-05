namespace PayGuard.Escrow.Application;

public record CreateTransactionCommand(
    Guid BuyerId,
    Guid SellerId,
    decimal Amount,
    string Currency,
    string Description,
    int TimelineDays);

public record FundTransactionCommand(Guid TransactionId, Guid BuyerId);

public record StartDeliveryCommand(Guid TransactionId, Guid SellerId);

public record ConfirmDeliveryCommand(Guid TransactionId, Guid BuyerId);

public record ReleaseFundsCommand(Guid TransactionId, Guid ActorId, string SettlementRef);

public record CancelTransactionCommand(Guid TransactionId, Guid ActorId, string Reason);

public record RefundTransactionCommand(Guid TransactionId, Guid ActorId, string Reason);

public record DisputeTransactionCommand(Guid TransactionId, Guid ActorId, Guid DisputeId);

public record ResolveDisputeForSellerCommand(Guid TransactionId, Guid DisputeId, Guid ActorId, string SettlementRef);

public record ResolveDisputeForBuyerCommand(Guid TransactionId, Guid DisputeId, Guid ActorId, string Reason);

public record TransactionResult(
    Guid Id,
    string Reference,
    string Status,
    decimal Amount,
    string Currency,
    string Description,
    DateTime CreatedAt,
    DateTime? FundedAt,
    DateTime? DeliveredAt,
    DateTime? ReleasedAt);

public record TransactionDetailResult(
    Guid Id,
    string Reference,
    string Status,
    decimal Amount,
    string Currency,
    string Description,
    int TimelineDays,
    Guid BuyerId,
    Guid SellerId,
    DateTime CreatedAt,
    DateTime? FundedAt,
    DateTime? DeliveredAt,
    DateTime? ReleasedAt,
    DateTime? CancelledAt,
    DateTime? RefundedAt,
    Guid? DisputeId,
    IReadOnlyList<EventResult> Events);

public record EventResult(
    Guid Id,
    string FromStatus,
    string ToStatus,
    Guid ActorId,
    string? Reason,
    DateTime CreatedAt);

/// <summary>
/// Result of a fraud check, parsed from the F# fraud detection engine.
/// </summary>
public record FraudCheckResult(
    int Score,
    string Level,
    IReadOnlyList<string> Flags,
    string RecommendedAction)
{
    /// <summary>
    /// Returns true if the recommended action should block the transaction
    /// (Critical → Block, High → ManualReview requires intervention).
    /// </summary>
    public bool IsBlocking => RecommendedAction is "Block" or "ManualReview";
}
