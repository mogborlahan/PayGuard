namespace PayGuard.Shared.Enums;

public enum TransactionStatus
{
    Created = 0,
    AwaitingFunding = 1,
    Funded = 2,
    InProgress = 3,
    Delivered = 4,
    Disputed = 5,
    UnderReview = 6,
    Released = 7,
    Refunded = 8,
    Cancelled = 9,
    // Payout states — funds are being transferred via Paystack Transfer API (§3, §4)
    PayoutInitiated = 10,
    PayoutSettled = 11,
    PayoutFailed = 12
}

public enum DisputeStatus
{
    Open = 0,
    UnderReview = 1,
    Resolved = 2,
    Dismissed = 3,

    /// <summary>Raised to the senior review tier (party appeal or senior routing).</summary>
    Escalated = 4,
    /// <summary>Final outcome of an escalated dispute (terminal, read-only).</summary>
    Finalized = 5
}

/// <summary>
/// How an admin ruling disposes of the escrowed funds. Mirrors the arbitration
/// design's RESOLVED_BUYER / RESOLVED_SELLER / RESOLVED_SPLIT outcomes.
/// </summary>
public enum DisputeResolutionType
{
    /// <summary>Full refund to the buyer.</summary>
    BuyerFull = 0,
    /// <summary>Full release to the seller.</summary>
    SellerFull = 1,
    /// <summary>Partial split between buyer and seller (basis points).</summary>
    Split = 2
}

/// <summary>
/// Status of a physical delivery record for an escrow transaction.
/// The IVR-based flow replaces the app-typed PIN with DTMF phone call verification.
/// </summary>
public enum DeliveryStatus
{
    /// <summary>Awaiting seller to submit dispatch details.</summary>
    AwaitingDispatch = 0,
    /// <summary>Deprecated: Old PIN-based flow. Kept for backward compatibility.</summary>
    DispatchSubmitted = 1,
    /// <summary>Delivery confirmed by buyer (legacy app-typed PIN or new IVR flow).</summary>
    DeliveryConfirmed = 2,
    /// <summary>Grace period expired without confirmation.</summary>
    DeliveryOverdue = 3,
    /// <summary>Delivery disputed during transit.</summary>
    DeliveryDisputed = 4,

    // ── IVR-Based Delivery Flow States ──────────────────────────
    // These states are used when the IVR phone-call DTMF verification flow is active.

    /// <summary>Seller submitted dispatch details; 8-digit PIN split and issued to both parties.</summary>
    DispatchPinIssued = 10,
    /// <summary>Outbound IVR call placed to rider for dispatch confirmation.</summary>
    DispatchCallInProgress = 11,
    /// <summary>Rider entered correct seller PIN via DTMF — dispatch confirmed.</summary>
    DispatchConfirmed = 12,
    /// <summary>Dispatch call failed 3 DTMF attempts — record locked, requires reissue.</summary>
    DispatchLocked = 13,
    /// <summary>Dispatch confirmed; item is in transit to buyer.</summary>
    InTransit = 14,
    /// <summary>Inbound IVR call from rider for delivery confirmation.</summary>
    DeliveryCallInProgress = 15,
    /// <summary>Rider entered correct buyer PIN via DTMF — delivery confirmed.</summary>
    DeliveryLocked = 16,
    /// <summary>
    /// Rider-arrival flow: the buyer acknowledged the rider is here ("Rider is Here") and the
    /// system placed an outbound call to the rider announcing the buyer's delivery code. The
    /// rider reads the code to the buyer in person, who then enters it in the app to confirm.
    /// </summary>
    RiderArrived = 17
}

/// <summary>
/// How the seller dispatched the item — informal rider, bus park dropoff, or formal courier.
/// </summary>
public enum DispatchType
{
    InformalRider = 0,
    BusPark = 1,
    FormalCourier = 2
}

/// <summary>
/// Status of a return record created as part of dispute resolution.
/// </summary>
public enum ReturnStatus
{
    ReturnRequired = 0,
    ReturnDispatchSubmitted = 1,
    ReturnReceiptConfirmed = 2,
    ReturnOverdue = 3,
    ReturnEscalated = 4
}

/// <summary>
/// Which party was at fault in the dispute (used for return cost allocation).
/// </summary>
public enum FaultParty
{
    SellerFault = 0,
    BuyerRemorse = 1,
    Indeterminate = 2
}

/// <summary>
/// Who bears the cost of return shipping.
/// </summary>
public enum CostResponsibility
{
    Seller = 0,
    Buyer = 1,
    Split = 2
}
