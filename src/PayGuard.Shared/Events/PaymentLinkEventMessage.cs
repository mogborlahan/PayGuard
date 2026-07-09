namespace PayGuard.Shared.Events;

/// <summary>
/// Event message published to RabbitMQ for payment link lifecycle events.
/// Routing key: payment-link.{eventType} (e.g., payment-link.created, payment-link.paid).
/// Shared between PayGuard.Payments (publishes) and PayGuard.Escrow (routes).
/// </summary>
public record PaymentLinkEventMessage(
    Guid LinkId,
    Guid SellerUserId,
    Guid? BuyerUserId,
    Guid? TransactionId,
    decimal Amount,
    string Currency,
    decimal TotalFee,
    string EventType,
    string Status,
    DateTime Timestamp);
