using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Shared.Extensions;
using PayGuard.Wallet.Application;
using PayGuard.Wallet.Infrastructure;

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
[Route("api/[controller]")]
[Authorize]
[EnableRateLimiting("Global")]
public class TransactionsController : BaseController
{
    private readonly EscrowService _escrowService;
    private readonly WalletService _walletService;
    private readonly IHubContext<TransactionHub> _hubContext;

    public TransactionsController(
        EscrowService escrowService,
        WalletService walletService,
        IHubContext<TransactionHub> hubContext)
    {
        _escrowService = escrowService;
        _walletService = walletService;
        _hubContext = hubContext;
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

        return Ok(result.Value ?? []);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(TransactionResult), 200)]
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

        return Ok(detail);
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

        var detail = await _escrowService.GetTransactionAsync(id);
        if (detail.IsSuccess && detail.Value is not null)
        {
            var creditRef = $"RLS-{detail.Value.Reference}";
            await _walletService.CreditAsync(new CreditWalletCommand(
                detail.Value.SellerId, detail.Value.Amount, detail.Value.Currency, creditRef,
                $"Funds released for transaction {detail.Value.Reference}"));
        }

        await NotifyTransactionUpdate(id.ToString(), "released", result.Value!);
        return Ok(result.Value);
    }

    [HttpPost("{id:guid}/cancel")]
    [RequireScope("escrow:cancel")]
    [RequireStepUp]
    [ProducesResponseType(typeof(TransactionResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> Cancel(Guid id, [FromBody] CancelTransactionRequest request)
    {
        var userId = GetUserId();
        var command = new CancelTransactionCommand(id, userId, request.Reason);
        var result = await _escrowService.CancelTransactionAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        var detail = await _escrowService.GetTransactionAsync(id);
        if (detail.IsSuccess && detail.Value is not null)
        {
            var creditRef = $"CNL-{detail.Value.Reference}";
            await _walletService.CreditAsync(new CreditWalletCommand(
                detail.Value.BuyerId, detail.Value.Amount, detail.Value.Currency, creditRef,
                $"Refund for cancelled transaction {detail.Value.Reference}"));
        }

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

        var detail = await _escrowService.GetTransactionAsync(id);
        if (detail.IsSuccess && detail.Value is not null)
        {
            var creditRef = $"ARL-{detail.Value.Reference}";
            await _walletService.CreditAsync(new CreditWalletCommand(
                detail.Value.SellerId, detail.Value.Amount, detail.Value.Currency, creditRef,
                $"Funds auto-released for transaction {detail.Value.Reference}"));
        }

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
