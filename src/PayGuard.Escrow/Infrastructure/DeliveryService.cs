using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Services;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;
using PayGuard.Shared.Extensions;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Manages the full lifecycle of physical delivery and return flows for escrow transactions,
/// now including IVR-based phone call verification (dispatch + delivery legs).
/// 
/// The IVR flow replaces the app-typed PIN entry with DTMF phone call verification:
///   1. Seller submits dispatch → 12-digit code split (seller gets first 6, buyer gets last 6)
///   2. Seller initiates a handoff call to the rider announcing the first 6 digits → the seller
///      enters them in the app, the app verifies, and the dispatch is confirmed (item in transit)
///   3. At delivery, the buyer taps "Rider arrived" → outbound call announces the last 6 digits
///      to the rider, who reads them to the buyer → the buyer enters them in the app to confirm
/// 
/// Legacy 6-digit app-typed PIN flow is preserved for backward compatibility.
/// </summary>
public class DeliveryService
{
    private readonly EscrowRepository _repository;
    private readonly NotificationService _notificationService;
    private readonly PinSplitService _pinSplitService;
    private readonly IIvrGateway _ivrGateway;
    private readonly IvrRateLimiter _rateLimiter;
    private readonly IvrRecordingService _recordingService;
    private readonly string _ivrWebhookUrl;
    private readonly bool _useFixedTestCodes;
    private readonly ILogger<DeliveryService> _logger;

    private static readonly decimal HighValueThreshold = 500_000m;
    private static readonly TimeSpan BusParkGracePeriod = TimeSpan.FromHours(36);
    private static readonly TimeSpan InformalRiderGracePeriod = TimeSpan.FromHours(48);
    private static readonly TimeSpan FormalCourierGracePeriod = TimeSpan.FromHours(72);
    private static readonly TimeSpan StillWaitingExtension = TimeSpan.FromHours(24);
    private static readonly int DtmfTimeoutSeconds = 8;

    public DeliveryService(
        EscrowRepository repository,
        NotificationService notificationService,
        PinSplitService pinSplitService,
        IIvrGateway ivrGateway,
        IvrRateLimiter rateLimiter,
        IvrRecordingService recordingService,
        IConfiguration configuration,
        ILogger<DeliveryService> logger)
    {
        _repository = repository;
        _notificationService = notificationService;
        _pinSplitService = pinSplitService;
        _ivrGateway = ivrGateway;
        _rateLimiter = rateLimiter;
        _recordingService = recordingService;
        // Explicit opt-in flag (Delivery:UseFixedTestCodes). Defaults to OFF so a
        // production wiring that resolves the Mock gateway can never silently get
        // predictable delivery codes — the flag is enabled only in Development.
        _useFixedTestCodes = string.Equals(
            configuration["Delivery:UseFixedTestCodes"], "true", StringComparison.OrdinalIgnoreCase);

        // Twilio and Africa's Talking both require an ABSOLUTE callBackUrl — a relative path is
        // rejected (Twilio) or silently unusable, so a real provider deployment must set
        // Ivr:PublicBaseUrl. It stays relative when unset so the mock/lab gateways, which never
        // dial out, keep their current behaviour.
        var publicBaseUrl = configuration["Ivr:PublicBaseUrl"]?.TrimEnd('/');
        _ivrWebhookUrl = string.IsNullOrWhiteSpace(publicBaseUrl)
            ? IvrWebhookPath
            : $"{publicBaseUrl}{IvrWebhookPath}";
        _logger = logger;
    }

    /// <summary>
    /// Determines the telephony provider name from the active IVR gateway.
    /// </summary>
    private string GetActiveProviderName()
    {
        return _ivrGateway switch
        {
            AfricaTalkingVoiceGateway => "africastalking",
            TwilioVoiceGateway => "twilio",
            // NOTE: the WebRTC subclass must be matched BEFORE the base Asterisk gateway
            // (C# type patterns match derived types against the base pattern too).
            AsteriskWebRtcGateway => "webrtc",
            AsteriskIvrGateway => "asterisk",
            MockIvrGateway => "mock",
            _ => "unknown"
        };
    }

    /// <summary>
    /// Logs telephony cost for an IVR call after we know the duration.
    /// </summary>
    private async Task LogTelephonyCostAsync(
        Guid deliveryRecordId,
        string callSid,
        IvrCallLeg leg,
        int callDurationMs)
    {
        try
        {
            var provider = GetActiveProviderName();
            var ratePerMinute = TelephonyProviderRates.GetRate(provider);
            var estimatedCost = TelephonyCostLog.CalculateCost(callDurationMs, ratePerMinute);

            var costLog = new TelephonyCostLog(
                deliveryRecordId,
                callSid,
                provider,
                leg,
                callDurationMs,
                estimatedCost,
                currency: "NGN",
                ratePerMinute: ratePerMinute);

            await _repository.AddTelephonyCostLogAsync(costLog);

            _logger.LogInformation(
                "Telephony cost logged: CallSid={CallSid}, Provider={Provider}, Leg={Leg}, DurationMs={DurationMs}, EstCost={Cost:N2} NGN",
                callSid, provider, leg, callDurationMs, estimatedCost);
        }
        catch (Exception ex)
        {
            // Cost logging is non-critical — don't fail the delivery flow
            _logger.LogWarning(ex, "Failed to log telephony cost for call {CallSid}", callSid);
        }
    }

    // ── PIN Generation ──────────────────────────────────────────────

    /// <summary>
    /// Generates a secure 6-digit numeric PIN for legacy flow.
    /// </summary>
    public static string GeneratePin()
    {
        // GetInt32 applies rejection sampling internally, eliminating the modulo
        // bias of the previous byte-fill + % reduction approach.
        return System.Security.Cryptography.RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
    }

    /// <summary>
    /// True only when BOTH the active IVR gateway is the in-memory mock AND the
    /// explicit Delivery:UseFixedTestCodes config flag is enabled (Development only).
    /// The double gate means real providers (or a production wiring that resolves
    /// Mock) can never silently produce predictable delivery codes.
    /// </summary>
    private bool UseFixedTestCodes => _useFixedTestCodes && _ivrGateway is MockIvrGateway;

    /// <summary>
    /// Generates the legacy 6-digit delivery PIN. When fixed test codes are enabled
    /// (mock gateway + Delivery:UseFixedTestCodes=true) returns the fixed value 111111
    /// (matching MockFlowController's existing constant) so a full test can be walked
    /// without reading the code from the DB; otherwise keeps cryptographically random codes.
    /// </summary>
    private string GenerateLegacyPin() => UseFixedTestCodes ? "111111" : GeneratePin();

    /// <summary>
    /// Generates the IVR split codes (seller first 6 / buyer last 6). When fixed test
    /// codes are enabled (mock gateway + Delivery:UseFixedTestCodes=true) both halves
    /// are the fixed value 111111 so the dispatch and delivery legs verify with a
    /// known code; otherwise keeps random 12-digit codes.
    /// </summary>
    private PinSplitResult GenerateIvrSplit()
    {
        if (UseFixedTestCodes)
            return new PinSplitResult("111111", "111111", PinSplitService.HashCode("111111111111"));
        return _pinSplitService.GenerateCode();
    }

    // ── Dispatch Flow (IVR) ─────────────────────────────────────────

    /// <summary>
    /// Seller submits dispatch details for a funded escrow transaction.
    /// Generates a 12-digit IVR code split into seller (first 6) / buyer (last 6) halves,
    /// validates photo requirements, upserts rider reputation, and notifies the buyer.
    /// Returns a result containing the record, seller PIN, and buyer PIN.
    /// </summary>
    public virtual async Task<Result<DeliveryRecordDetailResult>> SubmitDispatchAsync(SubmitDispatchCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<DeliveryRecordDetailResult>("Transaction not found.");

        if (transaction.SellerId != command.SellerId)
            return Result.Failure<DeliveryRecordDetailResult>("Only the seller can submit dispatch for this transaction.");

        if (transaction.Status != TransactionStatus.Funded)
            return Result.Failure<DeliveryRecordDetailResult>(
                $"Cannot submit dispatch: transaction is in {transaction.Status} status. Funds must be confirmed.");

        var existing = await _repository.GetDeliveryByTransactionAsync(command.TransactionId);
        if (existing is not null && existing.Status != DeliveryStatus.AwaitingDispatch)
            return Result.Failure<DeliveryRecordDetailResult>("Dispatch has already been submitted for this transaction.");

        if (!Enum.TryParse<DispatchType>(command.DispatchType, true, out var dispatchType))
            return Result.Failure<DeliveryRecordDetailResult>("Invalid dispatch type.");

        if (transaction.Amount >= HighValueThreshold && dispatchType != DispatchType.FormalCourier)
            return Result.Failure<DeliveryRecordDetailResult>(
                $"High-value transactions (≥ ₦{HighValueThreshold:N0}) require a formal courier service with tracking.");

        if (dispatchType == DispatchType.FormalCourier && string.IsNullOrWhiteSpace(command.FormalCourierTrackingCode))
            return Result.Failure<DeliveryRecordDetailResult>("Tracking code is required for formal courier dispatch.");

        try
        {
            var record = existing ?? new DeliveryRecord(command.TransactionId, transaction.Amount);
            var legacyPin = GenerateLegacyPin();

            record.SubmitDispatch(
                dispatchType,
                command.RiderOrBusName,
                command.RiderOrBusPhone,
                command.PickupStationName,
                command.PickupStationAddress,
                command.FormalCourierName,
                command.FormalCourierTrackingCode,
                legacyPin,
                command.HandoffPhotoUrl,
                command.HandoffPhotoTakenAt,
                command.InformalAcknowledged,
                command.WarningDisplayed);

            // Generate IVR split codes (fixed 111111/111111 in mock mode for full tests)
            var split = GenerateIvrSplit();
            record.SetIvrCodes(split.FullCodeHash, split.SellerPin, split.BuyerPin);

            if (existing is null)
                await _repository.AddDeliveryRecordAsync(record);
            else
                await _repository.UpdateDeliveryRecordAsync(record);

            // Upsert rider reputation
            try
            {
                var rider = new RiderReputation(command.RiderOrBusPhone);
                await _repository.UpsertRiderReputationAsync(rider);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to upsert rider reputation for phone {Phone}", command.RiderOrBusPhone);
            }

            // Transition the transaction to InProgress (item is dispatched)
            transaction.MarkInProgress();
            await _repository.UpdateAsync(transaction);

            // Notify buyer — the delivery code is NOT sent in advance: in the rider-arrival
            // flow the code is announced to the RIDER (via the outbound "Rider is Here" call)
            // and the rider reads it to the buyer in person, so pre-sharing would defeat the
            // verification. (The legacy 6-digit app-typed PIN flow remains supported server-side.)
            try
            {
                await _notificationService.SendAsync(new SendNotificationCommand(
                    transaction.BuyerId, "delivery.dispatched", "in-app", transaction.BuyerId.ToString(),
                    "Item Dispatched",
                    $"The seller has dispatched your item for transaction {transaction.Reference}. " +
                    $"When the rider arrives, tap \"Rider is Here\" in the app and we will call the rider " +
                    $"with your delivery code — the rider will read it to you to confirm the handoff."));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send dispatch notification to buyer {BuyerId}", transaction.BuyerId);
            }

            _logger.LogInformation(
                "Dispatch submitted for transaction {Ref} ({TxnId}) — type={Type}, rider={Rider}, IVR codes generated",
                transaction.Reference, transaction.Id, command.DispatchType, command.RiderOrBusPhone);

            return Result.Success(await MapDetailAsync(record));
        }
        catch (ArgumentException ex)
        {
            return Result.Failure<DeliveryRecordDetailResult>(ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<DeliveryRecordDetailResult>(ex.Message);
        }
    }

    /// <summary>
    /// Seller triggers the outbound handoff call to the rider/bus for dispatch confirmation.
    /// The call announces the seller's first 6 split digits; the seller enters them in the app
    /// to VERIFY (two-step flow — delivery → DispatchConfirmed), then taps "Dispatch"
    /// (ConfirmDispatchAsync) to move the item to in transit. Entering the code alone never
    /// ships the item; the explicit Dispatch button completes the handoff.
    /// </summary>
    public virtual async Task<Result<DispatchIvrResult>> TriggerDispatchCallAsync(TriggerDispatchCallCommand command)
    {
        // Rate limit check
        var (allowed, reason) = await _rateLimiter.CanPlaceCallAsync();
        if (!allowed)
            return Result.Failure<DispatchIvrResult>(reason ?? "IVR calls are temporarily paused.");

        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<DispatchIvrResult>("Transaction not found.");

        if (transaction.SellerId != command.SellerId)
            return Result.Failure<DispatchIvrResult>("Only the seller can trigger the dispatch call.");

        var record = await _repository.GetDeliveryByTransactionAsync(command.TransactionId);
        if (record is null)
            return Result.Failure<DispatchIvrResult>("No delivery record found. Submit dispatch first.");

        if (record.Status != DeliveryStatus.DispatchPinIssued)
            return Result.Failure<DispatchIvrResult>(
                $"Cannot trigger dispatch call: delivery is in {record.Status} status. Expected DispatchPinIssued.");

        if (string.IsNullOrEmpty(record.SellerPin))
            return Result.Failure<DispatchIvrResult>("Seller PIN not generated. Please re-submit dispatch.");

        try
        {
            // Record the call via IVR gateway
            var callbackUrl = _ivrWebhookUrl;
            var callResult = await _ivrGateway.PlaceOutboundCallAsync(
                record.RiderOrBusPhone,
                fromDisplayNumber: "+2348000000000",
                dtmfTimeoutSeconds: DtmfTimeoutSeconds,
                callbackUrl: callbackUrl,
                announcedPin: record.SellerPin);

            // Store expected PIN for mock gateway
            if (_ivrGateway is MockIvrGateway mockGateway)
            {
                MockIvrGateway.SetExpectedPin(callResult.CallSid, record.SellerPin);
            }

            // Update delivery record
            record.RecordDispatchCallInitiated(callResult.CallSid);
            await _repository.UpdateDeliveryRecordAsync(record);

            // Log the call
            var callLog = new IvrCallLog(
                record.Id, IvrCallLeg.Dispatch, IvrCallDirection.Outbound,
                "+2348000000000", record.RiderOrBusPhone,
                IvrCallResult.NoAnswer, callResult.CallSid,
                disclosurePlayed: true);

            await _repository.AddIvrCallLogAsync(callLog);

            // Log telephony cost (estimated, 0 duration until webhook arrives)
            await LogTelephonyCostAsync(
                record.Id, callResult.CallSid, IvrCallLeg.Dispatch, callDurationMs: 0);

            await _rateLimiter.RecordCallAsync();

            _logger.LogInformation(
                "Dispatch IVR call placed to rider {Phone} for transaction {TxnId}: CallSid={CallSid}",
                record.RiderOrBusPhone, command.TransactionId, callResult.CallSid);

            return Result.Success(new DispatchIvrResult(
                callResult.CallSid,
                record.RiderOrBusPhone,
                record.SellerPin,
                DtmfTimeoutSeconds));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to place dispatch IVR call for transaction {TxnId}", command.TransactionId);
            return Result.Failure<DispatchIvrResult>("Failed to place the dispatch call. Please try again.");
        }
    }

    // ── Delivery IVR Call Leg ────────────────────────────────────────

    /// <summary>
    /// Initiates the delivery IVR leg. For the mock/in-app flow, this records an inbound
    /// call from the rider. In production, this would be triggered by an inbound webhook
    /// when the rider dials the toll-free number.
    /// </summary>
    public virtual async Task<Result<DeliveryIvrInitResult>> InitiateDeliveryCallAsync(TriggerDeliveryCallCommand command)
    {
        var (allowed, reason) = await _rateLimiter.CanPlaceCallAsync();
        if (!allowed)
            return Result.Failure<DeliveryIvrInitResult>(reason ?? "IVR calls are temporarily paused.");

        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<DeliveryIvrInitResult>("Transaction not found.");

        if (transaction.BuyerId != command.BuyerId)
            return Result.Failure<DeliveryIvrInitResult>("Only the buyer can initiate delivery verification.");

        var record = await _repository.GetDeliveryByTransactionAsync(command.TransactionId);
        if (record is null)
            return Result.Failure<DeliveryIvrInitResult>("No delivery record found.");

        if (record.Status != DeliveryStatus.InTransit)
            return Result.Failure<DeliveryIvrInitResult>(
                $"Cannot initiate delivery call: delivery is in {record.Status} status.");

        if (string.IsNullOrEmpty(record.BuyerPin))
            return Result.Failure<DeliveryIvrInitResult>("Buyer PIN not generated. Please contact support.");

        try
        {
            // For mock flow: create a simulated inbound call
            var callSid = MockIvrGateway.CreateInboundCall(record.RiderOrBusPhone, "+2348000000000");
            MockIvrGateway.SetExpectedPin(callSid, record.BuyerPin);

            record.RecordDeliveryCallInitiated(callSid);
            await _repository.UpdateDeliveryRecordAsync(record);

            var callLog = new IvrCallLog(
                record.Id, IvrCallLeg.Delivery, IvrCallDirection.Inbound,
                record.RiderOrBusPhone, "+2348000000000",
                IvrCallResult.NoAnswer, callSid,
                disclosurePlayed: true);

            await _repository.AddIvrCallLogAsync(callLog);

            // Log telephony cost (estimated, 0 duration until webhook arrives)
            await LogTelephonyCostAsync(
                record.Id, callSid, IvrCallLeg.Delivery, callDurationMs: 0);

            await _rateLimiter.RecordCallAsync();

            _logger.LogInformation(
                "Delivery IVR call initiated for transaction {TxnId}: CallSid={CallSid}",
                command.TransactionId, callSid);

            return Result.Success(new DeliveryIvrInitResult(callSid, record.RiderOrBusPhone));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initiate delivery IVR call for transaction {TxnId}", command.TransactionId);
            return Result.Failure<DeliveryIvrInitResult>("Failed to initiate delivery verification. Please try again.");
        }
    }

    /// <summary>
    /// Buyer acknowledges the rider has arrived ("Rider arrived").
    /// Places an OUTBOUND call to the rider announcing the buyer's last-6 delivery code;
    /// the rider reads that code to the buyer in person, and the buyer then enters it in
    /// the app (confirm-delivery) to confirm the handoff. Moves the delivery to
    /// <see cref="DeliveryStatus.RiderArrived"/>.
    /// </summary>
    public virtual async Task<Result<DeliveryIvrInitResult>> RiderIsHereAsync(RiderIsHereCommand command)
    {
        var (allowed, reason) = await _rateLimiter.CanPlaceCallAsync();
        if (!allowed)
            return Result.Failure<DeliveryIvrInitResult>(reason ?? "IVR calls are temporarily paused.");

        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<DeliveryIvrInitResult>("Transaction not found.");

        if (transaction.BuyerId != command.BuyerId)
            return Result.Failure<DeliveryIvrInitResult>("Only the buyer can acknowledge rider arrival.");

        var record = await _repository.GetDeliveryByTransactionAsync(command.TransactionId);
        if (record is null)
            return Result.Failure<DeliveryIvrInitResult>("No delivery record found. Submit dispatch first.");

        if (record.Status != DeliveryStatus.InTransit)
            return Result.Failure<DeliveryIvrInitResult>(
                $"Cannot acknowledge rider arrival: delivery is in {record.Status} status. The rider must be in transit.");

        if (string.IsNullOrEmpty(record.BuyerPin))
            return Result.Failure<DeliveryIvrInitResult>("Buyer delivery code not generated. Please contact support.");

        try
        {
            // Outbound call to the rider that announces the buyer's delivery code.
            var callbackUrl = _ivrWebhookUrl;
            var callResult = await _ivrGateway.PlaceOutboundCallAsync(
                record.RiderOrBusPhone,
                fromDisplayNumber: "+2348000000000",
                dtmfTimeoutSeconds: DtmfTimeoutSeconds,
                callbackUrl: callbackUrl,
                announcedPin: record.BuyerPin);

            // Store expected PIN for the mock gateway so mock DTMF entry for the delivery
            // leg still verifies against the announced code in development.
            if (_ivrGateway is MockIvrGateway mockGateway)
            {
                MockIvrGateway.SetExpectedPin(callResult.CallSid, record.BuyerPin);
            }

            record.RecordRiderArrival(callResult.CallSid);
            await _repository.UpdateDeliveryRecordAsync(record);

            var callLog = new IvrCallLog(
                record.Id, IvrCallLeg.Delivery, IvrCallDirection.Outbound,
                "+2348000000000", record.RiderOrBusPhone,
                IvrCallResult.NoAnswer, callResult.CallSid,
                disclosurePlayed: true);
            await _repository.AddIvrCallLogAsync(callLog);

            await LogTelephonyCostAsync(
                record.Id, callResult.CallSid, IvrCallLeg.Delivery, callDurationMs: 0);

            await _rateLimiter.RecordCallAsync();

            _logger.LogInformation(
                "Rider-arrival call placed to rider {Phone} for transaction {TxnId}: CallSid={CallSid} (buyer code announced)",
                record.RiderOrBusPhone, command.TransactionId, callResult.CallSid);

            // Notify buyer the rider has been called with their code
            try
            {
                await _notificationService.SendAsync(new SendNotificationCommand(
                    transaction.BuyerId, "delivery.rider_arrived", "in-app", transaction.BuyerId.ToString(),
                    "Rider is Here — Confirm Delivery",
                    $"The rider for transaction {transaction.Reference} has arrived. We called them with your " +
                    $"delivery code. When the rider reads it to you, enter it in the app to confirm delivery."));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send rider-arrival notification to buyer {BuyerId}", transaction.BuyerId);
            }

            return Result.Success(new DeliveryIvrInitResult(callResult.CallSid, record.RiderOrBusPhone));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to place rider-arrival call for transaction {TxnId}", command.TransactionId);
            return Result.Failure<DeliveryIvrInitResult>("Failed to call the rider. Please try again.");
        }
    }

    /// <summary>
    /// Re-places the outbound rider-arrival call announcing the buyer's delivery code when the
    /// rider missed the first call or the buyer didn't hear the code ("Re-send rider code").
    /// The delivery stays in <see cref="DeliveryStatus.RiderArrived"/> — this is a soft re-call of
    /// the SAME buyer code, NOT a reissue (which generates a new code for locked deliveries).
    /// </summary>
    public virtual async Task<Result<DeliveryIvrInitResult>> ReAnnounceRiderCodeAsync(ReAnnounceRiderCodeCommand command)
    {
        var (allowed, reason) = await _rateLimiter.CanPlaceCallAsync();
        if (!allowed)
            return Result.Failure<DeliveryIvrInitResult>(reason ?? "IVR calls are temporarily paused.");

        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<DeliveryIvrInitResult>("Transaction not found.");

        if (transaction.BuyerId != command.BuyerId)
            return Result.Failure<DeliveryIvrInitResult>("Only the buyer can re-request the rider call.");

        var record = await _repository.GetDeliveryByTransactionAsync(command.TransactionId);
        if (record is null)
            return Result.Failure<DeliveryIvrInitResult>("No delivery record found. Submit dispatch first.");

        if (record.Status != DeliveryStatus.RiderArrived)
            return Result.Failure<DeliveryIvrInitResult>(
                $"Cannot re-announce the delivery code: delivery is in {record.Status} status. The rider must have arrived first.");

        if (string.IsNullOrEmpty(record.BuyerPin))
            return Result.Failure<DeliveryIvrInitResult>("Buyer delivery code not generated. Please contact support.");

        try
        {
            // Re-place the outbound call announcing the buyer's delivery code to the rider.
            var callbackUrl = _ivrWebhookUrl;
            var callResult = await _ivrGateway.PlaceOutboundCallAsync(
                record.RiderOrBusPhone,
                fromDisplayNumber: "+2348000000000",
                dtmfTimeoutSeconds: DtmfTimeoutSeconds,
                callbackUrl: callbackUrl,
                announcedPin: record.BuyerPin);

            if (_ivrGateway is MockIvrGateway mockGateway)
            {
                MockIvrGateway.SetExpectedPin(callResult.CallSid, record.BuyerPin);
            }

            record.RecordRiderCodeReAnnouncement(callResult.CallSid);
            await _repository.UpdateDeliveryRecordAsync(record);

            var callLog = new IvrCallLog(
                record.Id, IvrCallLeg.Delivery, IvrCallDirection.Outbound,
                "+2348000000000", record.RiderOrBusPhone,
                IvrCallResult.NoAnswer, callResult.CallSid,
                disclosurePlayed: true);
            await _repository.AddIvrCallLogAsync(callLog);

            await LogTelephonyCostAsync(
                record.Id, callResult.CallSid, IvrCallLeg.Delivery, callDurationMs: 0);

            await _rateLimiter.RecordCallAsync();

            _logger.LogInformation(
                "Rider code re-announced to rider {Phone} for transaction {TxnId}: CallSid={CallSid}",
                record.RiderOrBusPhone, command.TransactionId, callResult.CallSid);

            try
            {
                await _notificationService.SendAsync(new SendNotificationCommand(
                    transaction.BuyerId, "delivery.rider_code_reannounced", "in-app", transaction.BuyerId.ToString(),
                    "Delivery Code Re-Sent to Rider",
                    $"We called the rider again for transaction {transaction.Reference}. When the rider reads " +
                    $"the delivery code to you, enter it in the app to confirm delivery."));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send re-announce notification to buyer {BuyerId}", transaction.BuyerId);
            }

            return Result.Success(new DeliveryIvrInitResult(callResult.CallSid, record.RiderOrBusPhone));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to re-announce rider code for transaction {TxnId}", command.TransactionId);
            return Result.Failure<DeliveryIvrInitResult>("Failed to re-call the rider. Please try again.");
        }
    }

    /// <summary>
    /// Processes DTMF digits entered during an IVR call and updates the delivery record.
    /// This is called either via the mock endpoint (development) or the real IVR webhook (production).
    /// Uses the IIvrGateway interface for PIN verification and the repository for efficient
    /// call SID lookups.
    /// </summary>
    public virtual async Task<Result<DtmfVerificationResult>> VerifyDtmfAsync(VerifyIvrDtmfCommand command)
    {
        // Find the delivery record by call SID (efficient O(1) index lookup)
        var record = await _repository.GetDeliveryByCallSidAsync(command.CallSid);
        if (record is null)
            return Result.Failure<DtmfVerificationResult>("Delivery record not found for this call.");

        // Determine the expected PIN based on which leg this is
        string? expectedPin = record.Status switch
        {
            DeliveryStatus.DispatchCallInProgress => record.SellerPin,
            DeliveryStatus.DeliveryCallInProgress => record.BuyerPin,
            _ => null
        };

        if (expectedPin is null)
            return Result.Failure<DtmfVerificationResult>(
                $"Cannot verify DTMF: delivery is in {record.Status} status. No active IVR call leg.");

        // Route verification through the IIvrGateway interface
        var pinMatch = _ivrGateway.VerifyDtmf(command.DtmfDigits, expectedPin);

        try
        {
            bool isDispatchLeg = record.Status == DeliveryStatus.DispatchCallInProgress;

            if (isDispatchLeg)
            {
                // Verify dispatch leg using the gateway interface
                if (!pinMatch)
                {
                    record.TryVerifyDispatchDtmf(command.DtmfDigits);
                    await _repository.UpdateDeliveryRecordAsync(record);
                    await _rateLimiter.RecordMismatchAsync();

                    var remaining = 3 - record.DispatchAttemptCount;

                    // Log the failed attempt with recording (mismatch is still recorded for evidence)
                    var callLogs = await _repository.GetIvrCallLogsByDeliveryAsync(record.Id);
                    var log = callLogs.FirstOrDefault(l => l.ProviderCallSid == command.CallSid);
                    if (log is not null)
                    {
                        var recUrl = await _recordingService.StoreRecordingAsync(null, command.CallSid, "dispatch");
                        log.UpdateResult(IvrCallResult.Mismatch, recordingUrl: recUrl);
                        log.RecordDtmf(command.DtmfDigits);
                        await _repository.UpdateIvrCallLogAsync(log);
                    }

                    _logger.LogWarning(
                        "Dispatch IVR mismatch for transaction {TxnId}: attempt {Attempt}/3",
                        record.TransactionId, record.DispatchAttemptCount);

                    if (record.Status == DeliveryStatus.DispatchLocked)
                    {
                        return Result.Success(new DtmfVerificationResult(false, true,
                            "Maximum attempts exceeded (3/3). Dispatch is locked. Please re-issue the delivery to generate a new code.",
                            0));
                    }

                    return Result.Success(new DtmfVerificationResult(false, false,
                        $"Invalid code. {remaining} attempt(s) remaining.",
                        remaining));
                }

                // Dispatch match — TWO-STEP flow: the code is verified here and the
                // delivery moves to DispatchConfirmed, but the dispatch is NOT yet complete.
                // The app then reveals a "Dispatch" button (ConfirmDispatchAsync) that moves
                // the item to InTransit, so entering a correct code can never silently ship
                // an item — the seller explicitly confirms the handoff.
                record.TryVerifyDispatchDtmf(command.DtmfDigits);
                await _repository.UpdateDeliveryRecordAsync(record);                    // Log the successful call with recording
                    var successLogs = await _repository.GetIvrCallLogsByDeliveryAsync(record.Id);
                    var successLog = successLogs.FirstOrDefault(l => l.ProviderCallSid == command.CallSid);
                    if (successLog is not null)
                    {
                        var recUrl = await _recordingService.StoreRecordingAsync(null, command.CallSid, "dispatch");
                        successLog.UpdateResult(IvrCallResult.Match, recordingUrl: recUrl);
                        successLog.RecordDtmf(command.DtmfDigits);
                        await _repository.UpdateIvrCallLogAsync(successLog);
                    }

                _logger.LogInformation(
                    "Dispatch code verified via IVR for transaction {TxnId} — awaiting seller's Dispatch confirmation",
                    record.TransactionId);

                return Result.Success(new DtmfVerificationResult(true, false, "✓ Code verified! Tap 'Dispatch' to send the item in transit.", 3));
            }
            else
            {
                // Verify delivery leg using the gateway interface
                if (!pinMatch)
                {
                    record.TryVerifyDeliveryDtmf(command.DtmfDigits);
                    await _repository.UpdateDeliveryRecordAsync(record);
                    await _rateLimiter.RecordMismatchAsync();

                    var remaining = 3 - record.DeliveryAttemptCount;

                    var deliverLogs = await _repository.GetIvrCallLogsByDeliveryAsync(record.Id);
                    var dLog = deliverLogs.FirstOrDefault(l => l.ProviderCallSid == command.CallSid);
                    if (dLog is not null)
                    {
                        var recUrl = await _recordingService.StoreRecordingAsync(null, command.CallSid, "delivery");
                        dLog.UpdateResult(IvrCallResult.Mismatch, recordingUrl: recUrl);
                        dLog.RecordDtmf(command.DtmfDigits);
                        await _repository.UpdateIvrCallLogAsync(dLog);
                    }

                    _logger.LogWarning(
                        "Delivery IVR mismatch for transaction {TxnId}: attempt {Attempt}/3",
                        record.TransactionId, record.DeliveryAttemptCount);

                    if (record.Status == DeliveryStatus.DeliveryLocked)
                    {
                        return Result.Success(new DtmfVerificationResult(false, true,
                            "Maximum attempts exceeded (3/3). Delivery is locked. Please contact support.",
                            0));
                    }

                    return Result.Success(new DtmfVerificationResult(false, false,
                        $"Invalid code. {remaining} attempt(s) remaining.",
                        remaining));
                }

                // Delivery match — TWO-STEP flow: the code is verified here and the delivery
                // moves to DeliveryConfirmed, but the transaction is NOT marked Delivered yet.
                // The buyer must then tap "Package Received" (ConfirmDeliveryByPinAsync) to
                // complete the handoff, so a correct code alone never releases funds.
                record.TryVerifyDeliveryDtmf(command.DtmfDigits);
                await _repository.UpdateDeliveryRecordAsync(record);

                var delSuccessLogs = await _repository.GetIvrCallLogsByDeliveryAsync(record.Id);
                var delSuccessLog = delSuccessLogs.FirstOrDefault(l => l.ProviderCallSid == command.CallSid);
                if (delSuccessLog is not null)
                {
                    var recUrl = await _recordingService.StoreRecordingAsync(null, command.CallSid, "delivery");
                    delSuccessLog.UpdateResult(IvrCallResult.Match, recordingUrl: recUrl);
                    delSuccessLog.RecordDtmf(command.DtmfDigits);
                    await _repository.UpdateIvrCallLogAsync(delSuccessLog);
                }

                _logger.LogInformation(
                    "Delivery code verified via IVR for transaction {TxnId} — awaiting buyer's Package Received confirmation",
                    record.TransactionId);

                return Result.Success(new DtmfVerificationResult(true, false, "✓ Code verified! Tap 'Package Received' to complete the delivery.", 3));
            }
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<DtmfVerificationResult>(ex.Message);
        }
    }

    // ── Two-Step: Confirm Dispatch ──────────────────────────────────

    /// <summary>
    /// Seller completes the dispatch AFTER the dispatch code was verified (two-step flow).
    /// Step 1 (VerifyDtmfAsync) verified the code and moved the delivery to DispatchConfirmed;
    /// this step moves it to InTransit and notifies the buyer. The "Dispatch" button is only
    /// revealed to the seller once the delivery is in DispatchConfirmed, so entering a correct
    /// code alone never ships the item — the seller explicitly confirms the handoff.
    /// </summary>
    public virtual async Task<Result<DeliveryRecordDetailResult>> ConfirmDispatchAsync(ConfirmDispatchCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<DeliveryRecordDetailResult>("Transaction not found.");

        if (transaction.SellerId != command.SellerId)
            return Result.Failure<DeliveryRecordDetailResult>("Only the seller can confirm dispatch.");

        var record = await _repository.GetDeliveryByTransactionAsync(command.TransactionId);
        if (record is null)
            return Result.Failure<DeliveryRecordDetailResult>("No delivery record found for this transaction.");

        // The code must have been verified first — the two-step flow never skips step 1.
        if (record.Status != DeliveryStatus.DispatchConfirmed)
            return Result.Failure<DeliveryRecordDetailResult>(
                $"Cannot confirm dispatch: delivery is in {record.Status} status. The dispatch code must be verified first.");

        record.MarkInTransit();
        await _repository.UpdateDeliveryRecordAsync(record);

        _logger.LogInformation(
            "Dispatch confirmed for transaction {TxnId} — item now in transit",
            record.TransactionId);

        // Notify buyer — no code in the message: it is announced to the rider on arrival.
        try
        {
            await _notificationService.SendAsync(new SendNotificationCommand(
                transaction.BuyerId, "delivery.in_transit", "in-app", transaction.BuyerId.ToString(),
                "Item In Transit",
                $"The rider has confirmed pickup for transaction {transaction.Reference}. " +
                $"Your item is on its way. When the rider arrives, tap \"Rider is Here\" in the app " +
                $"and we will call the rider with your delivery code so they can confirm the handoff."));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send in-transit notification to buyer");
        }

        return Result.Success(await MapDetailAsync(record));
    }

    /// <summary>
    /// Reissues a locked delivery record with a new PIN code.
    /// Max 2 reissues allowed per delivery — on 3rd lockout, auto-escalate to admin.
    /// </summary>
    public virtual async Task<Result<ReissueDeliveryResult>> ReissueDeliveryAsync(ReissueDeliveryCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<ReissueDeliveryResult>("Transaction not found.");

        // Both seller (for dispatch lock) and buyer (for delivery lock) can request reissue
        if (transaction.SellerId != command.ActorId && transaction.BuyerId != command.ActorId)
            return Result.Failure<ReissueDeliveryResult>("Only the buyer or seller can request a reissue.");

        var record = await _repository.GetDeliveryByTransactionAsync(command.TransactionId);
        if (record is null)
            return Result.Failure<ReissueDeliveryResult>("No delivery record found.");

        if (record.Status != DeliveryStatus.DispatchLocked && record.Status != DeliveryStatus.DeliveryLocked)
            return Result.Failure<ReissueDeliveryResult>(
                $"Cannot reissue: delivery is in {record.Status} status. It must be locked.");

        try
        {
            var allowed = record.TryReissue(record.Id);
            if (!allowed)
            {
                _logger.LogWarning(
                    "Max reissues exceeded for transaction {TxnId}: count={Count}",
                    command.TransactionId, record.ReissueCount);

                return Result.Failure<ReissueDeliveryResult>(
                    "Maximum reissues (2) exceeded. This delivery has been escalated for manual admin review.");
            }

            // Generate new IVR codes (fixed 111111/111111 in mock mode for full tests)
            var split = GenerateIvrSplit();
            record.SetIvrCodes(split.FullCodeHash, split.SellerPin, split.BuyerPin);

            await _repository.UpdateDeliveryRecordAsync(record);

            _logger.LogInformation(
                "Delivery reissued ({Count}/2) for transaction {TxnId}. New codes generated.",
                record.ReissueCount, command.TransactionId);

            // Notify both parties
            try
            {
                await _notificationService.SendAsync(new SendNotificationCommand(
                    transaction.SellerId, "delivery.reissued", "in-app", transaction.SellerId.ToString(),
                    "Delivery Code Reissued",
                    $"A new dispatch code has been generated for transaction {transaction.Reference}. " +
                    $"Your new 6-digit dispatch code is: {split.SellerPin}. Give this to the rider in person."));

                await _notificationService.SendAsync(new SendNotificationCommand(
                    transaction.BuyerId, "delivery.reissued", "in-app", transaction.BuyerId.ToString(),
                    "Delivery Code Reissued",
                    $"A new delivery code has been generated for transaction {transaction.Reference}. " +
                    $"Your new 6-digit delivery code is: {split.BuyerPin}. Share this with the rider ONLY at delivery."));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send reissue notifications");
            }

            return Result.Success(new ReissueDeliveryResult(true, split.SellerPin, split.BuyerPin,
                $"Delivery reissued successfully (reissue #{record.ReissueCount}). New codes sent to both parties."));
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<ReissueDeliveryResult>(ex.Message);
        }
    }

    // ── Two-Step: Verify Delivery Code ─────────────────────────────

    /// <summary>
    /// Buyer verifies the rider-announced delivery code WITHOUT completing the delivery
    /// (two-step flow). A correct code moves the delivery to DeliveryConfirmed and the app
    /// then reveals the "Package Received" button that completes the handoff — so entering
    /// the right code alone never releases the escrow; the buyer explicitly confirms receipt.
    /// Accepts both the rider-announced buyer code and the legacy 6-digit PIN (backward compat).
    /// </summary>
    public virtual async Task<Result<DtmfVerificationResult>> VerifyDeliveryCodeAsync(VerifyDeliveryCodeCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<DtmfVerificationResult>("Transaction not found.");

        if (transaction.BuyerId != command.BuyerId)
            return Result.Failure<DtmfVerificationResult>("Only the buyer can verify the delivery code.");

        var record = await _repository.GetDeliveryByTransactionAsync(command.TransactionId);
        if (record is null)
            return Result.Failure<DtmfVerificationResult>("No delivery record found for this transaction.");

        // Only after the rider arrived (RiderArrived) — the code is announced to the rider
        // on arrival, so before that the buyer has no code to enter.
        if (!record.CanConfirmDeliveryNow)
            return Result.Failure<DtmfVerificationResult>(
                $"Cannot verify delivery code: delivery is in {record.Status} status. The rider must have arrived first.");

        var trimmedCode = command.Code?.Trim() ?? "";

        bool codeCorrect;
        try
        {
            codeCorrect = record.TryConfirmDelivery(trimmedCode);
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<DtmfVerificationResult>(ex.Message);
        }

        await _repository.UpdateDeliveryRecordAsync(record);

        if (!codeCorrect)
        {
            _logger.LogWarning(
                "Failed delivery-code attempt #{Attempt} for transaction {Ref} ({TxnId})",
                record.PinAttemptCount, transaction.Reference, transaction.Id);

            if (record.FlaggedForReview)
            {
                return Result.Success(new DtmfVerificationResult(false, true,
                    "Too many invalid codes. This delivery has been flagged for review. Please contact support.",
                    0));
            }

            return Result.Success(new DtmfVerificationResult(false, false,
                $"Invalid code. {5 - record.PinAttemptCount} attempt(s) remaining.",
                5 - record.PinAttemptCount));
        }

        _logger.LogInformation(
            "Delivery code verified for transaction {TxnId} — awaiting buyer's Package Received confirmation",
            record.TransactionId);

        return Result.Success(new DtmfVerificationResult(true, false,
            "✓ Code verified! Tap 'Package Received' to complete the delivery.", 5));
    }

    // ── Legacy PIN Flow ────────────────────────────────────────────

    /// <summary>
    /// Completes the delivery ("Package Received").
    /// Two-step flow: the code was verified by <see cref="VerifyDeliveryCodeAsync"/> and the delivery
    /// is already DeliveryConfirmed — this just marks the transaction Delivered. Legacy one-shot
    /// flow: if the delivery is still in RiderArrived, the PIN is verified inline (backward compat).
    /// </summary>
    public virtual async Task<Result<DeliveryRecordDetailResult>> ConfirmDeliveryByPinAsync(ConfirmDeliveryByPinCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<DeliveryRecordDetailResult>("Transaction not found.");

        if (transaction.BuyerId != command.BuyerId)
            return Result.Failure<DeliveryRecordDetailResult>("Only the buyer can confirm delivery.");

        var record = await _repository.GetDeliveryByTransactionAsync(command.TransactionId);
        if (record is null)
            return Result.Failure<DeliveryRecordDetailResult>("No delivery record found for this transaction.");

        // Two-step flow: the delivery code was already verified by VerifyDeliveryCodeAsync
        // (delivery → DeliveryConfirmed); the "Package Received" button simply completes it.
        // Legacy one-shot flow: still in RiderArrived — verify the PIN/code inline.
        if (record.Status != DeliveryStatus.DeliveryConfirmed)
        {
            // Confirmation is allowed in the legacy pre-arrival windows AND after the buyer
            // acknowledged the rider arrived (RiderArrived) — the code the rider read to them.
            if (!record.CanConfirmDeliveryNow)
                return Result.Failure<DeliveryRecordDetailResult>(
                    $"Cannot confirm delivery: delivery is in {record.Status} status.");

            if (string.IsNullOrEmpty(record.DeliveryPin))
                return Result.Failure<DeliveryRecordDetailResult>("Delivery PIN has not been generated.");

            var trimmedPin = command.Pin?.Trim() ?? "";

            bool pinCorrect;
            try
            {
                pinCorrect = record.TryConfirmDelivery(trimmedPin);
            }
            catch (InvalidOperationException ex)
            {
                return Result.Failure<DeliveryRecordDetailResult>(ex.Message);
            }

            if (!pinCorrect)
            {
            await _repository.UpdateDeliveryRecordAsync(record);

            _logger.LogWarning(
                "Failed legacy PIN attempt #{Attempt} for transaction {Ref} ({TxnId})",
                record.PinAttemptCount, transaction.Reference, transaction.Id);

            if (record.FlaggedForReview)
            {
                try
                {
                    await _notificationService.SendAsync(new SendNotificationCommand(
                        Guid.Empty, "delivery.pin.flagged", "in-app", "admin-broadcast",
                        "⚠️ Delivery PIN Flagged — Action Required",
                        $"Delivery PIN exceeded maximum attempts for transaction {transaction.Reference}."));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to send admin alert");
                }

                return Result.Failure<DeliveryRecordDetailResult>(
                    "Too many invalid PIN attempts. This delivery has been flagged for review. " +
                    "Please contact support.");
            }

            return Result.Failure<DeliveryRecordDetailResult>(
                $"Invalid delivery PIN ({5 - record.PinAttemptCount} attempts remaining). " +
                $"Please check with the seller or rider.");
            }
        }

        await _repository.UpdateDeliveryRecordAsync(record);
        transaction.MarkDelivered();
        await _repository.UpdateAsync(transaction);

        try
        {
            await _notificationService.SendAsync(new SendNotificationCommand(
                transaction.SellerId, "delivery.confirmed", "in-app", transaction.SellerId.ToString(),
                "Delivery Confirmed",
                $"Buyer has confirmed delivery for transaction {transaction.Reference}."));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send delivery confirmation notification to seller");
        }

        return Result.Success(await MapDetailAsync(record));
    }

    // ── IVR Webhook Handler ──────────────────────────────────────────

    /// <summary>
    /// Prefix of the failure returned when a callback arrives for a call SID this system does not
    /// know. Shared so the webhook endpoint can acknowledge such callbacks (200) instead of
    /// returning an error the provider would retry forever.
    /// </summary>
    public const string UnknownCallSidError = "No delivery record found for call SID";

    /// <summary>
    /// Path of the IVR webhook endpoint. Kept unversioned and stable because it is configured in
    /// external telephony providers; see <c>IvrWebhookController</c>.
    /// </summary>
    public const string IvrWebhookPath = "/api/delivery/ivr-webhook";

    /// <summary>
    /// Processes a webhook callback from the telephony provider (Africa's Talking / Twilio).
    /// When a call completes, the provider sends a webhook with the recording URL.
    /// This method downloads the recording, stores it in MinIO, and updates the
    /// delivery record and IVR call log with the MinIO URL.
    /// </summary>
    /// <param name="callSid">The provider's call SID for the completed call.</param>
    /// <param name="providerRecordingUrl">
    /// Recording URL from the telephony provider. May be null (Asterisk ARI path) — recording
    /// is optional; the call-log outcome/duration and the cost updates still apply.
    /// </param>
    /// <param name="callDurationMs">Optional call duration in milliseconds.</param>
    /// <param name="result">
    /// Optional outcome stamped on the IVR call log (e.g. <see cref="IvrCallResult.Dropped"/> for
    /// a hangup observed via Asterisk ARI). When null, the existing result is kept.
    /// </param>
    /// <param name="disclosurePlayed">Whether the warning disclosure was played during the call.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>Success if the call log/cost were updated for the completed call.</returns>
    public virtual async Task<Result> ProcessIvrWebhookAsync(
        string callSid,
        string? providerRecordingUrl = null,
        int? callDurationMs = null,
        IvrCallResult? result = null,
        bool disclosurePlayed = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(callSid))
            return Result.Failure("Call SID is required.");

        try
        {
            // Find the delivery record by call SID
            var record = await _repository.GetDeliveryByCallSidAsync(callSid);
            if (record is null)
                return Result.Failure($"{UnknownCallSidError}: {callSid}");

            // Determine which leg this call belongs to
            var leg = callSid == record.DispatchCallSid ? "dispatch" : "delivery";

            // Recording is optional (the Asterisk ARI path has no provider-hosted URL).
            string? recordingUrl = null;
            if (!string.IsNullOrEmpty(providerRecordingUrl))
            {
                // Store the recording in MinIO
                recordingUrl = await _recordingService.StoreRecordingAsync(
                    providerRecordingUrl, callSid, leg, cancellationToken);

                if (recordingUrl is null)
                {
                    _logger.LogWarning(
                        "Failed to store IVR recording for call {CallSid}, but proceeding with provider URL",
                        callSid);
                    recordingUrl = providerRecordingUrl;
                }

                // Update the delivery record with the recording URL
                if (leg == "dispatch")
                {
                    record.SetDispatchRecordingUrl(recordingUrl);
                }
                else
                {
                    record.SetDeliveryRecordingUrl(recordingUrl);
                }
                await _repository.UpdateDeliveryRecordAsync(record);
            }

            // Update the IVR call log with the outcome, duration and (optional) recording URL
            var callLogs = await _repository.GetIvrCallLogsByDeliveryAsync(record.Id);
            var callLog = callLogs.FirstOrDefault(l => l.ProviderCallSid == callSid);
            if (callLog is not null)
            {
                callLog.UpdateResult(result ?? callLog.Result, callDurationMs, recordingUrl);
                await _repository.UpdateIvrCallLogAsync(callLog);
            }

            // Update telephony cost with actual duration
            if (callDurationMs.HasValue && callDurationMs.Value > 0)
            {
                var legEnum = leg == "dispatch" ? IvrCallLeg.Dispatch : IvrCallLeg.Delivery;
                var costLogs = await _repository.GetTelephonyCostLogsByDeliveryAsync(record.Id);
                var costLog = costLogs.FirstOrDefault(c => c.CallSid == callSid);
                if (costLog is not null)
                {
                    // Recalculate cost with actual duration
                    var provider = GetActiveProviderName();
                    var ratePerMinute = TelephonyProviderRates.GetRate(provider);
                    var actualCost = TelephonyCostLog.CalculateCost(callDurationMs.Value, ratePerMinute);

                    costLog.SetDurationCost(actualCost, "Cost recalculated with actual call duration from webhook");
                    await _repository.UpdateTelephonyCostLogAsync(costLog);
                }
                else
                {
                    // No cost log existed yet (backup: log now)
                    await LogTelephonyCostAsync(
                        record.Id, callSid, legEnum, callDurationMs.Value);
                }
            }

            _logger.LogInformation(
                "IVR webhook processed for call {CallSid} ({Leg} leg): recording stored at {Url}",
                callSid, leg, recordingUrl);

            return Result.Success();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process IVR webhook for call {CallSid}", callSid);
            return Result.Failure($"Failed to process IVR webhook: {ex.Message}");
        }
    }

    // ── Still Waiting ────────────────────────────────────────────────

    /// <summary>
    /// Buyer pings "still waiting" — extends the overdue timer without changing status.
    /// </summary>
    public virtual async Task<Result<DeliveryRecordDetailResult>> PingStillWaitingAsync(PingStillWaitingCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<DeliveryRecordDetailResult>("Transaction not found.");

        if (transaction.BuyerId != command.BuyerId)
            return Result.Failure<DeliveryRecordDetailResult>("Only the buyer can ping still-waiting.");

        var record = await _repository.GetDeliveryByTransactionAsync(command.TransactionId);
        if (record is null)
            return Result.Failure<DeliveryRecordDetailResult>("No delivery record found for this transaction.");

        if (record.Status is not DeliveryStatus.DispatchConfirmed and not DeliveryStatus.InTransit)
            return Result.Failure<DeliveryRecordDetailResult>("Still waiting ping is only valid while delivery is in transit.");

        try
        {
            record.PingStillWaiting();
            await _repository.UpdateDeliveryRecordAsync(record);

            _logger.LogInformation(
                "Still-waiting ping recorded for transaction {TxnId} (ping #{Count})",
                command.TransactionId, record.GetStillWaitingPings().Count);

            return Result.Success(await MapDetailAsync(record));
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<DeliveryRecordDetailResult>(ex.Message);
        }
    }

    // ── Return Flow (unchanged) ─────────────────────────────────────

    public virtual async Task<Result<ReturnRecordResult>> InitiateReturnAsync(InitiateReturnCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<ReturnRecordResult>("Transaction not found.");

        if (!Enum.TryParse<FaultParty>(command.FaultParty, true, out var faultParty))
            return Result.Failure<ReturnRecordResult>("Invalid fault party.");
        if (!Enum.TryParse<CostResponsibility>(command.CostResponsibility, true, out var costResponsibility))
            return Result.Failure<ReturnRecordResult>("Invalid cost responsibility.");

        var existing = await _repository.GetReturnByTransactionAsync(command.TransactionId);
        if (existing is not null)
            return Result.Failure<ReturnRecordResult>("A return record already exists for this transaction.");

        try
        {
            var record = new ReturnRecord(
                command.TransactionId, command.DisputeId, faultParty, costResponsibility, command.ReturnDeadline);
            await _repository.AddReturnRecordAsync(record);
            return Result.Success(MapReturn(record));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initiate return for transaction {TxnId}", command.TransactionId);
            return Result.Failure<ReturnRecordResult>("An error occurred while initiating the return.");
        }
    }

    public virtual async Task<Result<ReturnRecordResult>> SubmitReturnDispatchAsync(SubmitReturnDispatchCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null) return Result.Failure<ReturnRecordResult>("Transaction not found.");
        if (transaction.BuyerId != command.BuyerId) return Result.Failure<ReturnRecordResult>("Only the buyer can submit return dispatch.");

        var record = await _repository.GetReturnByTransactionAsync(command.TransactionId);
        if (record is null) return Result.Failure<ReturnRecordResult>("No return record found.");
        if (record.Status != ReturnStatus.ReturnRequired) return Result.Failure<ReturnRecordResult>($"Cannot submit return dispatch: return is in {record.Status} status.");

        try
        {
            var pin = GenerateLegacyPin(); // fixed 111111 in mock mode for full tests
            record.SubmitReturnDispatch(command.RiderOrBusName, command.RiderOrBusPhone, command.PickupStationName, pin, command.HandoffPhotoUrl, command.HandoffPhotoTakenAt, command.WarningDisplayed);
            await _repository.UpdateReturnRecordAsync(record);
            try { await _notificationService.SendAsync(new SendNotificationCommand(transaction.SellerId, "return.dispatched", "in-app", transaction.SellerId.ToString(), "Return Dispatched", $"Return PIN: {pin}.")); } catch { }
            return Result.Success(MapReturn(record));
        }
        catch (ArgumentException ex) { return Result.Failure<ReturnRecordResult>(ex.Message); }
        catch (InvalidOperationException ex) { return Result.Failure<ReturnRecordResult>(ex.Message); }
    }

    public virtual async Task<Result<ReturnRecordResult>> ConfirmReturnReceiptByPinAsync(ConfirmReturnReceiptByPinCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null) return Result.Failure<ReturnRecordResult>("Transaction not found.");
        if (transaction.SellerId != command.SellerId) return Result.Failure<ReturnRecordResult>("Only the seller can confirm return receipt.");

        var record = await _repository.GetReturnByTransactionAsync(command.TransactionId);
        if (record is null) return Result.Failure<ReturnRecordResult>("No return record found.");
        if (record.Status != ReturnStatus.ReturnDispatchSubmitted) return Result.Failure<ReturnRecordResult>($"Cannot confirm return receipt: return is in {record.Status} status.");

        var trimmedPin = command.Pin?.Trim() ?? "";
        if (record.ReturnPin != trimmedPin)
        {
            _logger.LogWarning("Failed return PIN attempt for transaction {Ref}", transaction.Reference);
            return Result.Failure<ReturnRecordResult>("Invalid return PIN.");
        }

        try
        {
            record.ConfirmReturnReceipt(trimmedPin);
            await _repository.UpdateReturnRecordAsync(record);
            return Result.Success(MapReturn(record));
        }
        catch (InvalidOperationException ex) { return Result.Failure<ReturnRecordResult>(ex.Message); }
    }

    public virtual async Task<Result<ReturnRecordResult>> DisputeReturnConditionAsync(DisputeReturnConditionCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null) return Result.Failure<ReturnRecordResult>("Transaction not found.");
        if (transaction.SellerId != command.SellerId) return Result.Failure<ReturnRecordResult>("Only the seller can dispute return condition.");

        var record = await _repository.GetReturnByTransactionAsync(command.TransactionId);
        if (record is null) return Result.Failure<ReturnRecordResult>("No return record found.");

        try { record.DisputeReturnCondition(); await _repository.UpdateReturnRecordAsync(record); return Result.Success(MapReturn(record)); }
        catch (InvalidOperationException ex) { return Result.Failure<ReturnRecordResult>(ex.Message); }
    }

    // ── Query Methods ───────────────────────────────────────────────

    public virtual async Task<DeliveryRecordDetailResult?> GetDeliveryByTransactionAsync(Guid transactionId)
    {
        var record = await _repository.GetDeliveryByTransactionAsync(transactionId);
        return record is not null ? await MapDetailAsync(record) : null;
    }

    public virtual async Task<ReturnRecordResult?> GetReturnByTransactionAsync(Guid transactionId)
    {
        var record = await _repository.GetReturnByTransactionAsync(transactionId);
        return record is not null ? MapReturn(record) : null;
    }

    public virtual async Task<IReadOnlyList<RiderReputationResult>> GetAllRidersAsync()
    {
        var riders = await _repository.GetAllRidersAsync();
        return riders.Select(MapRider).ToList();
    }

    public virtual async Task<IReadOnlyList<DeliveryRecordDetailResult>> GetDeliveriesBatchAsync(IReadOnlyList<Guid> transactionIds)
    {
        if (transactionIds.Count == 0) return [];
        var records = await _repository.GetDeliveriesByTransactionIdsAsync(transactionIds);
        return records.Select(r => MapDetail(r)).ToList();
    }

    public virtual async Task<IReadOnlyList<ReturnRecordResult>> GetReturnsBatchAsync(IReadOnlyList<Guid> transactionIds)
    {
        if (transactionIds.Count == 0) return [];
        var records = await _repository.GetReturnsByTransactionIdsAsync(transactionIds);
        return records.Select(MapReturn).ToList();
    }

    public static TimeSpan GetGracePeriod(DispatchType type) => type switch
    {
        DispatchType.BusPark => BusParkGracePeriod,
        DispatchType.InformalRider => InformalRiderGracePeriod,
        DispatchType.FormalCourier => FormalCourierGracePeriod,
        _ => InformalRiderGracePeriod
    };

    public static TimeSpan GetStillWaitingExtension() => StillWaitingExtension;
    public static decimal GetHighValueThreshold() => HighValueThreshold;

    // ── Mapping ─────────────────────────────────────────────────────

    // FullCodeHash is intentionally not projected — it never leaves the server.
    // See the security note on DeliveryRecordDetailResult in Application/DTOs.cs.
    /// <summary>
    /// Maps a delivery record to its client-facing detail, including the outcome of the most
    /// recent dispatch-leg IVR call.
    /// </summary>
    /// <remarks>
    /// The call outcome is read from <see cref="IvrCallLog"/> rather than stored on the record.
    /// IvrCallLog is already the append-only audit table for exactly this fact, so a second copy
    /// on delivery_record would be a second source of truth that could disagree with the
    /// evidence a dispute would actually be argued from. See the note on the DTO.
    /// </remarks>
    private async Task<DeliveryRecordDetailResult> MapDetailAsync(DeliveryRecord r)
    {
        var latestDispatchCall = await _repository.GetLatestIvrCallLogAsync(r.Id, IvrCallLeg.Dispatch);
        return MapDetail(r, latestDispatchCall);
    }

    private static DeliveryRecordDetailResult MapDetail(DeliveryRecord r, IvrCallLog? latestDispatchCall = null) => new(
        r.Id, r.TransactionId, r.Status.ToString(), r.DispatchType.ToString(),
        r.RiderOrBusName, r.RiderOrBusPhone, r.PickupStationName, r.PickupStationAddress,
        r.FormalCourierName, r.FormalCourierTrackingCode,
        r.HandoffPhotoUrl, r.HandoffPhotoTakenAt,
        r.DispatchedAt, r.ConfirmedAt,
        r.GetStillWaitingPings().Count, r.LastStillWaitingPing(),
        r.PinAttemptCount, r.FlaggedForReview, r.FlaggedReviewReason,
        r.CreatedAt,
        r.SellerPin, r.BuyerPin,
        r.DispatchAttemptCount, r.DeliveryAttemptCount,
        r.DispatchCallSid, r.DeliveryCallSid,
        r.DispatchCallRecordingUrl, r.DeliveryCallRecordingUrl,
        r.DispatchConfirmedAt, r.LockedReason, r.ReissueCount,
        !r.HasExceededMaxReissues,
        r.WarningDisplayed, r.WarningDisplayedAt,
        r.InformalAcknowledged, r.InformalAcknowledgedAt,
        latestDispatchCall?.Result.ToString(), latestDispatchCall?.CreatedAt);

    private static ReturnRecordResult MapReturn(ReturnRecord r) => new(
        r.Id, r.TransactionId, r.DisputeId, r.Status.ToString(),
        r.FaultParty.ToString(), r.CostResponsibility.ToString(),
        r.ReturnDeadline, r.RiderOrBusName, r.RiderOrBusPhone,
        r.PickupStationName, r.HandoffPhotoUrl, r.DispatchedAt,
        r.ConfirmedAt, r.SellerDisputedCondition, r.CreatedAt);

    private static RiderReputationResult MapRider(RiderReputation r) => new(
        r.Id, r.PhoneNumber, r.TotalDeliveriesCount,
        r.DisputedDeliveriesCount, r.DisputeRatio, r.LastUsedAt);
}
