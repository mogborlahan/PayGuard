using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PayGuard.Admin.Application;
using PayGuard.Identity.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.AdminApi.Authorization;
using PayGuard.AdminApi.Infrastructure;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Enums;
using PayGuard.Shared.Infrastructure;

namespace PayGuard.AdminApi.Controllers;

[ApiController]
[Route("api/v1/admin/mock")]
[Authorize(Policy = "AdminOnly")]
[EnableRateLimiting("Global")]
[MockOnly]
public class MockController : AdminBaseController
{
    private readonly ConfigurationService _configService;
    private readonly AdminService _adminService;
    private readonly EscrowService _escrowService;
    private readonly DeliveryService _deliveryService;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly EscrowDbContext _escrowDb;
    private readonly PaymentDbContext _paymentDb;
    private readonly ILogger<MockController> _logger;

    public MockController(
        ConfigurationService configService,
        AdminService adminService,
        EscrowService escrowService,
        DeliveryService deliveryService,
        UserManager<ApplicationUser> userManager,
        EscrowDbContext escrowDb,
        PaymentDbContext paymentDb,
        ILogger<MockController> logger)
    {
        _configService = configService;
        _adminService = adminService;
        _escrowService = escrowService;
        _deliveryService = deliveryService;
        _userManager = userManager;
        _escrowDb = escrowDb;
        _paymentDb = paymentDb;
        _logger = logger;
    }

    [HttpGet("status")]
    [Authorize(Policy = Permissions.SystemConfigView)]
    public async Task<IActionResult> GetMockStatus()
    {
        var configResult = await _configService.GetConfigurationAsync("mock.enabled");
        var isEnabled = configResult.IsSuccess && configResult.Value?.Value == "true";
        var mockConfigs = await _configService.GetConfigurationsByPrefixAsync("mock.");
        var configList = mockConfigs.Value ?? new List<ConfigurationDetailResult>();

        // Count mock transactions for the hasMockData flag
        var mockTxnCount = await _escrowDb.Transactions
            .CountAsync(t => t.Description.StartsWith("[Mock]"));
        var hasMockData = mockTxnCount > 0;

        return Ok(new { enabled = isEnabled, hasMockData, mockTransactionCount = mockTxnCount, configs = configList });
    }

    [HttpPost("toggle")]
    [Authorize(Policy = Permissions.SystemConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ToggleMockMode([FromBody] ToggleMockRequest request)
    {
        var adminId = GetUserId();
        var newValue = request.Enable ? "true" : "false";

        var currentCfg = await _configService.GetConfigurationAsync("mock.enabled");
        var expectedVersion = currentCfg.IsSuccess ? currentCfg.Value!.Version : 1;

        var result = await _configService.SetConfigurationAsync(new SetConfigurationCommand(
            "mock.enabled", newValue, request.Reason ?? $"Mock mode {(request.Enable ? "enabled" : "disabled")} by admin", adminId)
        {
            ExpectedVersion = expectedVersion,
            Tier = 1,
            IsSecret = false
        });

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        // Also switch payment adapter when toggling mock mode
        if (request.Enable)
        {
            // Enable: route payments through the mock adapter
            var payCfg = await _configService.GetConfigurationAsync("payment.active_provider");
            var payVersion = payCfg.IsSuccess ? payCfg.Value!.Version : 1;
            await _configService.SetConfigurationAsync(new SetConfigurationCommand(
                "payment.active_provider", "mock",
                "Auto-switched to mock adapter when mock mode enabled", adminId)
            {
                ExpectedVersion = payVersion,
                Tier = 1,
                IsSecret = false
            });
        }
        else
        {
            // Disable: restore default payment adapter (paystack)
            var payCfg = await _configService.GetConfigurationAsync("payment.active_provider");
            // Only restore if current is mock (don't override manual admin choices)
            if (payCfg.IsSuccess && payCfg.Value?.Value == "mock")
            {
                var payVersion = payCfg.Value!.Version;
                await _configService.SetConfigurationAsync(new SetConfigurationCommand(
                    "payment.active_provider", "paystack",
                    "Auto-restored to paystack when mock mode disabled", adminId)
                {
                    ExpectedVersion = payVersion,
                    Tier = 1,
                    IsSecret = false
                });
            }
        }

        await LogAsync(adminId, "ToggleMockMode", "SystemConfiguration", "mock.enabled", $"Mock mode set to {newValue}");
        _logger.LogInformation("Mock mode toggled to {Value} by admin {AdminId}", newValue, adminId);

        return Ok(new { enabled = request.Enable, message = $"Mock mode {(request.Enable ? "enabled" : "disabled")} successfully" });
    }

    /// <summary>
    /// Fund an escrow transaction (mock payment approval).
    /// Marks the transaction as funded, simulating a successful Paystack payment.
    /// </summary>
    [HttpPost("fund-escrow")]
    [Authorize(Policy = Permissions.SystemConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> FundEscrow([FromBody] MockFundRequest request)
    {
        var adminId = GetUserId();

        if (!request.TransactionId.HasValue || request.TransactionId == Guid.Empty)
            return BadRequest(new ErrorResponse("Transaction ID is required", 400));

        var txnResult = await _escrowService.GetTransactionAsync(request.TransactionId.Value);
        if (txnResult.IsFailure || txnResult.Value is null)
            return BadRequest(new ErrorResponse($"Transaction not found: {request.TransactionId}", 400));

        var buyerId = txnResult.Value.BuyerId;

        var result = await _escrowService.FundTransactionAsync(new FundTransactionCommand(
            TransactionId: request.TransactionId.Value,
            BuyerId: buyerId));

        if (result.IsFailure)
        {
            _logger.LogWarning("[MOCK] Fund escrow failed for Txn {Txn}: {Error}", request.TransactionId, result.Error);
            return BadRequest(new ErrorResponse(result.Error ?? "Funding failed", 400));
        }

        _logger.LogInformation("[MOCK] Escrow funded by admin {AdminId}: Txn={Txn}", adminId, request.TransactionId);
        await LogAsync(adminId, "MockFundEscrow", "Transaction", request.TransactionId.ToString()!,
            $"Mock escrow funded: Txn={request.TransactionId}");

        return Ok(new { success = true, message = $"Escrow funded for transaction {request.TransactionId}", status = "funded" });
    }

    /// <summary>
    /// Dispatch a mock rider by calling the real DeliveryService.SubmitDispatchAsync.
    /// If no TransactionId provided, just logs the action (fire-and-forget UI convenience).
    /// </summary>
    [HttpPost("dispatch-rider")]
    [Authorize(Policy = Permissions.SystemConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> DispatchRider([FromBody] MockDispatchRequest request)
    {
        var adminId = GetUserId();
        var riderName = string.IsNullOrWhiteSpace(request.RiderName) ? "Emeka Nwosu (Mock Rider)" : request.RiderName;
        var riderPhone = string.IsNullOrWhiteSpace(request.RiderPhone) ? "08051234569" : request.RiderPhone;

        if (request.TransactionId.HasValue && request.TransactionId != Guid.Empty)
        {
            // Find the seller from the transaction and dispatch
            var txnResult = await _escrowService.GetTransactionAsync(request.TransactionId.Value);
            if (txnResult.IsFailure || txnResult.Value is null)
                return BadRequest(new ErrorResponse($"Transaction not found: {request.TransactionId}", 400));

            var sellerId = txnResult.Value.SellerId;

            var command = new SubmitDispatchCommand(
                TransactionId: request.TransactionId.Value,
                SellerId: sellerId,
                DispatchType: "InformalRider",
                RiderOrBusName: riderName,
                RiderOrBusPhone: riderPhone,
                PickupStationName: null,
                PickupStationAddress: null,
                FormalCourierName: null,
                FormalCourierTrackingCode: null,
                HandoffPhotoUrl: "https://mock-storage.com/handoff.jpg",
                HandoffPhotoTakenAt: DateTime.UtcNow,
                InformalAcknowledged: true);

            var result = await _deliveryService.SubmitDispatchAsync(command);
            if (result.IsFailure)
            {
                _logger.LogWarning("[MOCK] Dispatch failed for Txn {Txn}: {Error}", request.TransactionId, result.Error);
                return BadRequest(new ErrorResponse(result.Error ?? "Dispatch failed", 400));
            }

            _logger.LogInformation("[MOCK] Rider dispatched for Txn {Txn}: {Rider}", request.TransactionId, riderName);
            await LogAsync(adminId, "MockDispatchRider", "Delivery", request.TransactionId.ToString()!,
                $"Mock rider dispatched: {riderName} ({riderPhone})");

            return Ok(new
            {
                success = true,
                message = $"Mock rider '{riderName}' dispatched for transaction {request.TransactionId}",
                rider = new { name = riderName, phone = riderPhone, status = "dispatched", dispatchedAt = DateTime.UtcNow }
            });
        }

        // No transaction ID — just log as a convenience action
        _logger.LogInformation("[MOCK] Dispatch recorded (no Txn): Rider={Name} ({Phone})", riderName, riderPhone);
        await LogAsync(adminId, "MockDispatchRider", "Delivery", "", $"Mock rider dispatched (no Txn): {riderName}");
        return Ok(new { success = true, message = $"Dispatch recorded: {riderName} (no transaction linked)", rider = new { name = riderName, phone = riderPhone, status = "recorded" } });
    }

    /// <summary>
    /// Confirm delivery by calling the real EscrowService.ConfirmDeliveryAsync.
    /// In mock mode, this progresses the transaction state to released.
    /// </summary>
    [HttpPost("confirm-delivery")]
    [Authorize(Policy = Permissions.SystemConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ConfirmDelivery([FromBody] MockConfirmRequest request)
    {
        var adminId = GetUserId();

        if (!request.TransactionId.HasValue || request.TransactionId == Guid.Empty)
            return BadRequest(new ErrorResponse("Transaction ID is required", 400));

        // Find the buyer from the transaction
        var txnResult = await _escrowService.GetTransactionAsync(request.TransactionId.Value);
        if (txnResult.IsFailure || txnResult.Value is null)
            return BadRequest(new ErrorResponse($"Transaction not found: {request.TransactionId}", 400));

        var buyerId = txnResult.Value.BuyerId;

        // Call real confirm delivery — this progresses the escrow state
        var result = await _escrowService.ConfirmDeliveryAsync(new ConfirmDeliveryCommand(
            TransactionId: request.TransactionId.Value,
            BuyerId: buyerId));

        if (result.IsFailure)
        {
            _logger.LogWarning("[MOCK] Delivery confirm failed for Txn {Txn}: {Error}", request.TransactionId, result.Error);
            return BadRequest(new ErrorResponse(result.Error ?? "Delivery confirmation failed", 400));
        }

        _logger.LogInformation("[MOCK] Delivery confirmed for Txn {Txn} by admin {AdminId}", request.TransactionId, adminId);
        await LogAsync(adminId, "MockConfirmDelivery", "Delivery", request.TransactionId.ToString()!, "Mock delivery confirmed");

        return Ok(new
        {
            success = true,
            message = $"Delivery confirmed for transaction {request.TransactionId}. Funds released.",
            transactionId = request.TransactionId,
            status = "delivered",
            confirmedAt = DateTime.UtcNow
        });
    }

    /// <summary>
    /// Confirm delivery by walking the REAL production flow through the mock IVR gateway:
    ///   1. trigger-dispatch-call (outbound mock call to rider)
    ///   2. verify the seller's 6-digit dispatch code via DTMF → delivery moves to InTransit
    ///   3. rider-is-here (outbound call to rider announcing the buyer's delivery code) → RiderArrived
    ///   4. confirm-delivery with the buyer's 6-digit code (what the rider reads to the buyer)
    /// This keeps admin E2E testing in sync with the production rider-arrival flow instead of
    /// jumping straight to the legacy direct-confirm path.
    /// </summary>
    [HttpPost("rider-confirm-delivery")]
    [Authorize(Policy = Permissions.SystemConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> RiderConfirmDelivery([FromBody] MockConfirmRequest request)
    {
        var adminId = GetUserId();

        if (!request.TransactionId.HasValue || request.TransactionId == Guid.Empty)
            return BadRequest(new ErrorResponse("Transaction ID is required", 400));

        var txnId = request.TransactionId.Value;

        var txnResult = await _escrowService.GetTransactionAsync(txnId);
        if (txnResult.IsFailure || txnResult.Value is null)
            return BadRequest(new ErrorResponse($"Transaction not found: {txnId}", 400));

        var buyerId = txnResult.Value.BuyerId;
        var steps = new List<object>();

        var (flowError, confirmSteps) = await RunRiderConfirmFlowAsync(txnId, txnResult.Value.SellerId, buyerId);
        if (flowError is not null)
            return BadRequest(new ErrorResponse(flowError, 400));

        steps.AddRange(confirmSteps);

        _logger.LogInformation("[MOCK] Rider-flow delivery confirmed for Txn {Txn} by admin {AdminId}", txnId, adminId);
        await LogAsync(adminId, "MockRiderConfirmDelivery", "Delivery", txnId.ToString(),
            "Mock delivery confirmed through the rider-arrival flow (rider-is-here → code entry)");

        return Ok(new
        {
            success = true,
            message = $"Delivery confirmed through the rider-arrival flow for transaction {txnId}.",
            transactionId = txnId,
            status = "delivered",
            confirmedAt = DateTime.UtcNow,
            steps
        });
    }

    /// <summary>
    /// Walks a delivery through the REAL production confirm flow via the mock IVR gateway:
    /// dispatch call → seller DTMF → InTransit → rider-is-here (buyer code announced) →
    /// confirm with the buyer's 6-digit code. Returns an error string (or null on success)
    /// and the step descriptions for the response.
    /// </summary>
    private async Task<(string? Error, List<object> Steps)> RunRiderConfirmFlowAsync(Guid txnId, Guid sellerId, Guid buyerId)
    {
        var steps = new List<object>();

        // Both halves, deliberately: this method drives the *IVR itself* — it reads each party's
        // half in order to enter it as that party would, so it needs both and no party-scoping
        // would be correct. Reachable only under the mock capability gate.
        var delivery = await _deliveryService.GetDeliveryWithBothPinsAsync(txnId);
        if (delivery is null)
            return ("No delivery record found — run mock dispatch first.", steps);

        // ── Step 1: dispatch IVR leg (if not already in transit) ─────
        if (delivery.Status == "DispatchPinIssued")
        {
            var callResult = await _deliveryService.TriggerDispatchCallAsync(new TriggerDispatchCallCommand(txnId, sellerId));
            if (callResult.IsFailure)
                return ($"Dispatch call failed: {callResult.Error}", steps);

            steps.Add(new { step = 1, action = "Dispatch call placed", callSid = callResult.Value!.CallSid });

            var dtmf = await _deliveryService.VerifyDtmfAsync(new VerifyIvrDtmfCommand(
                callResult.Value!.CallSid, callResult.Value.SellerPin, IsDispatchLeg: true));
            if (dtmf.IsFailure || !(dtmf.Value?.IsMatch ?? false))
                return ($"Dispatch DTMF verification failed: {dtmf.Value?.Message ?? dtmf.Error}", steps);

            // Two-step flow: the code is verified first (DispatchConfirmed); the seller then
            // taps "Dispatch" (confirm-dispatch) which moves the item to InTransit.
            var confirmDispatch = await _deliveryService.ConfirmDispatchAsync(new ConfirmDispatchCommand(txnId, sellerId));
            if (confirmDispatch.IsFailure)
                return ($"Dispatch confirmation failed: {confirmDispatch.Error}", steps);

            steps.Add(new { step = 2, action = "Dispatch code verified + Dispatch confirmed — item in transit" });
            delivery = await _deliveryService.GetDeliveryWithBothPinsAsync(txnId);
        }
        // Mid-two-step resume: the code was already verified (DispatchConfirmed) but the
        // seller's "Dispatch" tap never happened — complete it here so the admin flow can
        // still walk the delivery leg instead of erroring on the InTransit guard below.
        else if (delivery.Status == "DispatchConfirmed")
        {
            var confirmDispatch = await _deliveryService.ConfirmDispatchAsync(new ConfirmDispatchCommand(txnId, sellerId));
            if (confirmDispatch.IsFailure)
                return ($"Dispatch confirmation failed: {confirmDispatch.Error}", steps);

            steps.Add(new { step = 1, action = "Dispatch resumed — item in transit" });
            delivery = await _deliveryService.GetDeliveryWithBothPinsAsync(txnId);
        }

        if (delivery!.Status != "InTransit")
            return ($"Cannot run rider-confirm: delivery is in {delivery.Status} status.", steps);

        // ── Step 3: rider-is-here (arms the leg; no call placed) ─────
        var riderHere = await _deliveryService.ArmInboundDeliveryCallAsync(new ArmInboundDeliveryCallCommand(txnId, buyerId));
        if (riderHere.IsFailure)
            return ($"Rider-arrival step failed: {riderHere.Error}", steps);

        if (string.IsNullOrEmpty(riderHere.Value!.RiderPhone))
            return ("No rider number on the delivery, so no inbound handoff call can be matched.", steps);

        steps.Add(new { step = 3, action = "Rider arrived — leg armed, awaiting the rider's inbound call" });

        // ── Step 4: the rider dials the handoff number ─────────────────
        // Drives the real inbound binding rather than asserting the state change, so the mock
        // exercises the same ANI comparison production relies on. The number returned by the arming
        // call is the rider's own, fed back in as the ANI — the only caller the binding accepts.
        var inboundCallSid = $"MOCK-DELIVERY-{Guid.NewGuid():N}";
        var inbound = await _deliveryService.HandleInboundRiderCallAsync(new HandleInboundRiderCallCommand(
            CallSid: inboundCallSid, CallerNumber: riderHere.Value.RiderPhone));
        if (!inbound.Accepted)
            return ($"Inbound handoff call was not bound: {inbound.Message}", steps);

        steps.Add(new { step = 4, action = "Inbound call bound by ANI — buyer code announced", callSid = inboundCallSid });

        // ── Step 5: verify the buyer's announced code (two-step) ──────
        var afterArrival = await _deliveryService.GetDeliveryWithBothPinsAsync(txnId);
        if (string.IsNullOrEmpty(afterArrival!.BuyerPin))
            return ("Buyer delivery code missing after rider arrival.", steps);

        var verify = await _deliveryService.VerifyDeliveryCodeAsync(new VerifyDeliveryCodeCommand(
            TransactionId: txnId, BuyerId: buyerId, Code: afterArrival.BuyerPin));
        if (verify.IsFailure || !(verify.Value?.IsMatch ?? false))
            return ($"Delivery code verification failed: {verify.Value?.Message ?? verify.Error}", steps);

        // ── Step 6: buyer taps "Package Received" to complete the handoff ──
        var confirm = await _deliveryService.ConfirmDeliveryByPinAsync(new ConfirmDeliveryByPinCommand(
            TransactionId: txnId, BuyerId: buyerId, Pin: afterArrival.BuyerPin));
        if (confirm.IsFailure)
            return ($"Delivery confirmation failed: {confirm.Error}", steps);

        steps.Add(new { step = 5, action = "Buyer delivery code verified" });
        steps.Add(new { step = 6, action = "Package Received — delivery completed" });
        return (null, steps);
    }

    /// <summary>
    /// Run a complete end-to-end mock escrow flow in one click:
    /// 1. Creates an escrow transaction between mock buyer (Alice) and seller (Bob)
    /// 2. Funds the transaction
    /// 3. Dispatches a mock rider
    /// 4. Confirms delivery and releases funds
    /// All defaults are configurable via admin mock settings.
    /// </summary>
    [HttpPost("run-escrow")]
    [Authorize(Policy = Permissions.SystemConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> RunEscrow([FromBody] MockRunEscrowRequest request)
    {
        var adminId = GetUserId();
        var steps = new List<object>();

        // ── Load configurable defaults from admin settings ────────────
        var cfgBuyerEmail = await GetConfigOrDefaultAsync("mock.default_buyer_email", "alice@test.com");
        var cfgSellerEmail = await GetConfigOrDefaultAsync("mock.default_seller_email", "bob@test.com");
        var cfgAmount = decimal.TryParse(await GetConfigOrDefaultAsync("mock.default_amount", "50000"), out var parsedAmt) ? parsedAmt : 50000m;
        var cfgDescription = await GetConfigOrDefaultAsync("mock.default_description", "Mock Item — iPhone 14 Pro Max 256GB");
        var cfgRiderName = await GetConfigOrDefaultAsync("mock.default_rider_name", "Emeka Nwosu (Mock Rider)");
        var cfgRiderPhone = await GetConfigOrDefaultAsync("mock.default_rider_phone", "08051234569");
        var cfgStepDelayMs = int.TryParse(await GetConfigOrDefaultAsync("mock.step_delay_ms", "0"), out var parsedDelay) ? parsedDelay : 0;
        var cfgAutoRefresh = (await GetConfigOrDefaultAsync("mock.auto_refresh", "true")) == "true";

        // ── Step 1: Find or validate mock users ──────────────────────
        var buyerEmail = string.IsNullOrWhiteSpace(request.BuyerEmail) ? cfgBuyerEmail : request.BuyerEmail;
        var sellerEmail = string.IsNullOrWhiteSpace(request.SellerEmail) ? cfgSellerEmail : request.SellerEmail;
        var amount = request.Amount > 0 ? request.Amount : cfgAmount;
        var description = string.IsNullOrWhiteSpace(request.Description) ? cfgDescription : request.Description;
        var riderName = string.IsNullOrWhiteSpace(request.RiderName) ? cfgRiderName : request.RiderName;
        var riderPhone = string.IsNullOrWhiteSpace(request.RiderPhone) ? cfgRiderPhone : request.RiderPhone;

        var buyer = await _userManager.FindByEmailAsync(buyerEmail)
            ?? await CreateMockUserAsync(buyerEmail, "Alice", "Adebayo", "Buyer");
        var seller = await _userManager.FindByEmailAsync(sellerEmail)
            ?? await CreateMockUserAsync(sellerEmail, "Bob", "Okafor", "Seller");

        steps.Add(new { step = 1, action = "Users found", buyer = buyer.Email, seller = seller.Email });

        // ── Step 2: Create escrow transaction ────────────────────────
        var createResult = await _escrowService.CreateTransactionAsync(new CreateTransactionCommand(
            BuyerId: buyer.Id,
            SellerId: seller.Id,
            Amount: amount,
            Currency: "NGN",
            Description: $"[Mock] {description}",
            TimelineDays: 7));

        if (createResult.IsFailure || createResult.Value is null)
            return BadRequest(new ErrorResponse($"Transaction creation failed: {createResult.Error}", 400));

        var transaction = createResult.Value;
        steps.Add(new { step = 2, action = "Transaction created", transactionId = transaction.Id, reference = transaction.Reference });

        // ── Step 3: Fund the escrow ──────────────────────────────────
        var fundResult = await _escrowService.FundTransactionAsync(new FundTransactionCommand(
            TransactionId: transaction.Id,
            BuyerId: buyer.Id));

        if (fundResult.IsFailure)
            return BadRequest(new ErrorResponse($"Funding failed: {fundResult.Error}", 400));

        steps.Add(new { step = 3, action = "Escrow funded", fundedAt = DateTime.UtcNow });

        // ── Step 4: Dispatch mock rider ──────────────────────────────
        var dispatchResult = await _deliveryService.SubmitDispatchAsync(new SubmitDispatchCommand(
            TransactionId: transaction.Id,
            SellerId: seller.Id,
            DispatchType: "InformalRider",
            RiderOrBusName: riderName,
            RiderOrBusPhone: riderPhone,
            PickupStationName: null,
            PickupStationAddress: null,
            FormalCourierName: null,
            FormalCourierTrackingCode: null,
            HandoffPhotoUrl: "https://mock-storage.com/handoff.jpg",
            HandoffPhotoTakenAt: DateTime.UtcNow,
            InformalAcknowledged: true));

        if (dispatchResult.IsFailure)
            return BadRequest(new ErrorResponse($"Dispatch failed: {dispatchResult.Error}", 400));

        steps.Add(new { step = 4, action = "Rider dispatched", rider = riderName });

        // ── Step 5: Confirm delivery through the production rider-arrival flow ──
        // (dispatch call → seller DTMF → InTransit → rider-is-here → buyer code entry)
        var (confirmFlowError, riderSteps) = await RunRiderConfirmFlowAsync(transaction.Id, seller.Id, buyer.Id);
        if (confirmFlowError is not null)
            return BadRequest(new ErrorResponse($"Delivery confirmation failed: {confirmFlowError}", 400));

        steps.AddRange(riderSteps);
        steps.Add(new { step = 5, action = "Delivery confirmed, funds released", confirmedAt = DateTime.UtcNow });

        // ── Log the complete flow ────────────────────────────────────
        _logger.LogInformation("[MOCK] Complete escrow flow executed by admin {AdminId}: Txn={Txn}, Buyer={Buyer}, Seller={Seller}, Amount={Amount}",
            adminId, transaction.Reference, buyerEmail, sellerEmail, amount);

        await LogAsync(adminId, "MockRunEscrow", "Transaction", transaction.Id.ToString(),
            $"Full escrow flow: Buyer={buyerEmail}, Seller={sellerEmail}, Amount=NGN{amount}, Ref={transaction.Reference}");

        return Ok(new
        {
            success = true,
            message = "Complete mock escrow flow executed successfully",
            transactionId = transaction.Id,
            reference = transaction.Reference,
            amount = amount,
            buyer = buyer.Email,
            seller = seller.Email,
            rider = riderName,
            steps,
            autoRefresh = cfgAutoRefresh,
        });
    }

    /// <summary>
    /// Reads a mock config value from the admin configuration store, falling back to a default if not set.
    /// </summary>
    private async Task<string> GetConfigOrDefaultAsync(string key, string defaultValue)
    {
        var result = await _configService.GetConfigurationAsync(key);
        return result.IsSuccess && !string.IsNullOrEmpty(result.Value?.Value) ? result.Value!.Value : defaultValue;
    }

    /// <summary>
    /// Update a single mock configuration value.
    /// </summary>
    [HttpPost("config")]
    [Authorize(Policy = Permissions.SystemConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SetMockConfig([FromBody] MockConfigRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Key) || !request.Key.StartsWith("mock."))
            return BadRequest(new ErrorResponse("Invalid config key — must start with 'mock.'", 400));

        var adminId = GetUserId();

        var currentCfg = await _configService.GetConfigurationAsync(request.Key);
        var expectedVersion = currentCfg.IsSuccess ? currentCfg.Value!.Version : 1;

        var result = await _configService.SetConfigurationAsync(new SetConfigurationCommand(
            request.Key, request.Value ?? "", $"Updated by admin via Mock Settings", adminId)
        {
            ExpectedVersion = expectedVersion,
            Tier = 1,
            IsSecret = false
        });

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await LogAsync(adminId, "MockConfigUpdate", "SystemConfiguration", request.Key, $"Set to '{request.Value}'");
        return Ok(new { success = true, key = request.Key, value = request.Value });
    }

    [HttpGet("riders")]
    [Authorize(Policy = Permissions.SystemConfigView)]
    public IActionResult GetMockRiders()
    {
        var riders = new[]
        {
            new { name = "Chidi Okonkwo (Mock Rider)", phone = "08031234567", vehicle = "Motorcycle", rating = 4.8, available = true },
            new { name = "Fatima Bello (Mock Rider)", phone = "08041234568", vehicle = "Bicycle", rating = 4.6, available = true },
            new { name = "Emeka Nwosu (Mock Rider)", phone = "08051234569", vehicle = "Motorcycle", rating = 4.9, available = true },
            new { name = "Aisha Mohammed (Mock Rider)", phone = "08061234560", vehicle = "Car", rating = 4.7, available = true },
            new { name = "Tunde Balogun (Mock Rider)", phone = "08071234561", vehicle = "Motorcycle", rating = 4.5, available = true },
        };
        return Ok(new { riders, total = riders.Length });
    }

    [HttpGet("test-data")]
    [Authorize(Policy = Permissions.SystemConfigView)]
    public IActionResult GetMockTestData()
    {
        return Ok(new
        {
            message = "Complete mock test data for end-to-end escrow testing",
            password = "PayGuard2024!",
            users = new[]
            {
                new { email = "alice@test.com", firstName = "Alice (Demo Buyer)", lastName = "Adebayo", role = "Buyer", nin = "91234567891", bvn = "22123456781", phone = "09012345671", bank = "GTBank (058)", account = "0123456789" },
                new { email = "bob@test.com", firstName = "Bob (Demo Seller)", lastName = "Okafor", role = "Seller", nin = "91234567892", bvn = "22123456782", phone = "09012345672", bank = "Access Bank (044)", account = "1122334455" },
                new { email = "charlie@test.com", firstName = "Charlie (Demo Buyer/Seller)", lastName = "Eze", role = "Buyer+Seller", nin = "91234567893", bvn = "22123456783", phone = "09012345673", bank = "First Bank (011)", account = "9988776655" },
                new { email = "diana@test.com", firstName = "Diana (Demo Seller)", lastName = "Yusuf", role = "Seller", nin = "91234567894", bvn = "22123456784", phone = "09012345674", bank = "UBA (033)", account = "1234098765" },
                new { email = "eve@test.com", firstName = "Eve (Demo Buyer)", lastName = "Nwachukwu", role = "Buyer", nin = "91234567895", bvn = "22123456785", phone = "09012345675", bank = "Zenith Bank (057)", account = "5555444433" },
            },
            mockRiders = new[]
            {
                new { name = "Chidi Okonkwo (Mock Rider)", phone = "08031234567", vehicle = "Motorcycle" },
                new { name = "Fatima Bello (Mock Rider)", phone = "08041234568", vehicle = "Bicycle" },
                new { name = "Emeka Nwosu (Mock Rider)", phone = "08051234569", vehicle = "Motorcycle" },
                new { name = "Aisha Mohammed (Mock Rider)", phone = "08061234560", vehicle = "Car" },
                new { name = "Tunde Balogun (Mock Rider)", phone = "08071234561", vehicle = "Motorcycle" },
            },
            banks = new[]
            {
                new { name = "GTBank", code = "058", type = "Commercial" },
                new { name = "Access Bank", code = "044", type = "Commercial" },
                new { name = "First Bank", code = "011", type = "Commercial" },
                new { name = "UBA", code = "033", type = "Commercial" },
                new { name = "Zenith Bank", code = "057", type = "Commercial" },
                new { name = "Opay", code = "100004", type = "Fintech" },
                new { name = "PalmPay", code = "100003", type = "Fintech" },
                new { name = "Moniepoint", code = "100005", type = "Fintech" },
            },
            sampleEscrowFlows = new[]
            {
                new { flow = "1. Register user", action = "POST /api/v1/auth/register {nin, deviceId, consentToNinVerification}, then set-email -> verify-email -> set-phone -> verify-phone -> setup-credentials" },
                new { flow = "2. Login", action = "POST /api/v1/auth/login" },
                new { flow = "3. Complete KYC", action = "Verify NIN (91234567891), Face Match, BVN (22123456781)" },
                new { flow = "4. Create Payment Link", action = "POST /api/v1/payment-links with item details" },
                new { flow = "5. Fund Escrow (Buyer)", action = "GET /api/v1/payment-links/{token} -> Pay -> auto-approves in mock mode" },
                new { flow = "6. Dispatch Item (Seller)", action = "POST /api/v1/delivery/{txnId}/submit-dispatch with mock rider, then POST /api/v1/delivery/{txnId}/trigger-dispatch-call" },
                new { flow = "7. Confirm Delivery (Buyer)", action = "POST /api/v1/delivery/{txnId}/confirm-delivery" },
                new { flow = "8. Funds Released", action = "Auto-released or admin resolves via Admin Portal" },
            },
        });
    }

    /// <summary>
    /// Reset all mock data: deletes mock transactions, deliveries, returns, payments, and payment links.
    /// Only affects records with "[Mock]" description prefix (created by run-escrow).
    /// Leaves mock user accounts, configs, and non-mock data intact.
    /// </summary>
    [HttpPost("reset")]
    [Authorize(Policy = Permissions.SystemConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ResetMockData()
    {
        var adminId = GetUserId();
        var results = new Dictionary<string, int>();

        // Use a transaction to ensure all-or-nothing cleanup
        using var escrowTx = await _escrowDb.Database.BeginTransactionAsync();
        using var paymentTx = await _paymentDb.Database.BeginTransactionAsync();

        try
        {
            // Find mock transaction IDs (those created by run-escrow with "[Mock]" prefix)
            var mockTxnIds = await _escrowDb.Transactions
                .Where(t => t.Description.StartsWith("[Mock]"))
                .Select(t => t.Id)
                .ToListAsync();

            if (mockTxnIds.Count == 0)
            {
                _logger.LogInformation("[MOCK] Reset requested but no mock transactions found");
                return Ok(new { success = true, message = "No mock data to clean up.", deleted = results });
            }

            // ── Escrow schema cleanup ────────────────────────────────

            // 1. Delete IVR call logs for mock delivery records
            var deliveryIds = await _escrowDb.DeliveryRecords
                .Where(d => mockTxnIds.Contains(d.TransactionId))
                .Select(d => d.Id)
                .ToListAsync();

            if (deliveryIds.Count > 0)
            {
                await _escrowDb.Database.ExecuteSqlRawAsync(
                    "DELETE FROM escrow.ivr_call_logs WHERE \"DeliveryRecordId\" = ANY({0})", deliveryIds);
            }

            // 2. Delete delivery records for mock transactions
            results["delivery_records"] = await _escrowDb.DeliveryRecords
                .Where(d => mockTxnIds.Contains(d.TransactionId))
                .ExecuteDeleteAsync();

            // 3. Delete return records for mock transactions
            results["return_records"] = await _escrowDb.ReturnRecords
                .Where(r => mockTxnIds.Contains(r.TransactionId))
                .ExecuteDeleteAsync();

            // 4. Delete transaction events for mock transactions
            results["transaction_events"] = await _escrowDb.TransactionEvents
                .Where(e => mockTxnIds.Contains(e.TransactionId))
                .ExecuteDeleteAsync();

            // 5. Delete ledger entries for mock transactions (with graceful fallback if table doesn't exist)
            try
            {
                results["ledger_entries"] = await _escrowDb.LedgerEntries
                    .Where(e => mockTxnIds.Contains(e.TransactionId))
                    .ExecuteDeleteAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[MOCK] Could not delete ledger_entries (table may not exist), skipping");
                results["ledger_entries"] = -1;
            }

            // 6. Delete buyer reassignments and link access attempts for mock transactions
            results["buyer_reassignments"] = await _escrowDb.BuyerReassignments
                .Where(r => mockTxnIds.Contains(r.TransactionId))
                .ExecuteDeleteAsync();

            results["link_access_attempts"] = await _escrowDb.LinkAccessAttempts
                .Where(a => a.TransactionId != null && mockTxnIds.Contains(a.TransactionId.Value))
                .ExecuteDeleteAsync();

            // 7. Delete the transactions themselves
            results["transactions"] = await _escrowDb.Transactions
                .Where(t => mockTxnIds.Contains(t.Id))
                .ExecuteDeleteAsync();

            await escrowTx.CommitAsync();

            // ── Payments schema cleanup ──────────────────────────────

            // 8. Delete payments linked to mock transactions (TransactionId is non-nullable Guid)
            results["payments"] = await _paymentDb.Payments
                .Where(p => mockTxnIds.Contains(p.TransactionId))
                .ExecuteDeleteAsync();

            // 9. Delete payment links linked to mock transactions (TransactionId is Guid?)
            results["payment_links"] = await _paymentDb.PaymentLinks
                .Where(p => p.TransactionId != null && mockTxnIds.Contains(p.TransactionId.Value))
                .ExecuteDeleteAsync();

            await paymentTx.CommitAsync();

            // ── Toggle mock mode off ─────────────────────────────────
            var resetCfg = await _configService.GetConfigurationAsync("mock.enabled");
            var resetVersion = resetCfg.IsSuccess ? resetCfg.Value!.Version : 1;
            var configResult = await _configService.SetConfigurationAsync(new SetConfigurationCommand(
                "mock.enabled", "false", "Automatically disabled after mock data reset", adminId)
            {
                ExpectedVersion = resetVersion,
                Tier = 1,
                IsSecret = false
            });

            // Restore payment adapter to paystack after reset
            var resetPayCfg = await _configService.GetConfigurationAsync("payment.active_provider");
            if (resetPayCfg.IsSuccess && resetPayCfg.Value?.Value == "mock")
            {
                var resetPayVersion = resetPayCfg.Value!.Version;
                await _configService.SetConfigurationAsync(new SetConfigurationCommand(
                    "payment.active_provider", "paystack",
                    "Auto-restored to paystack after mock data reset", adminId)
                {
                    ExpectedVersion = resetPayVersion,
                    Tier = 1,
                    IsSecret = false
                });
            }

            // ── Log the cleanup ──────────────────────────────────────
            var totalDeleted = results.Values.Sum();
            _logger.LogInformation("[MOCK] Reset complete: deleted {Total} records across {Tables} tables (admin {AdminId})",
                totalDeleted, results.Count, adminId);

            await LogAsync(adminId, "MockDataReset", "System", "bulk",
                $"Deleted {totalDeleted} mock records: {string.Join(", ", results.Where(r => r.Value > 0).Select(r => $"{r.Key}={r.Value}"))}");

            return Ok(new
            {
                success = true,
                message = $"Mock data reset complete. Deleted {totalDeleted} records.",
                deleted = results,
                totalDeleted,
                mockTransactionsCleared = mockTxnIds.Count,
                mockModeReset = configResult.IsSuccess
            });
        }
        catch (Exception ex)
        {
            await escrowTx.RollbackAsync();
            await paymentTx.RollbackAsync();

            _logger.LogError(ex, "[MOCK] Reset failed: {Message}", ex.Message);
            return BadRequest(new ErrorResponse($"Mock data reset failed: {ex.Message}", 500));
        }
    }

    private const string MockPassword = "PayGuard2024!"; // 12-char compliant: uppercase, lowercase, digit, special

    private async Task<ApplicationUser> CreateMockUserAsync(string email, string firstName, string lastName, string role)
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            FirstName = firstName,
            LastName = lastName,
            EmailConfirmed = true,
            PhoneNumber = "0901234567" + RandomNumberGenerator.GetInt32(0, 9),
            UserType = UserType.Backend,
            CreatedAt = DateTime.UtcNow,
            KYCStatus = KYCStatus.Verified,
            TrustScore = 70,
            // Verification-complete mock user: mint the single escrow identity + verified
            // flags so profile/verification-status responses expose it (gated on completeness).
            EscrowIdentityId = EscrowIdGenerator.Generate(),
            NinVerified = true,
            BvnVerified = true,
            FaceMatched = true,
            EmailVerified = true,
            PhoneVerified = true,
            BankName = "GTBank",
            BankAccountNumber = "0123456789",
            BankAccountName = $"{firstName} {lastName}"
        };

        var createResult = await _userManager.CreateAsync(user, MockPassword);
        if (!createResult.Succeeded)
        {
            var errors = string.Join("; ", createResult.Errors.Select(e => e.Description));
            _logger.LogError("[MOCK] Failed to create mock user {Email}: {Errors}", email, errors);
            throw new InvalidOperationException($"Failed to create mock user {email}: {errors}");
        }

        _logger.LogInformation("[MOCK] Created mock user {Email} ({Role}) with password {Password}", email, role, MockPassword);
        return user;
    }

    private async Task LogAsync(Guid adminId, string action, string entityType, string entityId, string? details = null)
    {
        // PostgreSQL audit log (visible in admin Audit Logs view)
        await _adminService.LogAdminActionAsync(new LogAdminActionCommand(
            adminId, action, entityType, entityId, details));

        // immudb immutable audit log (fire-and-forget, never blocks response)
        // Audit persistence enqueues immutable delivery work for the dedicated worker.
    }
}

// ── Request DTOs ─────────────────────────────────────────────────────

public record ToggleMockRequest(bool Enable, string? Reason = null);

public record MockFundRequest(Guid? TransactionId, decimal? Amount = null);

public record MockDispatchRequest(Guid? TransactionId, string? RiderName, string? RiderPhone, string? Notes = null);

public record MockConfirmRequest(Guid? TransactionId, string? Notes = null);

public record MockConfigRequest(string Key, string? Value = null);

public record MockRunEscrowRequest(
    string? BuyerEmail = null,
    string? SellerEmail = null,
    decimal Amount = 50000,
    string? Description = null,
    string? RiderName = null,
    string? RiderPhone = null);
