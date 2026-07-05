using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Dispute.Application;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Shared.Enums;
using PayGuard.Shared.Extensions;
using PayGuard.Web.DTOs;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Manages the dispute resolution lifecycle: opening disputes, adding evidence,
/// escalating, resolving, and dismissing disputes.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
[EnableRateLimiting("Global")]
public class DisputeController : BaseController
{
    private readonly DisputeService _disputeService;
    private readonly EscrowService _escrowService;

    public DisputeController(DisputeService disputeService, EscrowService escrowService)
    {
        _disputeService = disputeService;
        _escrowService = escrowService;
    }

    [HttpPost("{transactionId:guid}")]
    public async Task<IActionResult> Open(Guid transactionId, [FromBody] OpenDisputeRequest request)
    {
        var userId = GetUserId();
        var command = new OpenDisputeCommand(transactionId, userId, request.Reason);
        var result = await _disputeService.OpenDisputeAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    [HttpGet]
    public async Task<IActionResult> List()
    {
        var userId = GetUserId();
        var result = await _disputeService.GetDisputesByUserAsync(userId);
        return Ok(result.Value ?? []);
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var userId = GetUserId();
        var result = await _disputeService.GetDisputeAsync(id);

        if (result.IsFailure)
            return NotFound(new ErrorResponse(result.Error!, 404));

        if (!await CanAccessTransactionAsync(userId, result.Value!.TransactionId))
            return Forbid();

        return Ok(result.Value);
    }

    [HttpPost("{id:guid}/evidence")]
    public async Task<IActionResult> AddEvidence(Guid id, [FromBody] AddEvidenceRequest request)
    {
        var userId = GetUserId();
        var dispute = await _disputeService.GetDisputeAsync(id);
        if (dispute.IsFailure)
            return NotFound(new ErrorResponse(dispute.Error!, 404));

        if (!await CanAccessTransactionAsync(userId, dispute.Value!.TransactionId))
            return Forbid();

        var command = new AddEvidenceCommand(id, userId, request.FileUrl, request.Description);
        var result = await _disputeService.AddEvidenceAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    [HttpGet("transaction/{transactionId:guid}")]
    public async Task<IActionResult> GetByTransaction(Guid transactionId)
    {
        var userId = GetUserId();
        if (!await CanAccessTransactionAsync(userId, transactionId))
            return Forbid();

        var result = await _disputeService.GetDisputesByTransactionAsync(transactionId);
        return Ok(result.Value ?? []);
    }

    [HttpPost("{id:guid}/resolve")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Resolve(Guid id, [FromBody] ResolveDisputeRequest request)
    {
        var adminId = GetUserId();
        var command = new ResolveDisputeCommand(id, adminId, request.Resolution, request.AdminNotes);
        var result = await _disputeService.ResolveDisputeAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    [HttpPost("{id:guid}/dismiss")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Dismiss(Guid id, [FromBody] DismissDisputeRequest request)
    {
        var adminId = GetUserId();
        var command = new DismissDisputeCommand(id, adminId, request.Reason, request.AdminNotes);
        var result = await _disputeService.DismissDisputeAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        return Ok(result.Value);
    }

    [HttpGet("pending")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetPending()
    {
        var open = await _disputeService.GetDisputesByStatusAsync(DisputeStatus.Open);
        var underReview = await _disputeService.GetDisputesByStatusAsync(DisputeStatus.UnderReview);

        var all = new List<DisputeResult>();
        if (open.IsSuccess && open.Value is not null) all.AddRange(open.Value);
        if (underReview.IsSuccess && underReview.Value is not null) all.AddRange(underReview.Value);

        return Ok(all.OrderByDescending(d => d.CreatedAt).ToList());
    }

    private async Task<bool> CanAccessTransactionAsync(Guid userId, Guid transactionId)
    {
        var transaction = await _escrowService.GetTransactionAsync(transactionId);
        if (transaction.IsFailure || transaction.Value is null)
            return false;

        return transaction.Value.BuyerId == userId || transaction.Value.SellerId == userId;
    }

}

