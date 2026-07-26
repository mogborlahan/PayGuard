using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Domain;

/// <summary>
/// Tracks the physical delivery of an item in an escrow transaction — from dispatch
/// by the seller to IVR-confirmed receipt by the buyer. Includes handoff photo,
/// rider details, grace-period pings, value-based tiering, and IVR call tracking.
/// 
/// The IVR-based flow replaces the app-typed PIN with DTMF phone call verification:
///   1. Seller submits dispatch → 8-digit PIN split (seller gets first 4, buyer gets last 4)
///   2. Seller triggers outbound call to rider → rider enters seller's 4 digits via DTMF
///   3. At delivery, rider calls toll-free line → enters buyer's 4 digits via DTMF
/// </summary>
public class DeliveryRecord : BaseEntity
{
    /// <summary>The escrow transaction this delivery belongs to.</summary>
    public Guid TransactionId { get; private set; }

    /// <summary>Current delivery status.</summary>
    public DeliveryStatus Status { get; private set; }

    /// <summary>How the item was dispatched (informal rider, bus park, formal courier).</summary>
    public DispatchType DispatchType { get; private set; }

    /// <summary>Name of the rider, bus park contact, or courier driver.</summary>
    public string RiderOrBusName { get; private set; } = string.Empty;

    /// <summary>Phone number of the rider, bus park, or courier driver.</summary>
    public string RiderOrBusPhone { get; private set; } = string.Empty;

    /// <summary>Name of the pickup station (only for bus-park dispatch).</summary>
    public string? PickupStationName { get; private set; }

    /// <summary>Address of the pickup station (only for bus-park dispatch).</summary>
    public string? PickupStationAddress { get; private set; }

    /// <summary>Name of the formal courier company (e.g., DHL, GIG Logistics).</summary>
    public string? FormalCourierName { get; private set; }

    /// <summary>Tracking code from the formal courier.</summary>
    public string? FormalCourierTrackingCode { get; private set; }

    // ── Legacy PIN (kept for backward compatibility) ──────────────────

    /// <summary>6-digit PIN for the buyer to confirm receipt (legacy app-typed flow).</summary>
    public string DeliveryPin { get; private set; } = string.Empty;

    // ── IVR Fields ───────────────────────────────────────────────────

    /// <summary>SHA-256 hash of the full 8-digit IVR code (never stored in plaintext).</summary>
    public string? FullCodeHash { get; private set; }

    /// <summary>First 4 digits of the 8-digit code — shown to seller for dispatch leg.</summary>
    public string? SellerPin { get; private set; }

    /// <summary>Last 4 digits of the 8-digit code — shown to buyer for delivery leg.</summary>
    public string? BuyerPin { get; private set; }

    /// <summary>Number of failed DTMF attempts on the dispatch leg (reset on reissue).</summary>
    public int DispatchAttemptCount { get; private set; }

    /// <summary>Number of failed DTMF attempts on the delivery leg (reset on reissue).</summary>
    public int DeliveryAttemptCount { get; private set; }

    /// <summary>Provider's call SID for the dispatch outbound call.</summary>
    public string? DispatchCallSid { get; private set; }

    /// <summary>Provider's call SID for the delivery inbound call.</summary>
    public string? DeliveryCallSid { get; private set; }

    /// <summary>URL to recording of the dispatch call.</summary>
    public string? DispatchCallRecordingUrl { get; private set; }

    /// <summary>URL to recording of the delivery call.</summary>
    public string? DeliveryCallRecordingUrl { get; private set; }

    /// <summary>When the dispatch leg was confirmed via DTMF.</summary>
    public DateTime? DispatchConfirmedAt { get; private set; }

    /// <summary>Reason this delivery was locked (e.g., "max_attempts_exceeded", "brute_force_suspected").</summary>
    public string? LockedReason { get; private set; }

    /// <summary>Points to the prior locked delivery record, for reissue audit trail.</summary>
    public Guid? ReissuedFromId { get; private set; }

    // ── Photo & Timing ──────────────────────────────────────────────

    /// <summary>URL of the handoff photo (mandatory for informal/bus-park, optional for courier).</summary>
    public string? HandoffPhotoUrl { get; private set; }

    /// <summary>When the handoff photo was taken.</summary>
    public DateTime? HandoffPhotoTakenAt { get; private set; }

    /// <summary>When the seller submitted dispatch information.</summary>
    public DateTime DispatchedAt { get; private set; }

    /// <summary>When the buyer confirmed delivery via PIN or IVR.</summary>
    public DateTime? ConfirmedAt { get; private set; }

    /// <summary>Timestamps of buyer \"still waiting\" pings (JSON array stored as text).</summary>
    public string StillWaitingPings { get; private set; } = "[]";

    /// <summary>Whether the user acknowledged the informal dispatch disclosure.</summary>
    public bool InformalAcknowledged { get; private set; }

    /// <summary>When the informal dispatch acknowledgment was signed.</summary>
    public DateTime? InformalAcknowledgedAt { get; private set; }

    /// <summary>Transaction value at time of dispatch (used for tiering checks).</summary>
    public decimal TransactionAmount { get; private set; }

    /// <summary>Number of failed PIN entry attempts (legacy).</summary>
    public int PinAttemptCount { get; private set; }

    /// <summary>Whether this delivery has been flagged for manual review.</summary>
    public bool FlaggedForReview { get; private set; }

    /// <summary>Reason this delivery was flagged for review.</summary>
    public string? FlaggedReviewReason { get; private set; }

    /// <summary>Number of times this delivery has been reissued (max 2).</summary>
    public int ReissueCount { get; private set; }

    private static readonly int MaxIvAttempts = 3;
    private static readonly int MaxReissues = 2;
    private static readonly int MaxLegacyPinAttempts = 5;

    private DeliveryRecord() { }

    public DeliveryRecord(
        Guid transactionId,
        decimal transactionAmount)
    {
        TransactionId = transactionId;
        TransactionAmount = transactionAmount;
        Status = DeliveryStatus.AwaitingDispatch;
    }

    // ── Dispatch Submission ─────────────────────────────────────────

    /// <summary>
    /// Seller submits dispatch details. Generates a delivery PIN for legacy flow
    /// and IVR split codes for the new flow. Moves status to DispatchPinIssued.
    /// Photo is mandatory for InformalRider and BusPark dispatch types.
    /// </summary>
    public void SubmitDispatch(
        DispatchType dispatchType,
        string riderOrBusName,
        string riderOrBusPhone,
        string? pickupStationName,
        string? pickupStationAddress,
        string? formalCourierName,
        string? formalCourierTrackingCode,
        string deliveryPin,
        string? handoffPhotoUrl,
        DateTime? handoffPhotoTakenAt,
        bool informalAcknowledged = false)
    {
        if (Status != DeliveryStatus.AwaitingDispatch)
            throw new InvalidOperationException($"Cannot submit dispatch: delivery is in {Status} status.");

        if (string.IsNullOrWhiteSpace(riderOrBusName))
            throw new ArgumentException("Rider/bus name is required.");
        if (string.IsNullOrWhiteSpace(riderOrBusPhone))
            throw new ArgumentException("Rider/bus phone is required.");

        // Mandatory photo for informal/bus-park (fraud prevention)
        if (dispatchType is DispatchType.InformalRider or DispatchType.BusPark
            && string.IsNullOrWhiteSpace(handoffPhotoUrl))
            throw new ArgumentException("Handoff photo is required for informal/bus-park dispatch.");

        DispatchType = dispatchType;
        RiderOrBusName = riderOrBusName.Trim();
        RiderOrBusPhone = riderOrBusPhone.Trim();
        PickupStationName = pickupStationName?.Trim();
        PickupStationAddress = pickupStationAddress?.Trim();
        FormalCourierName = formalCourierName?.Trim();
        FormalCourierTrackingCode = formalCourierTrackingCode?.Trim();
        DeliveryPin = deliveryPin;
        HandoffPhotoUrl = handoffPhotoUrl;
        HandoffPhotoTakenAt = handoffPhotoTakenAt;
        InformalAcknowledged = informalAcknowledged;
        if (informalAcknowledged)
            InformalAcknowledgedAt = DateTime.UtcNow;
        Status = DeliveryStatus.DispatchPinIssued; // Now goes to IVR-ready state
        DispatchedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Sets the IVR split codes on the delivery record after PIN split service generates them.
    /// Called as part of SubmitDispatch or during reissue.
    /// </summary>
    public void SetIvrCodes(string fullCodeHash, string sellerPin, string buyerPin)
    {
        FullCodeHash = fullCodeHash;
        SellerPin = sellerPin;
        BuyerPin = buyerPin;
        UpdatedAt = DateTime.UtcNow;
    }

    // ── Dispatch IVR Call Leg ────────────────────────────────────────

    /// <summary>
    /// Records that an outbound IVR call has been placed to the rider for dispatch confirmation.
    /// </summary>
    public void RecordDispatchCallInitiated(string callSid)
    {
        if (Status != DeliveryStatus.DispatchPinIssued)
            throw new InvalidOperationException($"Cannot initiate dispatch call: delivery is in {Status} status.");

        DispatchCallSid = callSid;
        Status = DeliveryStatus.DispatchCallInProgress;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Attempts to verify the dispatch leg using the entered DTMF (seller PIN).
    /// Returns true if the PIN matches. On 3rd failure, locks the delivery.
    /// </summary>
    public bool TryVerifyDispatchDtmf(string enteredSellerPin)
    {
        if (Status != DeliveryStatus.DispatchCallInProgress)
            throw new InvalidOperationException($"Cannot verify dispatch DTMF: delivery is in {Status} status.");

        if (string.IsNullOrEmpty(SellerPin) || SellerPin != enteredSellerPin)
        {
            DispatchAttemptCount++;
            if (DispatchAttemptCount >= MaxIvAttempts)
            {
                Status = DeliveryStatus.DispatchLocked;
                LockedReason = $"max_attempts_exceeded:{DispatchAttemptCount}";
                FlaggedForReview = true;
                FlaggedReviewReason = "Max IVR dispatch attempts exceeded (3).";
            }
            UpdatedAt = DateTime.UtcNow;
            return false;
        }

        DispatchConfirmedAt = DateTime.UtcNow;
        Status = DeliveryStatus.DispatchConfirmed;
        UpdatedAt = DateTime.UtcNow;
        return true;
    }

    /// <summary>
    /// After dispatch is confirmed, moves the delivery to InTransit.
    /// This is called by the DeliveryService to advance the status.
    /// </summary>
    public void MarkInTransit()
    {
        if (Status != DeliveryStatus.DispatchConfirmed)
            throw new InvalidOperationException($"Cannot mark in-transit: delivery is in {Status} status.");

        Status = DeliveryStatus.InTransit;
        UpdatedAt = DateTime.UtcNow;
    }

    // ── Delivery IVR Call Leg ────────────────────────────────────────

    /// <summary>
    /// Records that an inbound IVR call has been received from the rider for delivery confirmation.
    /// </summary>
    public void RecordDeliveryCallInitiated(string callSid)
    {
        if (Status != DeliveryStatus.InTransit)
            throw new InvalidOperationException($"Cannot initiate delivery call: delivery is in {Status} status.");

        DeliveryCallSid = callSid;
        Status = DeliveryStatus.DeliveryCallInProgress;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Attempts to verify the delivery leg using the entered DTMF (buyer PIN).
    /// Returns true if the PIN matches. On 3rd failure, locks the delivery.
    /// </summary>
    public bool TryVerifyDeliveryDtmf(string enteredBuyerPin)
    {
        if (Status != DeliveryStatus.DeliveryCallInProgress)
            throw new InvalidOperationException($"Cannot verify delivery DTMF: delivery is in {Status} status.");

        if (string.IsNullOrEmpty(BuyerPin) || BuyerPin != enteredBuyerPin)
        {
            DeliveryAttemptCount++;
            if (DeliveryAttemptCount >= MaxIvAttempts)
            {
                Status = DeliveryStatus.DeliveryLocked;
                LockedReason = $"max_attempts_exceeded:{DeliveryAttemptCount}";
                FlaggedForReview = true;
                FlaggedReviewReason = "Max IVR delivery attempts exceeded (3).";
            }
            UpdatedAt = DateTime.UtcNow;
            return false;
        }

        Status = DeliveryStatus.DeliveryConfirmed;
        ConfirmedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
        return true;
    }

    // ── Legacy PIN Flow (backward compatible) ───────────────────────

    /// <summary>
    /// Attempts to confirm delivery with the given legacy PIN.
    /// Returns true if PIN is correct, false if it's wrong.
    /// On the Nth wrong attempt, flags the delivery for manual review.
    /// </summary>
    public bool TryConfirmDelivery(string enteredPin)
    {
        // Only allow legacy PIN flow if we're in DispatchPinIssued or DispatchSubmitted
        if (Status != DeliveryStatus.DispatchSubmitted && Status != DeliveryStatus.DispatchPinIssued)
            throw new InvalidOperationException($"Cannot confirm delivery: delivery is in {Status} status.");

        if (string.IsNullOrEmpty(DeliveryPin) || DeliveryPin != enteredPin)
        {
            PinAttemptCount++;
            if (PinAttemptCount >= MaxLegacyPinAttempts)
            {
                FlaggedForReview = true;
                FlaggedReviewReason = $"Exceeded maximum PIN attempts ({MaxLegacyPinAttempts})";
            }
            UpdatedAt = DateTime.UtcNow;
            return false;
        }

        Status = DeliveryStatus.DeliveryConfirmed;
        ConfirmedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
        return true;
    }

    // ── Recording URLs (set via IVR webhook) ────────────────────────

    /// <summary>
    /// Sets the dispatch call recording URL after the telephony provider sends the webhook.
    /// </summary>
    public void SetDispatchRecordingUrl(string url)
    {
        DispatchCallRecordingUrl = url;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Sets the delivery call recording URL after the telephony provider sends the webhook.
    /// </summary>
    public void SetDeliveryRecordingUrl(string url)
    {
        DeliveryCallRecordingUrl = url;
        UpdatedAt = DateTime.UtcNow;
    }

    // ── Reissue Flow ────────────────────────────────────────────────

    /// <summary>
    /// Creates a reissued delivery by resetting IVR states and incrementing the reissue counter.
    /// Returns true if reissue is allowed (max reissues not exceeded), false otherwise.
    /// </summary>
    public bool TryReissue(Guid? reissuedFromId = null)
    {
        if (ReissueCount >= MaxReissues)
            return false;

        if (Status != DeliveryStatus.DispatchLocked && Status != DeliveryStatus.DeliveryLocked)
            throw new InvalidOperationException($"Cannot reissue: delivery is in {Status} status. Only locked deliveries can be reissued.");

        ReissueCount++;
        ReissuedFromId = reissuedFromId ?? Id;

        // Reset IVR state
        DispatchAttemptCount = 0;
        DeliveryAttemptCount = 0;
        DispatchCallSid = null;
        DeliveryCallSid = null;
        FullCodeHash = null;
        SellerPin = null;
        BuyerPin = null;
        LockedReason = null;
        FlaggedForReview = false;
        FlaggedReviewReason = null;

        Status = DeliveryStatus.DispatchPinIssued;

        UpdatedAt = DateTime.UtcNow;
        return true;
    }

    /// <summary>
    /// Returns whether the delivery has exceeded the maximum allowed reissues.
    /// </summary>
    public bool HasExceededMaxReissues => ReissueCount >= MaxReissues;

    // ── Still Waiting, Overdue, Dispute ─────────────────────────────

    /// <summary>
    /// Manually clears the flagged-for-review state (admin action).
    /// </summary>
    public void ClearFlag()
    {
        FlaggedForReview = false;
        FlaggedReviewReason = null;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Buyer pings \"still waiting\" — logs a timestamp and does not change status.
    /// Resets/extends the overdue timer.
    /// </summary>
    public void PingStillWaiting()
    {
        if (Status is not DeliveryStatus.DispatchConfirmed and not DeliveryStatus.InTransit)
            throw new InvalidOperationException("Still waiting ping is only valid while delivery is in transit.");

        var pings = DeserializePings();
        pings.Add(DateTime.UtcNow);
        StillWaitingPings = SerializePings(pings);
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Marks delivery as overdue (triggered by background job when grace period expires
    /// with no confirmation or still-waiting activity).
    /// </summary>
    public void MarkOverdue()
    {
        if (Status is not DeliveryStatus.DispatchConfirmed and not DeliveryStatus.InTransit
            and not DeliveryStatus.DispatchPinIssued)
            throw new InvalidOperationException($"Cannot mark overdue: delivery is in {Status} status.");

        Status = DeliveryStatus.DeliveryOverdue;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Marks delivery as disputed (when a dispute is raised during active delivery).
    /// This pauses overdue checks.
    /// </summary>
    public void MarkDisputed()
    {
        if (Status is not (DeliveryStatus.DispatchConfirmed or DeliveryStatus.InTransit
            or DeliveryStatus.DeliveryOverdue or DeliveryStatus.DispatchPinIssued))
            throw new InvalidOperationException($"Cannot mark disputed: delivery is in {Status} status.");

        Status = DeliveryStatus.DeliveryDisputed;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Returns the list of still-waiting ping timestamps.
    /// </summary>
    public IReadOnlyList<DateTime> GetStillWaitingPings()
    {
        return DeserializePings().AsReadOnly();
    }

    /// <summary>
    /// Returns the most recent still-waiting ping, or null if none.
    /// </summary>
    public DateTime? LastStillWaitingPing()
    {
        var pings = DeserializePings();
        return pings.Count > 0 ? pings[^1] : null;
    }

    private List<DateTime> DeserializePings()
    {
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<List<DateTime>>(StillWaitingPings) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static string SerializePings(List<DateTime> pings)
    {
        return System.Text.Json.JsonSerializer.Serialize(pings);
    }
}
