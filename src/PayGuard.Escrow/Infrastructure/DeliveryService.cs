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
    private readonly TimeSpan _dispatchCodeTtl;
    private readonly ILogger<DeliveryService> _logger;

    private static readonly decimal HighValueThreshold = 500_000m;
    private static readonly TimeSpan BusParkGracePeriod = TimeSpan.FromHours(36);
    private static readonly TimeSpan InformalRiderGracePeriod = TimeSpan.FromHours(48);
    private static readonly TimeSpan FormalCourierGracePeriod = TimeSpan.FromHours(72);
    private static readonly TimeSpan StillWaitingExtension = TimeSpan.FromHours(24);
    private static readonly int DtmfTimeoutSeconds = 8;

    /// <summary>Default lifetime of a minted-but-unsubmitted dispatch split.</summary>
    public const int DefaultDispatchCodeTtlMinutes = 60;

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

        // How long a minted-but-unsubmitted dispatch split stays usable. Minting moved ahead of
        // form completion (DEC-5), so a split can sit on a record with the form never finished.
        // The default is deliberately generous: the cost of a short window is a seller who
        // legitimately reopens the form burning one of only two reissues, which is a far worse
        // failure than a stale code remaining valid a little longer.
        _dispatchCodeTtl = TimeSpan.FromMinutes(
            ReadPositiveInt(configuration, "Delivery:DispatchCodeTtlMinutes", DefaultDispatchCodeTtlMinutes));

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
    /// Reads a positive integer setting, falling back to <paramref name="fallback"/> when it is
    /// absent or unusable. A zero or negative TTL would expire every split the instant it was
    /// minted, so a bad value is treated as "not configured" rather than obeyed.
    /// </summary>
    private static int ReadPositiveInt(IConfiguration configuration, string key, int fallback)
    {
        var raw = configuration[key];
        return int.TryParse(raw, out var parsed) && parsed > 0 ? parsed : fallback;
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
    /// Opens the seller's dispatch form, minting the 12-digit split up front (DEC-5).
    /// </summary>
    /// <remarks>
    /// Minting used to happen inside <see cref="SubmitDispatchAsync"/>, which made the spec's
    /// slip instruction unsatisfiable: the photo is taken <i>during</i> form completion, so a
    /// code that only came into existence on submit could not appear in it. The seller can now
    /// see their own six digits while filling the form in, write them on a slip and put that in
    /// the photo, and the submitted dispatch reuses this same split.
    ///
    /// The buyer half is minted and stored here but never returned. Only the seller's own half
    /// leaves this method, because only their half is what they are asked to write down.
    ///
    /// Reopening the form is idempotent while the split is still fresh: the same code comes
    /// back, so a seller who closes the form and returns does not invalidate the photo they
    /// already took. Past <c>Delivery:DispatchCodeTtlMinutes</c> the split is replaced, charging
    /// the §7 reissue cap — without that, every abandoned form would leave a live code behind.
    /// </remarks>
    public virtual async Task<Result<DispatchFormCodeResult>> OpenDispatchFormAsync(OpenDispatchFormCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<DispatchFormCodeResult>("Transaction not found.");

        if (transaction.SellerId != command.SellerId)
            return Result.Failure<DispatchFormCodeResult>("Only the seller can open the dispatch form for this transaction.");

        if (transaction.Status != TransactionStatus.Funded)
            return Result.Failure<DispatchFormCodeResult>(
                $"Cannot open dispatch form: transaction is in {transaction.Status} status. Funds must be confirmed.");

        var existing = await _repository.GetDeliveryByTransactionAsync(command.TransactionId);
        if (existing is not null && existing.Status != DeliveryStatus.AwaitingDispatch)
            return Result.Failure<DispatchFormCodeResult>("Dispatch has already been submitted for this transaction.");

        var reissued = false;

        if (existing is not null)
        {
            if (existing.IsDispatchFormExpired(_dispatchCodeTtl))
            {
                if (!existing.TryReissueExpiredDispatchSplit())
                    return Result.Failure<DispatchFormCodeResult>(
                        "Maximum reissues (2) exceeded for this transaction. Contact support to complete your dispatch.");

                _logger.LogWarning(
                    "Expired dispatch split replaced for transaction {TxnId} (reissue {Count}/2)",
                    command.TransactionId, existing.ReissueCount);
                reissued = true;
            }
            else if (existing.HasIvrSplit)
            {
                // Still fresh — hand back the same code so a photo already taken against it
                // stays valid.
                return Result.Success(new DispatchFormCodeResult(
                    existing.SellerPin!,
                    Reissued: false,
                    ExpiresAt: (existing.IvrCodeIssuedAt ?? DateTime.UtcNow) + _dispatchCodeTtl,
                    Message: "Existing dispatch code returned. Use these same 6 digits in the handoff photo."));
            }
        }

        var record = existing ?? new DeliveryRecord(command.TransactionId, transaction.Amount);
        var split = GenerateIvrSplit();
        record.SetIvrCodes(split.FullCodeHash, split.SellerPin, split.BuyerPin);

        if (existing is null)
            await _repository.AddDeliveryRecordAsync(record);
        else
            await _repository.UpdateDeliveryRecordAsync(record);

        // Both parties are told a code is ready so neither is scrambling at handoff time, per
        // Dispatch Architecture §3.1. The digits themselves are not put in the notification —
        // notification bodies are previewed on lock screens, and the halves are meant to be
        // read out of the app by their owner.
        await NotifyPartiesOfPreIssuedCodeAsync(transaction, reissued);

        return Result.Success(new DispatchFormCodeResult(
            split.SellerPin,
            reissued,
            DateTime.UtcNow + _dispatchCodeTtl,
            reissued
                ? "Your previous dispatch code expired. Use these new 6 digits in the handoff photo."
                : "Write these 6 digits on a slip and include the slip in the handoff photo."));
    }

    /// <summary>
    /// Tells both parties their half of the split is ready. Best-effort: a notification failure
    /// must not stop the seller from opening their form.
    /// </summary>
    private async Task NotifyPartiesOfPreIssuedCodeAsync(Transaction transaction, bool reissued)
    {
        var type = reissued ? "delivery.code_reissued" : "delivery.code_ready";
        var title = reissued ? "Your delivery code changed" : "Your delivery code is ready";
        var body = reissued
            ? "Your delivery code for this transaction has changed. Open the app to see your new 6 digits."
            : "Your half of the delivery code is available in the app. Keep it to yourself until delivery.";

        try
        {
            await _notificationService.SendAsync(new SendNotificationCommand(
                transaction.BuyerId, type, "in-app", transaction.Id.ToString(), title, body));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to notify buyer of pre-issued delivery code for {TxnId}", transaction.Id);
        }
    }

    /// <summary>
    /// Seller submits dispatch details for a funded escrow transaction.
    /// Reuses the split minted by <see cref="OpenDispatchFormAsync"/> when the form was opened,
    /// and mints one on the spot if it was not. Validates the handoff photo requirement, upserts
    /// rider reputation, and notifies the buyer. Returns the record projected with the seller's
    /// own half of the split.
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

        if (dispatchType == DispatchType.FormalCourier && string.IsNullOrWhiteSpace(command.FormalCourierName))
            return Result.Failure<DeliveryRecordDetailResult>("Courier service name is required for formal courier dispatch.");

        if (dispatchType == DispatchType.FormalCourier && string.IsNullOrWhiteSpace(command.FormalCourierTrackingCode))
            return Result.Failure<DeliveryRecordDetailResult>("Tracking code is required for formal courier dispatch.");

        if (dispatchType != DispatchType.FormalCourier && string.IsNullOrWhiteSpace(command.RiderOrBusName))
            return Result.Failure<DeliveryRecordDetailResult>("Rider or bus name is required.");

        if (dispatchType != DispatchType.FormalCourier && string.IsNullOrWhiteSpace(command.RiderOrBusPhone))
            return Result.Failure<DeliveryRecordDetailResult>("Rider or bus phone number is required.");

        // Every dispatch type needs a handoff photo. Enforced here as well as in the domain so
        // an omitted photo is a validation failure the caller can act on, not an exception from
        // deep inside the aggregate.
        if (string.IsNullOrWhiteSpace(command.HandoffPhotoUrl))
            return Result.Failure<DeliveryRecordDetailResult>("Handoff photo is required for every dispatch type.");

        try
        {
            var record = existing ?? new DeliveryRecord(command.TransactionId, transaction.Amount);
            var legacyPin = GenerateLegacyPin();

            record.SubmitDispatch(
                dispatchType,
                command.RiderOrBusName ?? string.Empty,
                command.RiderOrBusPhone ?? string.Empty,
                command.PickupStationName,
                command.PickupStationAddress,
                command.FormalCourierName,
                command.FormalCourierTrackingCode,
                legacyPin,
                command.HandoffPhotoUrl,
                command.HandoffPhotoTakenAt,
                command.InformalAcknowledged,
                command.WarningDisplayed,
                command.FormalCourierDeliveryType);

            // Reuse the split minted when the form was opened (DEC-5). This is the whole point
            // of minting early: the seller photographed a slip carrying these digits, so
            // generating a new code here would invalidate the evidence in their own photo. If the
            // form was never opened — an older client, or the mock flow — mint on the spot so the
            // dispatch leg still has a code to verify against.
            if (dispatchType != DispatchType.FormalCourier)
            {
                if (!record.HasIvrSplit)
                {
                    // Fixed 111111/111111 in mock mode for full tests.
                    var split = GenerateIvrSplit();
                    record.SetIvrCodes(split.FullCodeHash, split.SellerPin, split.BuyerPin);
                    _logger.LogInformation(
                        "Dispatch submitted without a pre-opened form; minted split on submit for {TxnId}",
                        command.TransactionId);
                }
                else
                {
                    // Refresh the issue timestamp: the split is no longer an abandoned form's, it is
                    // now attached to a completed dispatch.
                    record.SetIvrCodes(record.FullCodeHash!, record.SellerPin!, record.BuyerPin!);
                }
            }

            if (existing is null)
                await _repository.AddDeliveryRecordAsync(record);
            else
                await _repository.UpdateDeliveryRecordAsync(record);

            if (dispatchType != DispatchType.FormalCourier && !string.IsNullOrWhiteSpace(command.RiderOrBusPhone))
            {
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
            }

            if (dispatchType == DispatchType.FormalCourier)
            {
                // Formal couriers skip split-code verification and mark Dispatched immediately
                transaction.MarkInProgress();
                await _repository.UpdateAsync(transaction);

                try
                {
                    await _notificationService.SendAsync(new SendNotificationCommand(
                        transaction.BuyerId, "delivery.dispatched", "in-app", transaction.BuyerId.ToString(),
                        "Item Dispatched",
                        $"The seller has dispatched your item via {command.FormalCourierName} " +
                        $"(Tracking: {command.FormalCourierTrackingCode}) for transaction {transaction.Reference}. " +
                        $"Once the package arrives, tap \"Package Received\" in the app and upload before and after opening photos."));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to send dispatch notification to buyer {BuyerId}", transaction.BuyerId);
                }
            }

            _logger.LogInformation(
                "Dispatch submitted for transaction {Ref} ({TxnId}) — type={Type}, rider={Rider}, IVR codes generated",
                transaction.Reference, transaction.Id, command.DispatchType, command.RiderOrBusPhone);

            return Result.Success(await MapDetailAsync(record, PinScope.Seller));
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
    /// Buyer taps "Rider Arrived" and confirms Proceed. Triggers an outbound call to the rider
    /// announcing the buyer's 6-digit delivery code (<see cref="DeliveryRecord.BuyerPin"/>) so the
    /// rider can read it aloud to the buyer for in-app entry.
    /// </summary>
    public virtual async Task<Result<DeliveryIvrInitResult>> TriggerRiderArrivalCallAsync(TriggerRiderArrivalCallCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<DeliveryIvrInitResult>("Transaction not found.");

        if (transaction.BuyerId != command.BuyerId)
            return Result.Failure<DeliveryIvrInitResult>("Only the buyer can mark the rider as arrived.");

        var record = await _repository.GetDeliveryByTransactionAsync(command.TransactionId);
        if (record is null)
            return Result.Failure<DeliveryIvrInitResult>("No delivery record found for this transaction.");

        if (record.DispatchType == DispatchType.FormalCourier)
            return Result.Failure<DeliveryIvrInitResult>("Formal courier shipments use Package Received directly instead of rider verification calls.");

        if (record.Status is not (DeliveryStatus.InTransit or DeliveryStatus.DeliveryCallInProgress or DeliveryStatus.RiderArrived))
            return Result.Failure<DeliveryIvrInitResult>(
                $"Cannot mark rider arrived: delivery is in {record.Status} status. The item must be in transit first.");

        if (string.IsNullOrEmpty(record.BuyerPin))
            return Result.Failure<DeliveryIvrInitResult>("Delivery verification code has not been generated for this dispatch.");

        var (allowed, reason) = await _rateLimiter.CanPlaceCallAsync();
        if (!allowed)
            return Result.Failure<DeliveryIvrInitResult>(reason!);

        try
        {
            var callResult = await _ivrGateway.PlaceOutboundCallAsync(
                record.RiderOrBusPhone,
                fromDisplayNumber: "+2348000000000",
                dtmfTimeoutSeconds: DtmfTimeoutSeconds,
                callbackUrl: _ivrWebhookUrl,
                announcedPin: record.BuyerPin);

            if (_ivrGateway is MockIvrGateway)
                MockIvrGateway.SetExpectedPin(callResult.CallSid, record.BuyerPin);

            record.RecordOutboundDeliveryCallInitiated(callResult.CallSid);
            await _repository.UpdateDeliveryRecordAsync(record);

            var callLog = new IvrCallLog(
                record.Id, IvrCallLeg.Delivery, IvrCallDirection.Outbound,
                "+2348000000000", record.RiderOrBusPhone,
                IvrCallResult.NoAnswer, callResult.CallSid,
                disclosurePlayed: true);

            await _repository.AddIvrCallLogAsync(callLog);
            await LogTelephonyCostAsync(record.Id, callResult.CallSid, IvrCallLeg.Delivery, callDurationMs: 0);
            await _rateLimiter.RecordCallAsync();

            try
            {
                await _notificationService.SendAsync(new SendNotificationCommand(
                    transaction.SellerId, "delivery.rider_arrived", "in-app", transaction.SellerId.ToString(),
                    "Rider Arrived",
                    $"The buyer confirmed the rider arrived for transaction {transaction.Reference}. " +
                    $"We are calling the rider with the delivery verification code."));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to notify seller of rider arrival for {TxnId}", command.TransactionId);
            }

            _logger.LogInformation(
                "Outbound rider-arrival call placed to {Phone} for transaction {TxnId}: CallSid={CallSid}",
                record.RiderOrBusPhone, command.TransactionId, callResult.CallSid);

            return Result.Success(new DeliveryIvrInitResult(callResult.CallSid, record.RiderOrBusPhone));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to place rider-arrival call for transaction {TxnId}", command.TransactionId);
            return Result.Failure<DeliveryIvrInitResult>("Failed to place the rider-arrival call. Please try again.");
        }
    }

    /// <summary>
    /// Buyer taps "Rider is Here". Arms the leg so the rider can dial the handoff number.
    /// </summary>
    /// <remarks>
    /// Places **no** call. Under DEC-6 the delivery leg is inbound (rider → system) precisely so
    /// that the ANI can be bound to <see cref="Domain.DeliveryRecord.RiderOrBusPhone"/> as proof the
    /// rider's own SIM is present at handoff. An outbound call proves only that the number is
    /// reachable — and, worse, it announces the buyer's half to whoever answers the rider's phone.
    ///
    /// The returned <see cref="DeliveryIvrInitResult"/> carries an empty <c>CallSid</c>: no call has
    /// happened yet, and fabricating one here is what previously let an unbound arrival look bound.
    /// </remarks>
    public virtual async Task<Result<DeliveryIvrInitResult>> ArmInboundDeliveryCallAsync(ArmInboundDeliveryCallCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<DeliveryIvrInitResult>("Transaction not found.");

        if (transaction.BuyerId != command.BuyerId)
            return Result.Failure<DeliveryIvrInitResult>("Only the buyer can acknowledge rider arrival.");

        var record = await _repository.GetDeliveryByTransactionAsync(command.TransactionId);
        if (record is null)
            return Result.Failure<DeliveryIvrInitResult>("No delivery record found. Submit dispatch first.");

        try
        {
            record.ArmInboundDeliveryCall();
            await _repository.UpdateDeliveryRecordAsync(record);
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<DeliveryIvrInitResult>(ex.Message);
        }

        _logger.LogInformation(
            "Delivery leg armed for transaction {TxnId}; awaiting an inbound call from the rider",
            command.TransactionId);

        // Tells the buyer the handoff is armed, and that the next step is the rider's to take.
        // Deliberately does not contain the code: the buyer already has it, and the rider is the
        // one who needs the call to hear it announced.
        try
        {
            await _notificationService.SendAsync(new SendNotificationCommand(
                transaction.BuyerId, "delivery.rider_call_armed", "in-app", transaction.BuyerId.ToString(),
                "Rider Handoff — Give Them the Number",
                $"For transaction {transaction.Reference}: give the rider the handoff number shown in " +
                "the app and ask them to call it from their own phone. The call confirms it is them, " +
                "and it reads out your delivery code. When you have the code, enter it in the app."));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send delivery-armed notification to buyer {BuyerId}", transaction.BuyerId);
        }

        return Result.Success(new DeliveryIvrInitResult(
            CallSid: string.Empty,
            RiderPhone: record.RiderOrBusPhone));
    }

    /// <summary>
    /// Resolves a rider-initiated inbound call against the armed deliveries by ANI, and — on a
    /// match — records the handoff and announces the buyer's code.
    /// </summary>
    /// <remarks>
    /// This is the whole of the §5.3 caller-ID binding, so the failure behaviour matters as much as
    /// the success path. A number that matches nothing, a number with no armed delivery, and a
    /// callback with no number at all all return the identical generic rejection: a caller must not
    /// be able to tell them apart, or the rejection itself becomes an oracle for whether a delivery
    /// exists and whose number it is bound to. The three are separated in the logs, not in the
    /// response.
    /// <para>
    /// Numbers are compared digit-for-digit after stripping formatting. The national/international
    /// split is deliberately not reconciled — see <c>NormalizeCallerNumber</c> in
    /// <c>PayGuard.Web.Infrastructure.IvrWebhookParser</c> for why guessing a country code here
    /// would be how the binding starts accepting the wrong SIM.
    /// </para>
    /// </remarks>
    public virtual async Task<InboundRiderCallResult> HandleInboundRiderCallAsync(HandleInboundRiderCallCommand command)
    {
        if (string.IsNullOrWhiteSpace(command.CallSid))
            return InboundRiderCallResult.Rejected();

        var incoming = NormalizePhone(command.CallerNumber);
        if (incoming is null)
        {
            _logger.LogWarning(
                "Inbound handoff call {CallSid} carried no caller number; rejected. A callback without " +
                "an ANI cannot satisfy the rider binding and must not be treated as a match.",
                command.CallSid);
            return InboundRiderCallResult.Rejected();
        }

        var armed = await _repository.GetDeliveriesAwaitingInboundCallAsync();

        DeliveryRecord? matched = null;
        foreach (var candidate in armed)
        {
            var expected = NormalizePhone(candidate.RiderOrBusPhone);
            if (expected is not null && string.Equals(expected, incoming, StringComparison.Ordinal))
            {
                matched = candidate;
                break;
            }
        }

        // No armed delivery matched. Before rejecting, consider deliveries that have already
        // completed: a rider who did not catch the code on the first call can dial again and hear
        // it repeated. This is what the removed buyer-triggered re-announce used to do, except the
        // rider now initiates it themselves and the same ANI check still applies — so only the
        // declared rider's own SIM can trigger it.
        if (matched is null)
        {
            var arrived = await _repository.GetRiderArrivedDeliveriesAsync();
            foreach (var candidate in arrived)
            {
                var expected = NormalizePhone(candidate.RiderOrBusPhone);
                if (expected is not null && string.Equals(expected, incoming, StringComparison.Ordinal))
                {
                    _logger.LogInformation(
                        "Rider redialled the handoff number for delivery {DeliveryId} (call {CallSid}); " +
                        "re-announcing the buyer's code without changing state",
                        candidate.Id, command.CallSid);

                    await _repository.AddIvrCallLogAsync(new IvrCallLog(
                        candidate.Id, IvrCallLeg.Delivery, IvrCallDirection.Inbound,
                        candidate.RiderOrBusPhone, candidate.RiderOrBusPhone,
                        IvrCallResult.NoAnswer, command.CallSid,
                        disclosurePlayed: true));

                    return InboundRiderCallResult.BoundTo(
                        candidate.Id, command.CallSid, candidate.BuyerPin ?? string.Empty);
                }
            }
        }

        if (matched is null)
        {
            // Logged at Warning, not Information: this is the signal §4.1 calls an anomaly, and it
            // is the one worth alerting on — someone called the handoff number with a number we do
            // not have on an armed delivery.
            _logger.LogWarning(
                "ANI mismatch on inbound handoff call {CallSid}: the calling number matches no armed " +
                "delivery. {ArmedCount} delivery/deliveries were awaiting a call. Rejected without " +
                "revealing whether a delivery exists.",
                command.CallSid, armed.Count);
            return InboundRiderCallResult.Rejected();
        }

        try
        {
            matched.RecordRiderArrival(command.CallSid);
        }
        catch (InvalidOperationException ex)
        {
            // Lost a race: another inbound call for the same delivery already completed the arrival.
            // Reject rather than double-announce — the buyer must not receive the code twice for one
            // handoff, and the second caller's number matched a delivery that is no longer armed.
            _logger.LogWarning(
                "Inbound handoff call {CallSid} matched delivery {DeliveryId} but could not be recorded: {Reason}",
                command.CallSid, matched.Id, ex.Message);
            return InboundRiderCallResult.Rejected();
        }

        await _repository.UpdateDeliveryRecordAsync(matched);

        // An append-only evidence row. Inbound is the fact being asserted, and it is what makes the
        // later dispute answerable ("the handoff was confirmed by a call from the declared number")
        // rather than merely asserted.
        await _repository.AddIvrCallLogAsync(new IvrCallLog(
            matched.Id, IvrCallLeg.Delivery, IvrCallDirection.Inbound,
            matched.RiderOrBusPhone, matched.RiderOrBusPhone,
            IvrCallResult.NoAnswer, command.CallSid,
            disclosurePlayed: true));

        _logger.LogInformation(
            "Inbound handoff call {CallSid} bound to delivery {DeliveryId} for transaction {TxnId} " +
            "(ANI matched rider_phone_number); buyer's code announced.",
            command.CallSid, matched.Id, matched.TransactionId);

        return InboundRiderCallResult.BoundTo(matched.Id, command.CallSid, matched.BuyerPin ?? string.Empty);
    }

    /// <summary>
    /// Strips formatting from a phone number for the ANI comparison, returning null when there are
    /// no digits to compare.
    /// </summary>
    /// <remarks>
    /// Deliberately does not reconcile a national number with its international form. A caller
    /// reporting "0801…" and a seller having typed "+234801…" are compared unequal, which rejects a
    /// legitimate rider. That is the correct failure direction — the buyer re-arms and the seller
    /// corrects the stored number — and the wrong one would be silently binding a call to a
    /// different SIM by guessing a country code.
    /// </remarks>
    private static string? NormalizePhone(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var digits = new string(raw.Where(char.IsDigit).ToArray());
        return digits.Length == 0 ? null : digits;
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

    /// <summary>
    /// Verifies the seller's 6-digit informal dispatch code read back by the rider/driver
    /// and immediately advances the delivery to InTransit and transaction to InProgress ("Dispatched").
    /// </summary>
    public virtual async Task<Result<DtmfVerificationResult>> VerifySellerDispatchCodeAsync(VerifySellerDispatchCodeCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<DtmfVerificationResult>("Transaction not found.");

        if (transaction.SellerId != command.SellerId)
            return Result.Failure<DtmfVerificationResult>("Only the seller can verify dispatch.");

        var record = await _repository.GetDeliveryByTransactionAsync(command.TransactionId);
        if (record is null)
            return Result.Failure<DtmfVerificationResult>("No delivery record found for this transaction.");

        if (record.DispatchType == DispatchType.FormalCourier)
            return Result.Failure<DtmfVerificationResult>("Formal courier shipments do not use split-code dispatch verification.");

        var trimmedCode = command.Code?.Trim() ?? "";
        bool verified;
        try
        {
            verified = record.TryVerifySellerDispatchCode(trimmedCode);
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<DtmfVerificationResult>(ex.Message);
        }

        if (!verified)
        {
            await _repository.UpdateDeliveryRecordAsync(record);
            var remaining = Math.Max(0, 3 - record.DispatchAttemptCount);

            if (record.Status == DeliveryStatus.DispatchLocked)
            {
                try
                {
                    await _notificationService.SendAsync(new SendNotificationCommand(
                        Guid.Empty, "delivery.dispatch.locked", "in-app", "admin-broadcast",
                        "Dispatch Locked — Max Attempts",
                        $"Dispatch code verification failed 3 times for transaction {transaction.Reference}."));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to send admin lock alert for {TxnId}", command.TransactionId);
                }

                return Result.Success(new DtmfVerificationResult(
                    false, true,
                    "Maximum dispatch verification attempts exceeded (3). Delivery locked for admin review.", 0));
            }

            return Result.Success(new DtmfVerificationResult(
                false, false,
                $"Invalid dispatch code. {remaining} attempt(s) remaining.", remaining));
        }

        record.MarkInTransit();
        await _repository.UpdateDeliveryRecordAsync(record);

        if (transaction.Status == TransactionStatus.Funded)
        {
            transaction.MarkInProgress();
            await _repository.UpdateAsync(transaction);
        }

        try
        {
            await _notificationService.SendAsync(new SendNotificationCommand(
                transaction.BuyerId, "delivery.dispatched", "in-app", transaction.BuyerId.ToString(),
                "Item Dispatched",
                $"The seller has dispatched your item for transaction {transaction.Reference}. " +
                $"When the rider arrives, tap \"Rider Arrived\" in the app and we will call the rider " +
                $"with your delivery code so they can read it to you."));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to notify buyer of dispatch for {TxnId}", command.TransactionId);
        }

        _logger.LogInformation(
            "Seller verified dispatch code for transaction {TxnId} — item marked Dispatched/InTransit",
            command.TransactionId);

        return Result.Success(new DtmfVerificationResult(
            true, false,
            "✓ Dispatch verified! Item is now marked as Dispatched.",
            Math.Max(0, 3 - record.DispatchAttemptCount)));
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

        if (transaction.Status == TransactionStatus.Funded)
        {
            transaction.MarkInProgress();
            await _repository.UpdateAsync(transaction);
        }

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

        return Result.Success(await MapDetailAsync(record, PinScope.Seller));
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

        if (command.CompleteDeliveryOnMatch)
        {
            if (transaction.Status == TransactionStatus.InProgress)
            {
                transaction.MarkDelivered();
                await _repository.UpdateAsync(transaction);
            }

            try
            {
                await _notificationService.SendAsync(new SendNotificationCommand(
                    transaction.SellerId, "delivery.confirmed", "in-app", transaction.SellerId.ToString(),
                    "Delivery Confirmed",
                    $"Buyer has confirmed delivery for transaction {transaction.Reference}. Inspection countdown has started."));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send delivery confirmation notification to seller");
            }

            _logger.LogInformation(
                "Delivery code verified and transaction {TxnId} marked Delivered",
                record.TransactionId);

            return Result.Success(new DtmfVerificationResult(true, false,
                "✓ Delivery confirmed! Inspection countdown has started.", 5));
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
        if (record.DispatchType == DispatchType.FormalCourier)
        {
            try
            {
                record.ConfirmFormalCourierDelivery();
            }
            catch (InvalidOperationException ex)
            {
                return Result.Failure<DeliveryRecordDetailResult>(ex.Message);
            }
        }
        else if (record.Status != DeliveryStatus.DeliveryConfirmed)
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
        if (transaction.Status != TransactionStatus.Delivered)
        {
            transaction.MarkDelivered();
            await _repository.UpdateAsync(transaction);
        }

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

        return Result.Success(await MapDetailAsync(record, PinScope.Buyer));
    }

    /// <summary>
    /// Records buyer inspection notice agreement and/or before/after opening package photos
    /// during the inspection countdown grace period.
    /// </summary>
    public virtual async Task<Result<DeliveryRecordDetailResult>> SubmitInspectionPhotosAsync(SubmitInspectionPhotosCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<DeliveryRecordDetailResult>("Transaction not found.");

        if (transaction.BuyerId != command.BuyerId)
            return Result.Failure<DeliveryRecordDetailResult>("Only the buyer can submit inspection photos.");

        if (transaction.Status is not (TransactionStatus.Delivered or TransactionStatus.Disputed))
            return Result.Failure<DeliveryRecordDetailResult>(
                $"Inspection photos can only be submitted after delivery (current status: {transaction.Status}).");

        var hasBefore = !string.IsNullOrWhiteSpace(command.BeforeOpeningPhotoUrl);
        var hasAfter = !string.IsNullOrWhiteSpace(command.AfterOpeningPhotoUrl);
        var hasPhotos = hasBefore || hasAfter;

        if (hasPhotos && transaction.DeliveredAt.HasValue)
        {
            var graceDays = Math.Max(1, transaction.TimelineDays);
            var deadline = transaction.DeliveredAt.Value.AddDays(graceDays);
            if (DateTime.UtcNow > deadline)
                return Result.Failure<DeliveryRecordDetailResult>(
                    "The inspection countdown grace period has expired. Inspection photos can no longer be uploaded.");
        }

        var record = await _repository.GetDeliveryByTransactionAsync(command.TransactionId);
        if (record is null)
            return Result.Failure<DeliveryRecordDetailResult>("No delivery record found for this transaction.");

        if (!hasPhotos)
        {
            if (!command.Agreed)
                return Result.Failure<DeliveryRecordDetailResult>("Please provide a photo or click Agree to confirm the inspection notice.");

            record.RecordInspectionAgreement();
        }
        else
        {
            record.UpdateInspectionPhotos(command.BeforeOpeningPhotoUrl, command.AfterOpeningPhotoUrl, command.Agreed);
        }

        await _repository.UpdateDeliveryRecordAsync(record);

        _logger.LogInformation(
            "Inspection photos/agreement updated for transaction {TxnId} (Before={HasBefore}, After={HasAfter}, Agreed={Agreed})",
            command.TransactionId, hasBefore, hasAfter, record.InspectionNoticeAgreed);

        return Result.Success(await MapDetailAsync(record, PinScope.Buyer));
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

            return Result.Success(await MapDetailAsync(record, PinScope.Buyer));
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<DeliveryRecordDetailResult>(ex.Message);
        }
    }

    /// <summary>
    /// Logs that the anti-phishing warning was displayed to the user on the PIN verification screen.
    /// Fire-and-forget audit evidence per Dispatch Architecture §5.4.
    /// </summary>
    public virtual async Task<Result<DeliveryRecordDetailResult>> LogWarningDisplayedAsync(LogWarningDisplayedCommand command)
    {
        var transaction = await _repository.GetByIdAsync(command.TransactionId);
        if (transaction is null)
            return Result.Failure<DeliveryRecordDetailResult>("Transaction not found.");

        // Both buyer and seller can log warning display for their respective screens
        if (transaction.BuyerId != command.UserId && transaction.SellerId != command.UserId)
            return Result.Failure<DeliveryRecordDetailResult>("Only the buyer or seller can log warning display.");

        var record = await _repository.GetDeliveryByTransactionAsync(command.TransactionId);
        if (record is null)
            return Result.Failure<DeliveryRecordDetailResult>("No delivery record found for this transaction.");

        try
        {
            record.LogWarningDisplayed();
            await _repository.UpdateDeliveryRecordAsync(record);

            _logger.LogInformation(
                "Anti-phishing warning displayed for transaction {TxnId} ({WarningType} screen, user {UserId})",
                command.TransactionId, command.WarningType, command.UserId);

            var scope = transaction.BuyerId == command.UserId ? PinScope.Buyer : PinScope.Seller;
            return Result.Success(await MapDetailAsync(record, scope));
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

    /// <summary>
    /// Returns the delivery record for <paramref name="transactionId"/>, with the split code
    /// narrowed to the half <paramref name="callerId"/> is entitled to.
    /// </summary>
    /// <remarks>
    /// This is the only read path a customer-facing client should use. The party is resolved
    /// from the transaction rather than trusted from the caller, so a client cannot ask for the
    /// other party's half by claiming a role.
    ///
    /// Returns null — which the controller surfaces as 204, the same as "no delivery record" —
    /// when the caller is neither seller nor buyer. That conflates two different situations on
    /// purpose: both are "nothing to show you", and distinguishing them would tell an
    /// unauthenticated-by-party caller that a delivery record exists for a transaction they
    /// cannot otherwise see. It is also a tightening: the previous signature took no caller at
    /// all, so any authenticated user could read any transaction's delivery record, including
    /// both code halves.
    /// </remarks>
    public virtual async Task<DeliveryRecordDetailResult?> GetDeliveryForCallerAsync(
        Guid transactionId,
        Guid callerId)
    {
        var record = await _repository.GetDeliveryByTransactionAsync(transactionId);
        if (record is null)
            return null;

        var pinScope = await ResolvePinScopeAsync(transactionId, callerId);

        // No party, no projection. Fail closed: the record itself is withheld too, not just
        // the code, because the rider's name, phone and handoff photo are the rest of it.
        if (pinScope == PinScope.Neither)
            return null;

        return await MapDetailAsync(record, pinScope);
    }

    /// <summary>
    /// Returns the delivery record with <b>both</b> halves of the split code.
    /// </summary>
    /// <remarks>
    /// Deliberately named so that reaching for it is a conscious act and greps cleanly. There
    /// are two legitimate callers and both are already gated:
    ///
    /// 1. the admin/dispute reviewer, resolving a delivery complaint — they need both halves to
    ///    investigate, and without them they would be guessing from the status badge;
    /// 2. the mock IVR scaffolding, which must enter each party's half to simulate a call.
    ///
    /// A third caller is a bug, not a new use case. In particular this must not become the
    /// implementation behind the customer endpoint — that is the regression
    /// <see cref="GetDeliveryForCallerAsync"/> exists to make impossible.
    /// </remarks>
    public virtual async Task<DeliveryRecordDetailResult?> GetDeliveryWithBothPinsAsync(Guid transactionId)
    {
        var record = await _repository.GetDeliveryByTransactionAsync(transactionId);
        return record is not null ? await MapDetailAsync(record, PinScope.Both) : null;
    }

    /// <summary>
    /// Resolves which half of the split code <paramref name="callerId"/> may see.
    /// Returns <see cref="PinScope.Neither"/> for anyone who is not a party to the transaction.
    /// </summary>
    private async Task<PinScope> ResolvePinScopeAsync(Guid transactionId, Guid callerId)
    {
        if (callerId == Guid.Empty)
            return PinScope.Neither;

        var transaction = await _repository.GetByIdAsync(transactionId);
        if (transaction is null)
            return PinScope.Neither;

        if (transaction.SellerId == callerId)
            return PinScope.Seller;
        if (transaction.BuyerId == callerId)
            return PinScope.Buyer;

        return PinScope.Neither;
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

    /// <summary>
    /// Batch projection of delivery records. Currently uncalled.
    /// </summary>
    /// <remarks>
    /// Scoped to <see cref="PinScope.Neither"/> because it takes no caller identity, and a
    /// per-transaction party cannot be resolved for a batch without threading one through. That
    /// is the fail-closed answer, and it is the reason this method cannot be quietly revived for
    /// a customer-facing list: doing so correctly means taking a caller id, not widening this.
    ///
    /// Uncalled as of 2026-09-27 (zero references in src/ or tests/). Deleting it is DD-T26.
    /// </remarks>
    public virtual async Task<IReadOnlyList<DeliveryRecordDetailResult>> GetDeliveriesBatchAsync(IReadOnlyList<Guid> transactionIds)
    {
        if (transactionIds.Count == 0) return [];
        var records = await _repository.GetDeliveriesByTransactionIdsAsync(transactionIds);
        return records.Select(r => MapDetail(r, PinScope.Neither)).ToList();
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
    /// <paramref name="pinScope"/> has no default value on purpose. A default would let a new
    /// call site compile without ever considering the question, and the safe-looking answer —
    /// scope it to the party you already checked — is exactly the reasoning that has to be
    /// forced every time. Required means the compiler asks.
    /// </remarks>
    private async Task<DeliveryRecordDetailResult> MapDetailAsync(DeliveryRecord r, PinScope pinScope)
    {
        var latestDispatchCall = await _repository.GetLatestIvrCallLogAsync(r.Id, IvrCallLeg.Dispatch);
        return MapDetail(r, pinScope, latestDispatchCall);
    }

    /// <summary>
    /// Projects a delivery record, narrowing the split code to what <paramref name="pinScope"/>
    /// permits.
    /// </summary>
    /// <remarks>
    /// The call outcome is read from <see cref="IvrCallLog"/> rather than stored on the record.
    /// IvrCallLog is already the append-only audit table for exactly this fact, so a second copy
    /// on delivery_record would be a second source of truth that could disagree with the
    /// evidence a dispute would actually be argued from. See the note on the DTO.
    /// </remarks>
    private static DeliveryRecordDetailResult MapDetail(
        DeliveryRecord r,
        PinScope pinScope,
        IvrCallLog? latestDispatchCall = null) => new(
        r.Id, r.TransactionId, r.Status.ToString(), r.DispatchType.ToString(),
        r.RiderOrBusName, r.RiderOrBusPhone, r.PickupStationName, r.PickupStationAddress,
        r.FormalCourierName, r.FormalCourierTrackingCode,
        r.HandoffPhotoUrl, r.HandoffPhotoTakenAt,
        r.DispatchedAt, r.ConfirmedAt,
        r.GetStillWaitingPings().Count, r.LastStillWaitingPing(),
        r.PinAttemptCount, r.FlaggedForReview, r.FlaggedReviewReason,
        r.CreatedAt,
        (pinScope is PinScope.Seller or PinScope.Both) ? r.SellerPin : null,
        (pinScope is PinScope.Buyer or PinScope.Both) ? r.BuyerPin : null,
        r.DispatchAttemptCount, r.DeliveryAttemptCount,
        r.DispatchCallSid, r.DeliveryCallSid,
        r.DispatchCallRecordingUrl, r.DeliveryCallRecordingUrl,
        r.DispatchConfirmedAt, r.LockedReason, r.ReissueCount,
        !r.HasExceededMaxReissues,
        r.WarningDisplayed, r.WarningDisplayedAt,
        r.InformalAcknowledged, r.InformalAcknowledgedAt,
        latestDispatchCall?.Result.ToString(), latestDispatchCall?.CreatedAt)
    {
        FormalCourierDeliveryType = r.FormalCourierDeliveryType,
        BeforeOpeningPhotoUrl = r.BeforeOpeningPhotoUrl,
        BeforeOpeningPhotoUploadedAt = r.BeforeOpeningPhotoUploadedAt,
        AfterOpeningPhotoUrl = r.AfterOpeningPhotoUrl,
        AfterOpeningPhotoUploadedAt = r.AfterOpeningPhotoUploadedAt,
        InspectionNoticeAgreed = r.InspectionNoticeAgreed,
        InspectionNoticeAgreedAt = r.InspectionNoticeAgreedAt
    };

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
