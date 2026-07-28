using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Domain;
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

    public TransactionsController(
        EscrowService escrowService,
        IHubContext<TransactionHub> hubContext,
        UserManager<ApplicationUser> userManager)
    {
        _escrowService = escrowService;
        _hubContext = hubContext;
        _userManager = userManager;
    }

    [HttpPost]
    [ProducesResponseType(typeof(TransactionResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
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

        var users = new Dictionary<Guid, ApplicationUser>();
        foreach (var id in allUserIds)
        {
            var user = await _userManager.FindByIdAsync(id.ToString());
            if (user is not null)
                users[id] = user;
        }

        return transactions.Select(t =>
        {
            var buyer = users.GetValueOrDefault(t.BuyerId);
            var seller = users.GetValueOrDefault(t.SellerId);

            return t with
            {
                BuyerName = buyer?.FirstName != null ? $"{buyer.FirstName} {buyer.LastName}" : buyer?.UserName ?? "Unknown",
                BuyerTrustScore = buyer?.TrustScore ?? 0,
                SellerName = seller?.FirstName != null ? $"{seller.FirstName} {seller.LastName}" : seller?.UserName ?? "Unknown",
                SellerTrustScore = seller?.TrustScore ?? 0,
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
            SellerName = seller?.FirstName != null ? $"{seller.FirstName} {seller.LastName}" : seller?.UserName ?? "Unknown",
            SellerPhone = seller?.PhoneNumber,
            SellerTrustScore = seller?.TrustScore ?? 0,
            BuyerName = buyer?.FirstName != null ? $"{buyer.FirstName} {buyer.LastName}" : buyer?.UserName ?? "Unknown",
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
        return Ok(result.Value);
    }

    [HttpPost("{id:guid}/dispute")]
    [RequireScope("escrow:dispute")]
    [RequireStepUp]
    [ProducesResponseType(typeof(TransactionResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> Dispute(Guid id)
    {
        var userId = GetUserId();
        var disputeId = Guid.NewGuid();
        var command = new DisputeTransactionCommand(id, userId, disputeId);
        var result = await _escrowService.DisputeTransactionAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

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

    private async Task NotifyTransactionUpdate(string transactionId, string eventType, object data)
    {
        await _hubContext.Clients.Group($"transaction:{transactionId}")
            .SendAsync("TransactionUpdated", new { transactionId, eventType, data });
    }
}
