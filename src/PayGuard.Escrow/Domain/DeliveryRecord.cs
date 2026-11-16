using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Domain;

/// <summary>
/// Tracks the physical delivery of an item in an escrow transaction — from dispatch
/// by the seller to IVR-confirmed receipt by the buyer. Includes handoff photo,
/// rider details, grace-period pings, value-based tiering, and IVR call tracking.
/// 
/// The IVR-based flow replaces the app-typed PIN with phone-call verification (two-step):
///   1. Seller submits dispatch → 12-digit code split (seller gets first 6, buyer gets last 6)
///   2. Seller initiates handoff call → first 6 digits announced, seller enters them in-app to
///      VERIFY (DispatchConfirmed), then taps "Dispatch" to move the item to in transit
///   3. At delivery, buyer taps "Rider arrived" → outbound call announces the last 6 digits to the
///      rider, who reads them to the buyer → buyer enters them in-app to VERIFY (DeliveryConfirmed),
///      then taps "Package Received" to complete the handoff and release the escrow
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

    /// <summary>Delivery type for formal couriers ("Pickup" or "DoorDelivery").</summary>
    public string? FormalCourierDeliveryType { get; private set; }

    // ── Legacy PIN (kept for backward compatibility) ──────────────────

    /// <summary>6-digit PIN for the buyer to confirm receipt (legacy app-typed flow).</summary>
    public string DeliveryPin { get; private set; } = string.Empty;

    // ── IVR Fields ───────────────────────────────────────────────────

    /// <summary>SHA-256 hash of the full 12-digit IVR code (never stored in plaintext).</summary>
    public string? FullCodeHash { get; private set; }

    /// <summary>First 6 digits of the 12-digit code — announced on the seller's handoff call.</summary>
    public string? SellerPin { get; private set; }

    /// <summary>Last 6 digits of the 12-digit code — announced to the rider on arrival.</summary>
    public string? BuyerPin { get; private set; }

    /// <summary>
    /// When the current split was minted. Minting moved ahead of form completion (DEC-5) so the
    /// seller can put their own half on a slip and into the handoff photo, which means a record
    /// can hold a live code that was never submitted. This timestamp is what ages that code out
    /// — it is deliberately not the record's general `UpdatedAt`, which any unrelated write would
    /// bump and so would let an abandoned form stay live forever.
    /// </summary>
    public DateTime? IvrCodeIssuedAt { get; private set; }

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

    /// <summary>URL of the handoff photo (mandatory for every dispatch type).</summary>
    public string? HandoffPhotoUrl { get; private set; }

    /// <summary>When the handoff photo was taken.</summary>
    public DateTime? HandoffPhotoTakenAt { get; private set; }

    /// <summary>When the seller submitted dispatch information.</summary>
    public DateTime DispatchedAt { get; private set; }

    /// <summary>When the buyer confirmed delivery via PIN or IVR.</summary>
    public DateTime? ConfirmedAt { get; private set; }

    /// <summary>URL of the buyer's package photo taken before opening.</summary>
    public string? BeforeOpeningPhotoUrl { get; private set; }

    /// <summary>When the before-opening photo was uploaded.</summary>
    public DateTime? BeforeOpeningPhotoUploadedAt { get; private set; }

    /// <summary>URL of the buyer's package photo taken after opening.</summary>
    public string? AfterOpeningPhotoUrl { get; private set; }

    /// <summary>When the after-opening photo was uploaded.</summary>
    public DateTime? AfterOpeningPhotoUploadedAt { get; private set; }

    /// <summary>Whether the buyer explicitly clicked Agree on the inspection photo notice modal.</summary>
    public bool InspectionNoticeAgreed { get; private set; }

    /// <summary>When the buyer agreed to the inspection photo notice.</summary>
    public DateTime? InspectionNoticeAgreedAt { get; private set; }

    /// <summary>Timestamps of buyer \"still waiting\" pings (JSON array stored as text).</summary>
    public string StillWaitingPings { get; private set; } = "[]";

    /// <summary>Whether the user acknowledged the informal dispatch disclosure.</summary>
    public bool InformalAcknowledged { get; private set; }

    /// <summary>When the informal dispatch acknowledgment was signed.</summary>
    public DateTime? InformalAcknowledgedAt { get; private set; }

    /// <summary>
    /// Whether the anti-phishing warning text was shown to the seller before they submitted
    /// dispatch details.
    /// </summary>
    /// <remarks>
    /// Required by "Dispatch Architecture.txt" §5.4: the seller's and buyer's PIN screens must
    /// show explicit, concrete warning text, and the fact that it was shown must be logged with
    /// a timestamp "for audit purposes". <see cref="IvrCallLog.DisclosurePlayed"/> records the
    /// same fact per call on the call leg; this records it for the submission itself, which
    /// happens before any call is placed and would otherwise be unevidenced.
    /// </remarks>
    public bool WarningDisplayed { get; private set; }

    /// <summary>When the anti-phishing warning was displayed to the seller.</summary>
    public DateTime? WarningDisplayedAt { get; private set; }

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
    /// Photo is mandatory for every dispatch type, including FormalCourier.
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
        bool informalAcknowledged = false,
        bool warningDisplayed = false,
        string? formalCourierDeliveryType = null)
    {
        if (Status != DeliveryStatus.AwaitingDispatch)
            throw new InvalidOperationException($"Cannot submit dispatch: delivery is in {Status} status.");

        if (dispatchType == DispatchType.FormalCourier)
        {
            if (string.IsNullOrWhiteSpace(formalCourierName))
                throw new ArgumentException("Courier service name is required for formal courier dispatch.");
            if (string.IsNullOrWhiteSpace(formalCourierTrackingCode))
                throw new ArgumentException("Tracking number is required for formal courier dispatch.");
        }

        if (dispatchType != DispatchType.FormalCourier && string.IsNullOrWhiteSpace(riderOrBusName))
            throw new ArgumentException("Rider/bus name is required.");
        if (dispatchType != DispatchType.FormalCourier && string.IsNullOrWhiteSpace(riderOrBusPhone))
            throw new ArgumentException("Rider/bus phone is required.");

        // Mandatory photo for every dispatch type (fraud prevention). This used to exempt
        // FormalCourier on the assumption that a courier's tracking record made the photo
        // redundant. It does not: the tracking number proves a parcel moved between hubs, not
        // that the buyer received the right item, so a courier dispatch without a handoff
        // photo was indistinguishable from a courier used to move someone else's parcel.
        if (string.IsNullOrWhiteSpace(handoffPhotoUrl))
            throw new ArgumentException("Handoff photo is required for every dispatch type.");

        DispatchType = dispatchType;
        RiderOrBusName = string.IsNullOrWhiteSpace(riderOrBusName) ? formalCourierName!.Trim() : riderOrBusName.Trim();
        RiderOrBusPhone = string.IsNullOrWhiteSpace(riderOrBusPhone) ? "N/A" : riderOrBusPhone.Trim();
        PickupStationName = pickupStationName?.Trim();
        PickupStationAddress = pickupStationAddress?.Trim();
        FormalCourierName = formalCourierName?.Trim();
        FormalCourierTrackingCode = formalCourierTrackingCode?.Trim();
        FormalCourierDeliveryType = formalCourierDeliveryType?.Trim();
        DeliveryPin = deliveryPin;
        HandoffPhotoUrl = handoffPhotoUrl;
        HandoffPhotoTakenAt = handoffPhotoTakenAt;
        InformalAcknowledged = informalAcknowledged;
        if (informalAcknowledged)
            InformalAcknowledgedAt = DateTime.UtcNow;
        // The timestamp is recorded whenever the client says the warning was shown. A client
        // that omits the field entirely leaves this false, which is the honest reading: an
        // unclaimed warning is not evidence that one was seen, and audit evidence that can be
        // asserted without displaying anything is worthless as evidence.
        WarningDisplayed = warningDisplayed;
        if (warningDisplayed)
            WarningDisplayedAt = DateTime.UtcNow;
        Status = dispatchType == DispatchType.FormalCourier
            ? DeliveryStatus.InTransit
            : DeliveryStatus.DispatchPinIssued;
        if (dispatchType == DispatchType.FormalCourier)
            DispatchConfirmedAt = DateTime.UtcNow;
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
        IvrCodeIssuedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    // ── Dispatch Form Split Lifecycle (DEC-5) ────────────────────────

    /// <summary>True when a 12-digit split is currently live on this record.</summary>
    public bool HasIvrSplit =>
        !string.IsNullOrEmpty(FullCodeHash) && !string.IsNullOrEmpty(SellerPin) && !string.IsNullOrEmpty(BuyerPin);

    /// <summary>
    /// True when a split is live but the seller never completed the dispatch form — the record
    /// is still <see cref="DeliveryStatus.AwaitingDispatch"/> and carries no dispatch details.
    /// This is the state <see cref="IsDispatchFormExpired"/> measures.
    /// </summary>
    public bool IsAwaitingDispatchSubmission =>
        Status == DeliveryStatus.AwaitingDispatch && HasIvrSplit;

    /// <summary>
    /// True when the seller's dispatch form was opened long enough ago that its split is stale
    /// and should be replaced on the next open.
    /// </summary>
    public bool IsDispatchFormExpired(TimeSpan window)
    {
        if (!IsAwaitingDispatchSubmission || IvrCodeIssuedAt is null)
            return false;

        return DateTime.UtcNow - IvrCodeIssuedAt.Value > window;
    }

    /// <summary>
    /// Discards a stale, never-submitted split so a fresh one can be minted, charging the
    /// §7 per-transaction reissue cap.
    /// </summary>
    /// <remarks>
    /// The cap is the fraud one — 2 reissues, then escalation to manual review. Charging an
    /// abandoned form against it is what the spec asks for ("under the same §7 reissue
    /// accounting"), and it does bound how many codes a transaction can ever mint. It also means
    /// a seller who repeatedly opens and abandons the form burns a budget that exists to stop
    /// code-guessing, which is why the window is generous and the resulting failure is reported
    /// plainly rather than as an accusation. See the DD-T30 note in the delivery tracker.
    /// </remarks>
    /// <returns>True if a stale split was discarded; false if the cap is exhausted.</returns>
    public bool TryReissueExpiredDispatchSplit()
    {
        if (ReissueCount >= MaxReissues)
            return false;

        ReissueCount++;
        ClearIvrSplit();
        UpdatedAt = DateTime.UtcNow;
        return true;
    }

    /// <summary>
    /// Drops the split and its issue timestamp, leaving status and dispatch details alone.
    /// </summary>
    public void ClearIvrSplit()
    {
        FullCodeHash = null;
        SellerPin = null;
        BuyerPin = null;
        IvrCodeIssuedAt = null;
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

    /// <summary>
    /// Attempts to verify the seller's in-app 6-digit dispatch code (announced to the rider/driver
    /// by the dispatch call). Accepts either DispatchPinIssued or DispatchCallInProgress so verification
    /// succeeds whether the telephony leg is still ringing or already connected.
    /// </summary>
    public bool TryVerifySellerDispatchCode(string enteredSellerPin)
    {
        if (Status != DeliveryStatus.DispatchPinIssued && Status != DeliveryStatus.DispatchCallInProgress)
            throw new InvalidOperationException($"Cannot verify seller dispatch code: delivery is in {Status} status.");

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
    /// Arms the delivery leg so the rider can dial the handoff number. Does **not** place a call.
    /// </summary>
    /// <remarks>
    /// Under DEC-6 the delivery leg is inbound (rider → system) so the ANI can be bound to
    /// <see cref="RiderOrBusPhone"/> as proof the rider's own SIM is present at handoff. The buyer's
    /// tap therefore cannot place that call — only arm the record and surface the number.
    /// <para>
    /// Deliberately records <c>null</c> for the call SID. This is not a call that has happened yet,
    /// and writing a synthetic SID here would make <c>GetDeliveryByCallSidAsync</c> resolve a call
    /// that never existed — which is precisely how the previous mock flow fabricated inbound calls
    /// and made an unbound arrival indistinguishable from a bound one.
    /// </para>
    /// </remarks>
    public void ArmInboundDeliveryCall()
    {
        if (Status != DeliveryStatus.InTransit)
            throw new InvalidOperationException($"Cannot arm the delivery call: delivery is in {Status} status.");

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

    // ── Rider Arrival ("Rider is Here") flow ────────────────────────

    /// <summary>
    /// Records that the rider's inbound handoff call arrived and its caller ID matched
    /// <see cref="RiderOrBusPhone"/>. Moves the delivery to <see cref="DeliveryStatus.RiderArrived"/>,
    /// which unlocks the buyer's in-app delivery-code confirmation.
    /// </summary>
    /// <remarks>
    /// Called only for a call the rider placed. The call SID is the only handle that ties this
    /// record to a specific call — a blank one would leave an arrival that no call log, recording
    /// or dispute can be traced back to, which is worse than refusing it.
    /// </remarks>
    public void RecordRiderArrival(string callSid)
    {
        // The guard moved. It used to require InTransit, because the buyer's tap was itself the
        // arrival signal; under DEC-6 the tap only *arms* the leg (InTransit -> DeliveryCallInProgress)
        // and the ANI-bound inbound call is what proves the rider is actually there. Requiring
        // DeliveryCallInProgress is therefore what makes the possession proof load-bearing: without
        // it, a tap with no call behind it could still unlock the buyer's code entry.
        if (Status != DeliveryStatus.DeliveryCallInProgress)
            throw new InvalidOperationException(
                $"Cannot record rider arrival: delivery is in {Status} status. The rider must dial the " +
                "handoff number while the delivery is armed.");

        if (string.IsNullOrWhiteSpace(callSid))
            throw new InvalidOperationException(
                "Cannot record rider arrival: the inbound call must carry a call identifier.");

        DeliveryCallSid = callSid;
        Status = DeliveryStatus.RiderArrived;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Records that the buyer's delivery code was re-announced, by re-running the inbound call.
    /// </summary>
    /// <remarks>
    /// Survives the removal of the *outbound* re-announce call. A rider who called once and hung up
    /// before hearing the code has to be able to try again, and under DEC-6 "again" means the
    /// rider dials in a second time — not that the system rings them. So this now backs a re-arm
    /// driven by another inbound call, and <paramref name="callSid"/> is the new one.
    /// </remarks>
    public void RecordRiderCodeReAnnouncement(string callSid)
    {
        if (Status != DeliveryStatus.RiderArrived)
            throw new InvalidOperationException($"Cannot re-announce the delivery code: delivery is in {Status} status. The rider must have arrived first.");

        DeliveryCallSid = callSid;
        UpdatedAt = DateTime.UtcNow;
    }



    /// <summary>
    /// True when the buyer's in-app delivery-code confirmation is currently allowed.
    /// Only RiderArrived: under the announce-on-call model the buyer cannot know their
    /// 6-digit code until the rider-arrival call announces it, so a pre-arrival window
    /// (DispatchPinIssued/DispatchSubmitted) would offer a form for a code they don't have.
    /// (The legacy app-typed PIN path is still accepted by <see cref="TryConfirmDelivery"/>,
    /// which also accepts the legacy <see cref="DeliveryPin"/>.)
    /// </summary>
    /// <summary>
    /// True when the buyer's in-app delivery-code confirmation is currently allowed.
    /// Only <see cref="DeliveryStatus.RiderArrived"/>.
    /// </summary>
    /// <remarks>
    /// That state is reached only by an **ANI-bound inbound call**
    /// (<see cref="RecordRiderArrival"/>, which now requires
    /// <see cref="DeliveryStatus.DeliveryCallInProgress"/>), never by the buyer's own tap. That
    /// asymmetry is the point: a buyer who taps "Rider is Here" arms the leg and sees a number, but
    /// cannot confirm delivery until a call has arrived from the rider's declared number. If this
    /// included <c>DeliveryCallInProgress</c>, the possession proof would be decorative and a buyer
    /// could confirm their own delivery with no rider present.
    /// <para>
    /// (The legacy app-typed PIN path is still accepted by <see cref="TryConfirmDelivery"/>, which
    /// also accepts the legacy <see cref="DeliveryPin"/>.)
    /// </para>
    /// </remarks>
    public bool CanConfirmDeliveryNow =>
        Status is DeliveryStatus.RiderArrived;

    /// <summary>
    /// Records that the system placed an outbound rider-arrival call announcing the buyer's 6-digit
    /// delivery code to <see cref="RiderOrBusPhone"/>, unlocking buyer code verification in-app.
    /// </summary>
    public void RecordOutboundDeliveryCallInitiated(string callSid)
    {
        if (Status != DeliveryStatus.InTransit
            && Status != DeliveryStatus.DeliveryCallInProgress
            && Status != DeliveryStatus.RiderArrived)
        {
            throw new InvalidOperationException(
                $"Cannot initiate rider-arrival delivery call: delivery is in {Status} status.");
        }

        if (string.IsNullOrWhiteSpace(callSid))
            throw new InvalidOperationException(
                "Cannot record rider-arrival call: call identifier is required.");

        DeliveryCallSid = callSid;
        Status = DeliveryStatus.RiderArrived;
        UpdatedAt = DateTime.UtcNow;
    }

    // ── Delivery Code Confirmation (legacy PIN + rider-announced code) ──

    /// <summary>
    /// Attempts to confirm delivery with the entered code.
    /// Accepts BOTH the legacy 6-digit app-typed PIN (<see cref="DeliveryPin"/>) and the
    /// 6-digit buyer code announced to the rider in the rider-arrival call (<see cref="BuyerPin"/>),
    /// so the new flow (rider reads the code to the buyer) works through the same endpoint.
    /// Returns true if the code is correct, false if it's wrong.
    /// On the Nth wrong attempt, flags the delivery for manual review.
    /// </summary>
    public bool TryConfirmDelivery(string enteredCode)
    {
        // Only allow confirmation in the pre-arrival PIN windows or after rider arrival
        if (!CanConfirmDeliveryNow)
            throw new InvalidOperationException($"Cannot confirm delivery: delivery is in {Status} status.");

        var legacyMatch = !string.IsNullOrEmpty(DeliveryPin) && DeliveryPin == enteredCode;
        var riderCodeMatch = !string.IsNullOrEmpty(BuyerPin) && BuyerPin == enteredCode;
        if (!legacyMatch && !riderCodeMatch)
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

    /// <summary>
    /// Confirms package receipt for a formal courier shipment without a split-code check.
    /// </summary>
    public void ConfirmFormalCourierDelivery()
    {
        if (DispatchType != DispatchType.FormalCourier)
            throw new InvalidOperationException("Formal courier confirmation applies only to formal courier dispatches.");

        if (Status is DeliveryStatus.DeliveryConfirmed)
            return;

        if (Status is not (DeliveryStatus.InTransit
            or DeliveryStatus.DispatchSubmitted
            or DeliveryStatus.DispatchPinIssued
            or DeliveryStatus.RiderArrived))
        {
            throw new InvalidOperationException($"Cannot confirm formal courier delivery: delivery is in {Status} status.");
        }

        Status = DeliveryStatus.DeliveryConfirmed;
        ConfirmedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Records that the buyer explicitly clicked Agree on the inspection photo notice modal.
    /// </summary>
    public void RecordInspectionAgreement()
    {
        if (!InspectionNoticeAgreed)
        {
            InspectionNoticeAgreed = true;
            InspectionNoticeAgreedAt = DateTime.UtcNow;
            UpdatedAt = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// Records before-opening and/or after-opening inspection photos uploaded by the buyer.
    /// </summary>
    public void UpdateInspectionPhotos(
        string? beforeOpeningPhotoUrl,
        string? afterOpeningPhotoUrl,
        bool agreed = true)
    {
        var now = DateTime.UtcNow;
        if (!string.IsNullOrWhiteSpace(beforeOpeningPhotoUrl))
        {
            BeforeOpeningPhotoUrl = beforeOpeningPhotoUrl.Trim();
            BeforeOpeningPhotoUploadedAt = now;
        }

        if (!string.IsNullOrWhiteSpace(afterOpeningPhotoUrl))
        {
            AfterOpeningPhotoUrl = afterOpeningPhotoUrl.Trim();
            AfterOpeningPhotoUploadedAt = now;
        }

        if (agreed && !InspectionNoticeAgreed)
        {
            InspectionNoticeAgreed = true;
            InspectionNoticeAgreedAt = now;
        }

        UpdatedAt = now;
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
        ClearIvrSplit();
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
    /// Logs that the anti-phishing warning was displayed to the user on the PIN verification screen.
    /// This is fire-and-forget audit evidence per Dispatch Architecture §5.4.
    /// </summary>
    public void LogWarningDisplayed()
    {
        if (!WarningDisplayed)
        {
            WarningDisplayed = true;
            WarningDisplayedAt = DateTime.UtcNow;
            UpdatedAt = DateTime.UtcNow;
        }
    }

    /// <summary>
    /// Buyer pings "still waiting" — logs a timestamp and does not change status.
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
