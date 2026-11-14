namespace PayGuard.Escrow.Application;

public record CreateTransactionCommand(
    Guid BuyerId,
    Guid SellerId,
    decimal Amount,
    string Currency,
    string Description,
    int TimelineDays,
    decimal DeliveryFee = 0,
    int SellerFeeBps = 100,
    decimal EscrowAmount = 0,
    // Reputation sponsorship (spec §17–§19, roadmap D-3): stamped from the validated
    // delegation, creation-only. The sponsor is NEVER a participant — the response
    // surfaces it as a distinct role (§17).
    Guid? SponsorUserId = null,
    Guid? DelegationId = null,
    Guid? CreatedByUserId = null);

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

    // ── Reputation sponsorship (spec §17, roadmap D-3) ────────────────
    // The sponsor is a DISTINCT role — never a participant. Populated by the
    // repository/Map method (IDs) and the controller (SponsorName, after Identity lookup).
    public Guid? SponsorUserId { get; init; }
    public Guid? DelegationId { get; init; }
    public Guid? CreatedByUserId { get; init; }
    public string? SponsorName { get; init; }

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

    // ── Capability flags (computed server-side) ────────────────────────────
    // Clients consume these instead of hardcoding status lists, so business rules
    // live in one place (the escrow service / F# state machine). Role checks
    // (am I the buyer/seller?) remain a client/auth concern.

    /// <summary>True when no further user action is possible (money-state is final).</summary>
    public bool IsTerminal { get; init; }

    /// <summary>True when the status permits cancellation (Created/AwaitingFunding/Funded).</summary>
    public bool CanCancel { get; init; }

    /// <summary>
    /// True when the status permits opening a dispute — ONLY after a successful delivery
    /// (Delivered). Never shown before the item was dispatched (Funded) or while it is
    /// still in transit (InProgress).
    /// </summary>
    public bool CanDispute { get; init; }

    /// <summary>True when the buyer can fund the escrow (AwaitingFunding).</summary>
    public bool CanFund { get; init; }

    /// <summary>True when the seller can release funds (Delivered).</summary>
    public bool CanRelease { get; init; }

    /// <summary>True when the seller can dispatch the item (Funded).</summary>
    public bool CanDispatch { get; init; }

    /// <summary>
    /// True when the buyer can confirm delivery right now (delivery is in a
    /// confirmable window — DispatchSubmitted, DispatchPinIssued, or RiderArrived).
    /// Mirrors DeliveryRecord.CanConfirmDeliveryNow so list views can show a
    /// Confirm quick action without fetching the delivery record.
    /// </summary>
    public bool CanConfirmDelivery { get; init; }

    // Delivery info — populated when a delivery record exists
    public string? DeliveryStatus { get; init; }
    public string? RiderName { get; init; }
    public string? RiderPhone { get; init; }

    // ── Fee fields (from payment link at creation time) ──────────────
    /// <summary>Delivery fee charged to the buyer (no platform fee applied).</summary>
    public decimal DeliveryFee { get; init; }
    /// <summary>Seller platform fee in basis points (100 = 1%).</summary>
    public int SellerFeeBps { get; init; } = 100;
    /// <summary>Escrow amount (item value) — excludes delivery fee and fees.</summary>
    public decimal EscrowAmount { get; init; }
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
    IReadOnlyList<EventResult> Events,
    decimal DeliveryFee = 0,
    int SellerFeeBps = 100,
    decimal EscrowAmount = 0,
    Guid? SponsorUserId = null,
    Guid? DelegationId = null,
    Guid? CreatedByUserId = null)
{
    // ── Reputation sponsorship (spec §17, roadmap D-3) ────────────────
    // The sponsor is a DISTINCT role — never a participant. SponsorUserId/DelegationId/
    // CreatedByUserId come from the entity (MapDetail); SponsorName is enriched by the
    // controller after an Identity lookup.
    public string? SponsorName { get; init; }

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

    /// <summary>
    /// Payout transfer reference (e.g. Paystack transfer ref) — populated for refunded
    /// and released transactions. Shown on the buyer's detail screen so they can track
    /// a refund back to their bank account.
    /// </summary>
    public string? PayoutTransferRef { get; init; }

    /// <summary>Set once the refund/release payout is confirmed settled by the provider.</summary>
    public DateTime? PayoutSettledAt { get; init; }

    /// <summary>Populated when the refund/release payout was rejected by the provider.</summary>
    public string? PayoutFailedReason { get; init; }

    // ── Capability flags (computed server-side) ────────────────────────────
    // Same contract as TransactionResult — clients never hardcode status lists.
    public bool IsTerminal { get; init; }
    public bool CanCancel { get; init; }

    /// <summary>
    /// True only after a successful delivery (Delivered) — see <see cref="TransactionResult.CanDispute"/>.
    /// </summary>
    public bool CanDispute { get; init; }
    public bool CanFund { get; init; }
    public bool CanRelease { get; init; }
    public bool CanDispatch { get; init; }

    /// <summary>True when the buyer can confirm delivery right now (mirrors CanConfirmDeliveryNow).</summary>
    public bool CanConfirmDelivery { get; init; }

    // Delivery info — populated when a delivery record exists (used by admin ops)
    public string? DeliveryStatus { get; init; }
    public string? RiderName { get; init; }
    public string? RiderPhone { get; init; }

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
    bool InformalAcknowledged = false,
    bool WarningDisplayed = false,
    string? FormalCourierDeliveryType = null);

public record ConfirmDeliveryByPinCommand(
    Guid TransactionId,
    Guid BuyerId,
    string Pin);

public record PingStillWaitingCommand(
    Guid TransactionId,
    Guid BuyerId);

public record LogWarningDisplayedCommand(
    Guid TransactionId,
    Guid UserId,
    string WarningType); // "dispatch" or "delivery"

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
    DateTime HandoffPhotoTakenAt,
    bool WarningDisplayed = false);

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
/// Seller triggers the outbound handoff call to the rider/bus for dispatch confirmation.
/// The call announces the seller's first 6 split digits; the seller enters them in the app.
/// </summary>
public record TriggerDispatchCallCommand(
    Guid TransactionId,
    Guid SellerId);

/// <summary>
/// Buyer taps "Rider is Here" and we arm the leg so the rider can dial the handoff number.
/// Carries no call SID: no call is placed by the buyer's tap (DEC-6 — the delivery leg is inbound).
/// </summary>
public record ArmInboundDeliveryCallCommand(
    Guid TransactionId,
    Guid BuyerId);

/// <summary>
/// A rider-initiated inbound call arrived on the handoff number, identified by its call SID and
/// the caller's own number (ANI).
/// </summary>
/// <param name="CallSid">Provider call identifier, used to correlate the DTMF and status callbacks.</param>
/// <param name="CallerNumber">
/// The ANI as the provider reported it, not yet normalised — the service normalises both sides.
/// Null when the provider reported no caller number, which can never satisfy the binding.
/// </param>
public record HandleInboundRiderCallCommand(
    string CallSid,
    string? CallerNumber);

/// <summary>
/// Verifies DTMF digits entered during an IVR call (for both dispatch and delivery legs).
/// </summary>
public record VerifyIvrDtmfCommand(
    string CallSid,
    string DtmfDigits,
    bool IsDispatchLeg);

/// <summary>
/// Seller confirms the dispatch AFTER the dispatch code was verified (two-step flow):
/// step 1 verifies the code (delivery → DispatchConfirmed), step 2 (this command) completes
/// the dispatch by moving the delivery to InTransit. The confirmation button only appears
/// after a successful code verification.
/// </summary>
public record ConfirmDispatchCommand(
    Guid TransactionId,
    Guid SellerId);

/// <summary>
/// Buyer verifies the rider-announced delivery code WITHOUT completing the delivery
/// (two-step flow): a successful verification moves the delivery to DeliveryConfirmed,
/// after which the app reveals the "Package Received" button that completes the handoff.
/// </summary>
public record VerifyDeliveryCodeCommand(
    Guid TransactionId,
    Guid BuyerId,
    string Code,
    bool CompleteDeliveryOnMatch = false);

public record VerifySellerDispatchCodeCommand(
    Guid TransactionId,
    Guid SellerId,
    string Code);

public record TriggerRiderArrivalCallCommand(
    Guid TransactionId,
    Guid BuyerId);

public record SubmitInspectionPhotosCommand(
    Guid TransactionId,
    Guid BuyerId,
    string? BeforeOpeningPhotoUrl,
    string? AfterOpeningPhotoUrl,
    bool Agreed = true);

/// <summary>
/// Reissues a locked delivery record with a new PIN code.
/// </summary>
public record ReissueDeliveryCommand(
    Guid TransactionId,
    Guid ActorId);

// ── IVR DTOs ───────────────────────────────────────────────────────-

/// <summary>
/// Result of dispatching the handoff call to the rider.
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
/// Outcome of resolving an inbound rider call against the armed deliveries.
/// </summary>
/// <remarks>
/// <see cref="Accepted"/> is the only value that reveals anything. A rejected call carries the same
/// <see cref="GenericRejectionMessage"/> whether the number matched nothing, matched a delivery that
/// was not armed, or was absent entirely — a caller must not be able to learn which by asking, so
/// those cases are indistinguishable in the response and separated only in the logs.
/// </remarks>
public record InboundRiderCallResult(
    bool Accepted,
    Guid DeliveryRecordId,
    string? CallSid,
    string? AnnouncedCode,
    string Message)
{
    /// <summary>
    /// Spoken to any caller we will not bind. Says nothing about why, and nothing about whether a
    /// delivery exists.
    /// </summary>
    public const string GenericRejectionMessage =
        "This number is not recognised for a delivery handoff. Please contact the buyer.";

    public static InboundRiderCallResult Rejected() =>
        new(false, Guid.Empty, null, null, GenericRejectionMessage);

    /// <param name="deliveryRecordId">The delivery this call is now bound to.</param>
    /// <param name="callSid">Correlates the dialplan's later status callbacks with this call.</param>
    /// <param name="buyerCode">
    /// The buyer's 6-digit half, for the caller to read back. Populated **only** on the bound path,
    /// so an unbound caller is never told a code. The caller reaching this path has already been
    /// proven to be the declared rider by their caller ID, and the code is theirs to hear.
    /// </param>
    public static InboundRiderCallResult BoundTo(Guid deliveryRecordId, string callSid, string buyerCode) =>
        new(true, deliveryRecordId, callSid, buyerCode, "Bound to a delivery awaiting handoff.");
}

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

// ── Dispatch Form Split (DEC-5) ────────────────────────────────────

/// <summary>
/// Opens (or re-opens) the seller's dispatch form, minting the 12-digit split up front so the
/// seller can write their own half onto a slip and into the handoff photo (DEC-5).
/// </summary>
public record OpenDispatchFormCommand(
    Guid TransactionId,
    Guid SellerId);

/// <summary>
/// The seller's own half of the split, plus whether this open replaced a stale one.
/// </summary>
/// <remarks>
/// SECURITY: <see cref="SellerPin"/> is the only code material in this record, and it is the
/// only half the seller is entitled to. The buyer's half is not here and must not be added —
/// the seller is asked to photograph their own six digits, so handing them the other half
/// would collapse the split and let one party complete both legs.
/// </remarks>
public record DispatchFormCodeResult(
    string SellerPin,
    bool Reissued,
    DateTime ExpiresAt,
    string Message);

// ── Extended Delivery Record Result with IVR fields ─────────────────
// Client-facing projection of the delivery record.
//
// SECURITY: `DeliveryRecord.FullCodeHash` (SHA-256 of the full 12-digit split
// code) is deliberately NOT projected here. It is evidence-grade material under
// `docs/System_Specs/Implemented/Dispatch Architecture.txt` §2 and §8 — it stays
// server-side for the audit/dispute path and is never serialized to a client.
//
// The two halves were previously sent to every caller and each client chose which
// one to display. That put the security control — the split — in the client's
// hands, and `Dispatch Architecture.txt` §4/§5.3 treats the split as a server-side
// control, not a display convention. `PinScope` makes the projection party-scoped
// instead, so a tampered or buggy client cannot render the other party's half
// even by asking.
//
// `SellerPin` and `BuyerPin` stay on the DTO rather than becoming two shapes
// because both halves are genuinely non-null in the admin/dispute view, and
// because the mobile client's type is already optional on both. Nulling a half
// needs no client change; introducing a second response type would.

/// <summary>
/// Which halves of the split code a projection may carry.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="Neither"/> is the zero value on purpose. A projection that forgets to
/// declare a scope gets nothing rather than everything, so "I forgot" cannot become
/// "I leaked the code". The enum's ordering is the security posture: adding a new
/// member with a non-zero-ish value would weaken that, so do not.
/// </para>
/// <para>
/// <see cref="Both"/> exists for two callers, and only two: the admin/dispute
/// reviewer, who legitimately needs both halves to investigate a delivery, and the
/// mock IVR scaffolding, which has to enter each party's half to simulate a call.
/// Both are already behind authorization or a mock-only gate. Any third caller
/// should be treated as a bug, not a new use case.
/// </para>
/// </remarks>
public enum PinScope
{
    /// <summary>Project neither half. The fail-closed default.</summary>
    Neither = 0,

    /// <summary>Project only the seller's half.</summary>
    Seller = 1,

    /// <summary>Project only the buyer's half.</summary>
    Buyer = 2,

    /// <summary>Project both halves. Admin/dispute review and mock IVR scaffolding only.</summary>
    Both = 3,
}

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
    // NOTE: FullCodeHash is intentionally absent — see the security note above.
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
    bool HasReissueAvailable,
    // ── Audit evidence (DD-T08) ────────────────────────────────────────────────
    // "Dispatch Architecture.txt" §5.4 requires the anti-phishing warning to be logged
    // with a timestamp; "delivery_and_return_flow.txt" step 1.5 requires the informal
    // acknowledgment to be logged as boolean + timestamp. All four were being persisted
    // (or, for the acknowledgment, persisted already) but none of them were readable
    // through the API, so the evidence existed and could not be inspected.
    bool WarningDisplayed,
    DateTime? WarningDisplayedAt,
    bool InformalAcknowledged,
    DateTime? InformalAcknowledgedAt,
    // The outcome of the most recent dispatch-leg IVR call, as IvrCallResult.ToString().
    //
    // Deliberately NOT a new DispatchCallOutcome enum. IvrCallResult already carries the
    // spec's taxonomy (Match/Mismatch/NoAnswer/Dropped/Timeout, "Dispatch Architecture.txt"
    // line 70) and IvrCallLog is the append-only table that records it for every call.
    // A second enum stored on delivery_record would be a second source of truth for a fact
    // already written down, free to disagree with the call log. Null means "no dispatch call
    // has completed yet" — which is distinct from any of the five outcomes, and is the
    // state a seller is actually in while the call is still ringing.
    string? LatestDispatchCallOutcome,
    DateTime? LatestDispatchCallAt)
{
    public string? FormalCourierDeliveryType { get; init; }
    public string? BeforeOpeningPhotoUrl { get; init; }
    public DateTime? BeforeOpeningPhotoUploadedAt { get; init; }
    public string? AfterOpeningPhotoUrl { get; init; }
    public DateTime? AfterOpeningPhotoUploadedAt { get; init; }
    public bool InspectionNoticeAgreed { get; init; }
    public DateTime? InspectionNoticeAgreedAt { get; init; }
}
