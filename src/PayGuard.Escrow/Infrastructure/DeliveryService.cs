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
///   1. Seller submits dispatch → 8-digit PIN split (seller gets 4-digit, buyer gets 4-digit)
///   2. Seller triggers outbound call to rider → rider enters seller's 4 digits via DTMF
///   3. At delivery, rider calls toll-free line → enters buyer's 4 digits via DTMF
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
        ILogger<DeliveryService> logger)
    {
        _repository = repository;
        _notificationService = notificationService;
        _pinSplitService = pinSplitService;
        _ivrGateway = ivrGateway;
        _rateLimiter = rateLimiter;
        _recordingService = recordingService;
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

    // ── Dispatch Flow (IVR) ─────────────────────────────────────────

    /// <summary>
    /// Seller submits dispatch details for a funded escrow transaction.
    /// Generates an 8-digit IVR code split into seller/buyer halves, validates photo
    /// requirements, upserts rider reputation, and notifies the buyer.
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
            var legacyPin = GeneratePin();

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
                command.InformalAcknowledged);

            // Generate IVR split codes
            var split = _pinSplitService.GenerateCode();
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

            // Notify buyer with their 4-digit PIN
            try
            {
                await _notificationService.SendAsync(new SendNotificationCommand(
                    transaction.BuyerId, "delivery.dispatched", "in-app", transaction.BuyerId.ToString(),
                    "Item Dispatched",
                    $"The seller has dispatched your item for transaction {transaction.Reference}. " +
                    $"Your delivery PIN is: {split.BuyerPin}. Give this 4-digit code to the rider ONLY when they " +
                    $"arrive to deliver the package. Never share it over the phone beforehand."));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send dispatch notification to buyer {BuyerId}", transaction.BuyerId);
            }

            _logger.LogInformation(
                "Dispatch submitted for transaction {Ref} ({TxnId}) — type={Type}, rider={Rider}, IVR codes generated",
                transaction.Reference, transaction.Id, command.DispatchType, command.RiderOrBusPhone);

            return Result.Success(MapDetail(record));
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
    /// Seller triggers an outbound IVR call to the rider for dispatch confirmation.
    /// The rider must enter the seller's 4-digit PIN via DTMF during the call.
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
            var callbackUrl = $"/api/delivery/ivr-webhook";
            var callResult = await _ivrGateway.PlaceOutboundCallAsync(
                record.RiderOrBusPhone,
                fromDisplayNumber: "+2348000000000",
                dtmfTimeoutSeconds: DtmfTimeoutSeconds,
                callbackUrl: callbackUrl);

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

                // Dispatch match via IVR!
                record.TryVerifyDispatchDtmf(command.DtmfDigits);
                record.MarkInTransit();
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

                // Transaction is already InProgress from SubmitDispatchAsync — reload for notification
                var transaction = await _repository.GetByIdAsync(record.TransactionId);

                _logger.LogInformation(
                    "Dispatch confirmed via IVR for transaction {TxnId}",
                    record.TransactionId);

                // Notify buyer
                try
                {
                    await _notificationService.SendAsync(new SendNotificationCommand(
                        transaction!.BuyerId, "delivery.in_transit", "in-app", transaction.BuyerId.ToString(),
                        "Item In Transit",
                        $"The rider has confirmed pickup for transaction {transaction.Reference}. " +
                        $"Your item is on its way. When the rider arrives, give them your 4-digit delivery code: " +
                        $"{record.BuyerPin}. Never share this code over the phone."));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to send in-transit notification to buyer");
                }

                return Result.Success(new DtmfVerificationResult(true, false, "✓ Dispatch confirmed! Item is in transit.", 3));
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

                // Delivery match!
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

                // Update transaction to Delivered
                var tx = await _repository.GetByIdAsync(record.TransactionId);
                if (tx is not null)
                {
                    tx.MarkDelivered();
                    await _repository.UpdateAsync(tx);
                }

                _logger.LogInformation(
                    "Delivery confirmed via IVR for transaction {TxnId}",
                    record.TransactionId);

                // Notify seller
                try
                {
                    await _notificationService.SendAsync(new SendNotificationCommand(
                        tx!.SellerId, "delivery.confirmed", "in-app", tx.SellerId.ToString(),
                        "Delivery Confirmed",
                        $"The buyer has confirmed delivery for transaction {tx.Reference} via IVR verification."));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to send delivery confirmation notification to seller");
                }

                return Result.Success(new DtmfVerificationResult(true, false, "✓ Delivery confirmed! Thank you.", 3));
            }
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<DtmfVerificationResult>(ex.Message);
        }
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

            // Generate new IVR codes
            var split = _pinSplitService.GenerateCode();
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
                    $"Your new 4-digit seller code is: {split.SellerPin}. Give this to the rider in person."));

                await _notificationService.SendAsync(new SendNotificationCommand(
                    transaction.BuyerId, "delivery.reissued", "in-app", transaction.BuyerId.ToString(),
                    "Delivery Code Reissued",
                    $"A new delivery code has been generated for transaction {transaction.Reference}. " +
                    $"Your new 4-digit buyer code is: {split.BuyerPin}. Share this with the rider ONLY at delivery."));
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

    // ── Legacy PIN Flow ────────────────────────────────────────────

    /// <summary>
    /// Buyer confirms delivery by entering the 6-digit legacy PIN.
    /// Kept for backward compatibility.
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

        if (record.Status != DeliveryStatus.DispatchSubmitted && record.Status != DeliveryStatus.DispatchPinIssued)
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

        return Result.Success(MapDetail(record));
    }

    // ── IVR Webhook Handler ──────────────────────────────────────────

    /// <summary>
    /// Processes a webhook callback from the telephony provider (Africa's Talking / Twilio).
    /// When a call completes, the provider sends a webhook with the recording URL.
    /// This method downloads the recording, stores it in MinIO, and updates the
    /// delivery record and IVR call log with the MinIO URL.
    /// </summary>
    /// <param name="callSid">The provider's call SID for the completed call.</param>
    /// <param name="providerRecordingUrl">The recording URL from the telephony provider.</param>
    /// <param name="callDurationMs">Optional call duration in milliseconds.</param>
    /// <param name="disclosurePlayed">Whether the warning disclosure was played during the call.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>Success if the recording was stored and the record was updated.</returns>
    public virtual async Task<Result> ProcessIvrWebhookAsync(
        string callSid,
        string providerRecordingUrl,
        int? callDurationMs = null,
        bool disclosurePlayed = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(callSid))
            return Result.Failure("Call SID is required.");

        if (string.IsNullOrEmpty(providerRecordingUrl))
            return Result.Failure("Provider recording URL is required.");

        try
        {
            // Find the delivery record by call SID
            var record = await _repository.GetDeliveryByCallSidAsync(callSid);
            if (record is null)
                return Result.Failure($"No delivery record found for call SID: {callSid}");

            // Determine which leg this call belongs to
            var leg = callSid == record.DispatchCallSid ? "dispatch" : "delivery";

            // Store the recording in MinIO
            var recordingUrl = await _recordingService.StoreRecordingAsync(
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

            // Update the IVR call log with the recording URL
            var callLogs = await _repository.GetIvrCallLogsByDeliveryAsync(record.Id);
            var callLog = callLogs.FirstOrDefault(l => l.ProviderCallSid == callSid);
            if (callLog is not null)
            {
                callLog.UpdateResult(callLog.Result, callDurationMs, recordingUrl);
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

            return Result.Success(MapDetail(record));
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
            var pin = GeneratePin();
            record.SubmitReturnDispatch(command.RiderOrBusName, command.RiderOrBusPhone, command.PickupStationName, pin, command.HandoffPhotoUrl, command.HandoffPhotoTakenAt);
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
        return record is not null ? MapDetail(record) : null;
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
        return records.Select(MapDetail).ToList();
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

    private static DeliveryRecordDetailResult MapDetail(DeliveryRecord r) => new(
        r.Id, r.TransactionId, r.Status.ToString(), r.DispatchType.ToString(),
        r.RiderOrBusName, r.RiderOrBusPhone, r.PickupStationName, r.PickupStationAddress,
        r.FormalCourierName, r.FormalCourierTrackingCode,
        r.HandoffPhotoUrl, r.HandoffPhotoTakenAt,
        r.DispatchedAt, r.ConfirmedAt,
        r.GetStillWaitingPings().Count, r.LastStillWaitingPing(),
        r.PinAttemptCount, r.FlaggedForReview, r.FlaggedReviewReason,
        r.CreatedAt,
        r.FullCodeHash, r.SellerPin, r.BuyerPin,
        r.DispatchAttemptCount, r.DeliveryAttemptCount,
        r.DispatchCallSid, r.DeliveryCallSid,
        r.DispatchCallRecordingUrl, r.DeliveryCallRecordingUrl,
        r.DispatchConfirmedAt, r.LockedReason, r.ReissueCount,
        !r.HasExceededMaxReissues);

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
