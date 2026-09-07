using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using PayGuard.Dispute.Application;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Domain;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Extensions;

using PayGuard.Shared.DTOs;
using PayGuard.Web.DTOs;
using PayGuard.Web.Hubs;
using PayGuard.Web.Middleware;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Manages the full lifecycle of escrow transactions: creation, funding, delivery,
/// release, cancellation, and dispute initiation with real-time SignalR updates.
/// </summary>
[ApiController]
[Route("api/escrow")]
[Authorize]
[EnableRateLimiting("Global")]
public class TransactionsController : BaseController
{
    private readonly EscrowService _escrowService;
    private readonly IHubContext<TransactionHub> _hubContext;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly PaymentLinkService _paymentLinkService;
    private readonly DisputeService _disputeService;
    private readonly ILogger<TransactionsController> _logger;

    public TransactionsController(
        EscrowService escrowService,
        IHubContext<TransactionHub> hubContext,
        UserManager<ApplicationUser> userManager,
        PaymentLinkService paymentLinkService,
        DisputeService disputeService,
        ILogger<TransactionsController> logger)
    {
        _escrowService = escrowService;
        _hubContext = hubContext;
        _userManager = userManager;
        _paymentLinkService = paymentLinkService;
        _disputeService = disputeService;
        _logger = logger;
    }

    [HttpPost]
    [RequireRole("Seller")] // Escrow creation is restricted to sellers — buyers accept payment links instead.
    [ProducesResponseType(typeof(TransactionResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Create([FromBody] CreateTransactionRequest request)
    {
        var userId = GetUserId();
        var command = new CreateTransactionCommand(
            userId, request.SellerId, request.Amount,
            request.Currency, request.Description, request.TimelineDays);

        var result = await _escrowService.CreateTransactionAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await NotifyTransactionUpdate(result.Value!.Id.ToString(), "created", result.Value);

        return Ok(result.Value);
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<TransactionResult>), 200)]
    public async Task<IActionResult> List()
    {
        var userId = GetUserId();
        var result = await _escrowService.GetUserTransactionsAsync(userId);

        if (result.IsFailure || result.Value is null)
            return Ok(Array.Empty<TransactionResult>());

        return Ok(await EnrichTransactionList(result.Value));
    }

    [HttpGet("buyer-transactions")]
    [ProducesResponseType(typeof(IReadOnlyList<TransactionResult>), 200)]
    public async Task<IActionResult> GetBuyerTransactions()
    {
        var userId = GetUserId();
        var result = await _escrowService.GetBuyerTransactionsAsync(userId);

        if (result.IsFailure || result.Value is null)
            return Ok(Array.Empty<TransactionResult>());

        return Ok(await EnrichTransactionList(result.Value));
    }

    [HttpGet("seller-transactions")]
    [ProducesResponseType(typeof(IReadOnlyList<TransactionResult>), 200)]
    public async Task<IActionResult> GetSellerTransactions()
    {
        var userId = GetUserId();
        var result = await _escrowService.GetSellerTransactionsAsync(userId);

        if (result.IsFailure || result.Value is null)
            return Ok(Array.Empty<TransactionResult>());

        return Ok(await EnrichTransactionList(result.Value));
    }

    /// <summary>
    /// Enriches a list of transaction results with counterparty names and trust scores from Identity.
    /// </summary>
    private async Task<List<TransactionResult>> EnrichTransactionList(IReadOnlyList<TransactionResult> transactions)
    {
        var allUserIds = transactions
            .SelectMany(t => new[] { t.BuyerId, t.SellerId })
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToList();

        var userInfos = new Dictionary<Guid, (string? firstName, string? lastName, string? userName, decimal trustScore)>();
        foreach (var id in allUserIds)
        {
            var user = await _userManager.FindByIdAsync(id.ToString());
            if (user is not null)
                userInfos[id] = (user.FirstName, user.LastName, user.UserName, user.TrustScore);
        }

        return transactions.Select(t =>
        {
            userInfos.TryGetValue(t.BuyerId, out var buyer);
            userInfos.TryGetValue(t.SellerId, out var seller);

            return t with
            {
                BuyerName = BuildDisplayName(buyer.firstName, buyer.lastName) ?? buyer.userName ?? "Unknown",
                BuyerTrustScore = buyer.trustScore,
                SellerName = BuildDisplayName(seller.firstName, seller.lastName) ?? seller.userName ?? "Unknown",
                SellerTrustScore = seller.trustScore,
            };
        }).ToList();
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(TransactionDetailResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetById(Guid id)
    {
        var result = await _escrowService.GetTransactionAsync(id);
        if (result.IsFailure)
            return NotFound(new ErrorResponse(result.Error!, 404));

        var userId = GetUserId();
        var detail = result.Value!;

        if (detail.BuyerId != userId && detail.SellerId != userId)
            return Forbid();

        // Enrich with seller and buyer info from Identity
        var seller = await _userManager.FindByIdAsync(detail.SellerId.ToString());
        var buyer = await _userManager.FindByIdAsync(detail.BuyerId.ToString());

        var enriched = detail with
        {
            SellerName = BuildDisplayName(seller?.FirstName, seller?.LastName) ?? seller?.UserName ?? "Unknown",
            SellerPhone = seller?.PhoneNumber,
            SellerTrustScore = seller?.TrustScore ?? 0,
            BuyerName = BuildDisplayName(buyer?.FirstName, buyer?.LastName) ?? buyer?.UserName ?? "Unknown",
            BuyerPhone = buyer?.PhoneNumber,
            BuyerTrustScore = buyer?.TrustScore ?? 0,
        };

        return Ok(enriched);
    }

    [HttpPost("{id:guid}/fund")]
    [ProducesResponseType(typeof(TransactionResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> Fund(Guid id)
    {
        var userId = GetUserId();
        var command = new FundTransactionCommand(id, userId);
        var result = await _escrowService.FundTransactionAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await NotifyTransactionUpdate(id.ToString(), "funded", result.Value!);
        return Ok(result.Value);
    }

    // LEGACY: flips a transaction to InProgress WITHOUT creating a delivery
    // record or buyer PIN, which strands the dispatch flow. The UI intentionally
    // no longer calls this — sellers use DeliveryController.SubmitDispatch
    // (/api/delivery/{id}/submit-dispatch) which creates the delivery record + PIN.
    [HttpPost("{id:guid}/start-delivery")]
    [ProducesResponseType(typeof(TransactionResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> StartDelivery(Guid id)
    {
        var userId = GetUserId();
        var command = new StartDeliveryCommand(id, userId);
        var result = await _escrowService.StartDeliveryAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await NotifyTransactionUpdate(id.ToString(), "delivery_started", result.Value!);
        return Ok(result.Value);
    }

    [HttpPost("{id:guid}/confirm-delivery")]
    [ProducesResponseType(typeof(TransactionResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ConfirmDelivery(Guid id)
    {
        var userId = GetUserId();
        var command = new ConfirmDeliveryCommand(id, userId);
        var result = await _escrowService.ConfirmDeliveryAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await NotifyTransactionUpdate(id.ToString(), "delivery_confirmed", result.Value!);
        return Ok(result.Value);
    }

    [HttpPost("{id:guid}/release")]
    [RequireScope("escrow:release")]
    [RequireStepUp]
    [ProducesResponseType(typeof(TransactionResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ReleaseFunds(Guid id, [FromBody] ReleaseFundsRequest request)
    {
        var userId = GetUserId();
        var command = new ReleaseFundsCommand(id, userId, request.SettlementRef);
        var result = await _escrowService.ReleaseFundsAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await NotifyTransactionUpdate(id.ToString(), "released", result.Value!);
        return Ok(result.Value);
    }

    [HttpPost("{id:guid}/cancel")]
    [ProducesResponseType(typeof(TransactionResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> Cancel(Guid id, [FromBody] CancelTransactionRequest request)
    {
        var userId = GetUserId();
        var command = new CancelTransactionCommand(id, userId, request.Reason);
        var result = await _escrowService.CancelTransactionAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await NotifyTransactionUpdate(id.ToString(), "cancelled", result.Value!);

        // If this transaction originated from a payment link, disable the link too —
        // a cancelled transaction must not leave a live (redeemable/payable) link
        // behind. Best-effort: link bookkeeping must never fail the cancellation.
        //
        // Note: EscrowService also publishes transaction.cancelled for this cancel, so
        // TransactionCancelledLinkConsumer will invoke CancelLinkByTransactionAsync a
        // second time. That is intentional defense-in-depth — this direct hook still
        // works when RabbitMQ is down, and the consumer covers background auto-cancels
        // that never reach this controller. The call is idempotent, so the double-fire
        // is a no-op.
        try
        {
            await _paymentLinkService.CancelLinkByTransactionAsync(id, request.Reason);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex,
                "Failed to cancel payment link for cancelled transaction {TxnId}", id);
        }

        return Ok(result.Value);
    }

    [HttpPost("{id:guid}/dispute")]
    [RequireScope("escrow:dispute")]
    [RequireStepUp]
    [ProducesResponseType(typeof(TransactionResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> Dispute(Guid id, [FromBody] OpenDisputeRequest? request = null)
    {
        // The buyer's reason is surfaced verbatim to the seller, the admin
        // mediation workspace and the audit trail — never substitute a generic
        // placeholder, so the parties and the admin always see why the dispute
        // was opened and can use it as the conversation starter.
        if (string.IsNullOrWhiteSpace(request?.Reason))
            return BadRequest(new ErrorResponse("A reason for the dispute is required", 400));

        var userId = GetUserId();
        var disputeId = Guid.NewGuid();
        var command = new DisputeTransactionCommand(id, userId, disputeId);
        var result = await _escrowService.DisputeTransactionAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        // Persist the supporting Dispute record in the Dispute module (same id already
        // stamped on the transaction). The admin API and the seller/mobile dispute
        // lists read this table — without the record a Disputed transaction never
        // appears there. Best-effort: dispute resolution remains driven by the
        // transaction state machine, so a record failure is logged, not fatal.
        try
        {
            var reason = request!.Reason;
            var openResult = await _disputeService.OpenDisputeAsync(
                new OpenDisputeCommand(id, userId, reason, disputeId));
            if (openResult.IsFailure)
                _logger.LogWarning(
                    "Failed to persist dispute record for txn {TxnId}: {Error}",
                    id, openResult.Error);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to persist dispute record for txn {TxnId}", id);
        }

        await NotifyTransactionUpdate(id.ToString(), "disputed", result.Value!);
        return Ok(result.Value);
    }

    /// <summary>
    /// Reassigns the locked buyer on a transaction (§2.3 of buyer lock spec).
    /// Only allowed while the transaction is AwaitingFunding.
    /// Every reassignment is audited via the buyer_reassignments table.
    /// </summary>
    [HttpPut("{id:guid}/buyer")]
    [ProducesResponseType(typeof(TransactionResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ReassignBuyer(Guid id, [FromBody] ReassignBuyerRequest request)
    {
        var userId = GetUserId();
        var command = new ReassignBuyerCommand(id, request.NewBuyerId, userId, request.Reason);
        var result = await _escrowService.ReassignBuyerAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await NotifyTransactionUpdate(id.ToString(), "buyer_reassigned", result.Value!);
        return Ok(result.Value);
    }

    [HttpPost("{id:guid}/auto-release")]
    [RequireScope("escrow:auto-release")]
    [RequireStepUp]
    [ProducesResponseType(typeof(TransactionResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> AutoRelease(Guid id)
    {
        var settlementRef = $"ARL-{id:N}";
        var result = await _escrowService.AdminReleaseFundsAsync(id, settlementRef);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        await NotifyTransactionUpdate(id.ToString(), "auto_released", result.Value!);
        return Ok(result.Value);
    }

    [HttpGet("{id:guid}/events")]
    [ProducesResponseType(typeof(IReadOnlyList<EventResult>), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetEvents(Guid id)
    {
        var transaction = await _escrowService.GetTransactionAsync(id);
        if (transaction.IsFailure)
            return NotFound(new ErrorResponse(transaction.Error!, 404));

        return Ok(transaction.Value!.Events);
    }

    private static string? BuildDisplayName(string? firstName, string? lastName)
    {
        var fullName = $"{firstName ?? ""} {lastName ?? ""}".Trim();
        return string.IsNullOrWhiteSpace(fullName) ? null : fullName;
    }

    private async Task NotifyTransactionUpdate(string transactionId, string eventType, object data)
    {
        var payload = new { transactionId, eventType, data };

        // Per-transaction group (joined by the detail screen for live updates).
        await _hubContext.Clients.Group($"transaction:{transactionId}")
            .SendAsync("TransactionUpdated", payload);

        // Also push to the buyer/seller user groups so list/dashboard screens (which
        // never join per-transaction groups) live-refresh — e.g. the seller's
        // dashboard must flip a transaction to Disputed the moment the buyer opens
        // a dispute on their own device.
        if (data is TransactionResult txn)
        {
            if (txn.BuyerId != Guid.Empty)
            {
                await _hubContext.Clients.Group($"user:{txn.BuyerId}")
                    .SendAsync("TransactionUpdated", payload);
            }
            if (txn.SellerId != Guid.Empty)
            {
                await _hubContext.Clients.Group($"user:{txn.SellerId}")
                    .SendAsync("TransactionUpdated", payload);
            }
        }
    }
}
