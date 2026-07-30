namespace PayGuard.Escrow.Application;

public record CreateTransactionCommand(
    Guid BuyerId,
    Guid SellerId,
    decimal Amount,
    string Currency,
    string Description,
    int TimelineDays);

public record ReassignBuyerCommand(
    Guid TransactionId,
    Guid NewBuyerId,
    Guid ActorId,
    string Reason);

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
    DateTime? ReleasedAt)
{
    // User IDs — populated by the repository/Map method
    public Guid BuyerId { get; init; }
    public Guid SellerId { get; init; }

    // User info — populated by controller after fetching from Identity
    public string? BuyerName { get; init; }
    public string? SellerName { get; init; }
    public decimal BuyerTrustScore { get; init; }
    public decimal SellerTrustScore { get; init; }

    /// <summary>
    /// Display-friendly status that accounts for delivery state.
    /// Shows "Dispatched" when a delivery record exists (status is Funded/InProgress
    /// with a delivery that has been submitted). Falls back to raw Status otherwise.
    /// </summary>
    public string DisplayStatus { get; init; } = string.Empty;

    // Delivery info — populated when a delivery record exists
    public string? RiderName { get; init; }
    public string? RiderPhone { get; init; }
};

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
    IReadOnlyList<EventResult> Events)
{
    // User info — populated by controller after fetching from Identity
    public string? SellerName { get; init; }
    public string? SellerPhone { get; init; }
    public decimal SellerTrustScore { get; init; }
    public string? BuyerName { get; init; }
    public string? BuyerPhone { get; init; }
    public decimal BuyerTrustScore { get; init; }

    /// <summary>
    /// Display-friendly status that accounts for delivery state.
    /// Shows "Dispatched" when a delivery record exists (status is Funded/InProgress
    /// with a delivery that has been submitted). Falls back to raw Status otherwise.
    /// </summary>
    public string DisplayStatus { get; init; } = string.Empty;
};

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

// ── Delivery / Return Commands ──────────────────────────────────────

public record SubmitDispatchCommand(
    Guid TransactionId,
    Guid SellerId,
    string DispatchType,
    string RiderOrBusName,
    string RiderOrBusPhone,
    string? PickupStationName,
    string? PickupStationAddress,
    string? FormalCourierName,
    string? FormalCourierTrackingCode,
    string? HandoffPhotoUrl,
    DateTime? HandoffPhotoTakenAt,
    bool InformalAcknowledged = false);

public record ConfirmDeliveryByPinCommand(
    Guid TransactionId,
    Guid BuyerId,
    string Pin);

public record PingStillWaitingCommand(
    Guid TransactionId,
    Guid BuyerId);

public record InitiateReturnCommand(
    Guid TransactionId,
    Guid DisputeId,
    Guid ActorId,
    string FaultParty,
    string CostResponsibility,
    DateTime ReturnDeadline);

public record SubmitReturnDispatchCommand(
    Guid TransactionId,
    Guid BuyerId,
    string RiderOrBusName,
    string RiderOrBusPhone,
    string? PickupStationName,
    string HandoffPhotoUrl,
    DateTime HandoffPhotoTakenAt);

public record ConfirmReturnReceiptByPinCommand(
    Guid TransactionId,
    Guid SellerId,
    string Pin);

public record DisputeReturnConditionCommand(
    Guid TransactionId,
    Guid SellerId);

// ── Delivery / Return Result DTOs ───────────────────────────────────

public record DeliveryRecordResult(
    Guid Id,
    Guid TransactionId,
    string Status,
    string DispatchType,
    string RiderOrBusName,
    string RiderOrBusPhone,
    string? PickupStationName,
    string? PickupStationAddress,
    string? FormalCourierName,
    string? FormalCourierTrackingCode,
    string? HandoffPhotoUrl,
    DateTime? HandoffPhotoTakenAt,
    DateTime DispatchedAt,
    DateTime? ConfirmedAt,
    int StillWaitingPingCount,
    DateTime? LastStillWaitingPing,
    int PinAttemptCount,
    bool FlaggedForReview,
    string? FlaggedReviewReason,
    DateTime CreatedAt);

public record ReturnRecordResult(
    Guid Id,
    Guid TransactionId,
    Guid DisputeId,
    string Status,
    string FaultParty,
    string CostResponsibility,
    DateTime ReturnDeadline,
    string? RiderOrBusName,
    string? RiderOrBusPhone,
    string? PickupStationName,
    string? HandoffPhotoUrl,
    DateTime? DispatchedAt,
    DateTime? ConfirmedAt,
    bool SellerDisputedCondition,
    DateTime CreatedAt);

public record RiderReputationResult(
    Guid Id,
    string PhoneNumber,
    int TotalDeliveriesCount,
    int DisputedDeliveriesCount,
    decimal DisputeRatio,
    DateTime? LastUsedAt);

// ── IVR-Based Delivery Commands ─────────────────────────────────────

/// <summary>
/// Seller triggers an outbound IVR call to the rider for dispatch confirmation.
/// </summary>
public record TriggerDispatchCallCommand(
    Guid TransactionId,
    Guid SellerId);

/// <summary>
/// Buyer triggers an inbound IVR call for delivery confirmation by the rider.
/// </summary>
public record TriggerDeliveryCallCommand(
    Guid TransactionId,
    Guid BuyerId);

/// <summary>
/// Verifies DTMF digits entered during an IVR call (for both dispatch and delivery legs).
/// </summary>
public record VerifyIvrDtmfCommand(
    string CallSid,
    string DtmfDigits,
    bool IsDispatchLeg);

/// <summary>
/// Reissues a locked delivery record with a new PIN code.
/// </summary>
public record ReissueDeliveryCommand(
    Guid TransactionId,
    Guid ActorId);

// ── IVR DTOs ───────────────────────────────────────────────────────-

/// <summary>
/// Result of dispatching the IVR call to the rider.
/// </summary>
public record DispatchIvrResult(
    string CallSid,
    string RiderPhone,
    string SellerPin,
    int DtmfTimeoutSeconds);

/// <summary>
/// Result of the delivery IVR call.
/// </summary>
public record DeliveryIvrInitResult(
    string CallSid,
    string RiderPhone);

/// <summary>
/// Result of a DTMF verification attempt.
/// </summary>
public record DtmfVerificationResult(
    bool IsMatch,
    bool IsDeliveryLocked,
    string Message,
    int AttemptsRemaining);

/// <summary>
/// Result of reissuing a locked delivery.
/// </summary>
public record ReissueDeliveryResult(
    bool Success,
    string? SellerPin,
    string? BuyerPin,
    string Message);

// ── Extended Delivery Record Result with IVR fields ─────────────────

public record DeliveryRecordDetailResult(
    Guid Id,
    Guid TransactionId,
    string Status,
    string DispatchType,
    string RiderOrBusName,
    string RiderOrBusPhone,
    string? PickupStationName,
    string? PickupStationAddress,
    string? FormalCourierName,
    string? FormalCourierTrackingCode,
    string? HandoffPhotoUrl,
    DateTime? HandoffPhotoTakenAt,
    DateTime DispatchedAt,
    DateTime? ConfirmedAt,
    int StillWaitingPingCount,
    DateTime? LastStillWaitingPing,
    int PinAttemptCount,
    bool FlaggedForReview,
    string? FlaggedReviewReason,
    DateTime CreatedAt,
    // IVR-specific fields
    string? FullCodeHash,
    string? SellerPin,
    string? BuyerPin,
    int DispatchAttemptCount,
    int DeliveryAttemptCount,
    string? DispatchCallSid,
    string? DeliveryCallSid,
    string? DispatchCallRecordingUrl,
    string? DeliveryCallRecordingUrl,
    DateTime? DispatchConfirmedAt,
    string? LockedReason,
    int ReissueCount,
    bool HasReissueAvailable);
