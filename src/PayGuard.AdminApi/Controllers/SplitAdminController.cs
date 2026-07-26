using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayGuard.AdminApi.Authorization;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Shared.Extensions;

namespace PayGuard.AdminApi.Controllers;

/// <summary>
/// Admin endpoints for managing split instructions (multi-party release / royalty splits)
/// on escrow transactions. Admins can view, add, and remove split beneficiaries.
/// Split instructions are processed during release — each beneficiary gets their
/// percentage of the payout via the settlement service.
/// </summary>
[Route("api/[controller]")]
[Authorize(Policy = Permissions.TransactionsManage)]
public class SplitAdminController : AdminBaseController
{
    private readonly EscrowDbContext _dbContext;
    private readonly ILogger<SplitAdminController> _logger;

    public SplitAdminController(
        EscrowDbContext dbContext,
        ILogger<SplitAdminController> logger)
    {
        _dbContext = dbContext;
        _logger = logger;
    }

    /// <summary>
    /// GET /api/v1/split-admin/{transactionId} — returns all split instructions for a transaction.
    /// </summary>
    [HttpGet("{transactionId:guid}")]
    [ProducesResponseType(typeof(IReadOnlyList<SplitResult>), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> GetSplits(Guid transactionId)
    {
        var transaction = await _dbContext.Transactions.FindAsync(transactionId);
        if (transaction is null)
            return BadRequest(new ErrorResponse("Transaction not found", 400));

        var splits = await _dbContext.SplitInstructions
            .Where(s => s.TransactionId == transactionId)
            .OrderBy(s => s.CreatedAt)
            .ToListAsync();

        var results = splits.Select(s => new SplitResult(
            s.Id, s.TransactionId, s.BeneficiaryId, s.Percentage, s.Amount,
            s.Label, s.Status, s.CreatedAt, s.ProcessedAt)).ToList();

        return Ok(new
        {
            transactionId,
            reference = transaction.Reference,
            totalPercentage = splits.Sum(s => s.Percentage),
            remainingPercentage = 100m - splits.Sum(s => s.Percentage),
            items = results
        });
    }

    /// <summary>
    /// POST /api/v1/split-admin/{transactionId} — adds a split instruction.
    /// </summary>
    [HttpPost("{transactionId:guid}")]
    [Authorize(Policy = Permissions.TransactionsManage)]
    [ProducesResponseType(typeof(SplitResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> AddSplit(Guid transactionId, [FromBody] AddSplitRequest request)
    {
        if (request.Percentage <= 0 || request.Percentage > 100)
            return BadRequest(new ErrorResponse("Percentage must be between 1 and 100", 400));

        var transaction = await _dbContext.Transactions.FindAsync(transactionId);
        if (transaction is null)
            return BadRequest(new ErrorResponse("Transaction not found", 400));

        // Check transaction is not already released
        var releasedStatuses = new[]
        {
            PayGuard.Shared.Enums.TransactionStatus.Released,
            PayGuard.Shared.Enums.TransactionStatus.PayoutInitiated,
            PayGuard.Shared.Enums.TransactionStatus.PayoutSettled,
            PayGuard.Shared.Enums.TransactionStatus.Refunded,
            PayGuard.Shared.Enums.TransactionStatus.Cancelled
        };
        if (releasedStatuses.Contains(transaction.Status))
            return BadRequest(new ErrorResponse("Cannot modify splits on a completed/closed transaction", 400));

        // Check total percentage doesn't exceed 100%
        var currentTotal = await _dbContext.SplitInstructions
            .Where(s => s.TransactionId == transactionId)
            .SumAsync(s => s.Percentage);

        if (currentTotal + request.Percentage > 100)
            return BadRequest(new ErrorResponse(
                $"Adding {request.Percentage}% would exceed 100% (current total: {currentTotal}%)", 400));

        // Check for duplicate beneficiary
        var existing = await _dbContext.SplitInstructions
            .AnyAsync(s => s.TransactionId == transactionId && s.BeneficiaryId == request.BeneficiaryId);
        if (existing)
            return BadRequest(new ErrorResponse("A split instruction for this beneficiary already exists on this transaction", 400));

        var split = new SplitInstruction(transactionId, request.BeneficiaryId, request.Percentage, request.Label);
        split.CalculateAmount(transaction.Amount);

        _dbContext.SplitInstructions.Add(split);
        await _dbContext.SaveChangesAsync();

        var adminId = GetUserId();
        _logger.LogInformation("Admin {AdminId} added split {SplitId} ({Pct}%) to transaction {TxnId} for beneficiary {BenId}",
            adminId, split.Id, split.Percentage, transactionId, split.BeneficiaryId);

        return Ok(new SplitResult(
            split.Id, split.TransactionId, split.BeneficiaryId, split.Percentage, split.Amount,
            split.Label, split.Status, split.CreatedAt, split.ProcessedAt));
    }

    /// <summary>
    /// DELETE /api/v1/split-admin/{splitId} — removes a split instruction.
    /// </summary>
    [HttpDelete("{splitId:guid}")]
    [Authorize(Policy = Permissions.TransactionsManage)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> RemoveSplit(Guid splitId)
    {
        var split = await _dbContext.SplitInstructions.FindAsync(splitId);
        if (split is null)
            return BadRequest(new ErrorResponse("Split instruction not found", 400));

        if (split.Status == "Processed")
            return BadRequest(new ErrorResponse("Cannot remove a processed split instruction", 400));

        var adminId = GetUserId();
        _dbContext.SplitInstructions.Remove(split);
        await _dbContext.SaveChangesAsync();

        _logger.LogInformation("Admin {AdminId} removed split {SplitId} from transaction {TxnId}",
            adminId, splitId, split.TransactionId);

        return Ok(new { message = "Split instruction removed", splitId });
    }
}

// ── Result DTOs ──────────────────────────────────────────────────

public record SplitResult(
    Guid Id,
    Guid TransactionId,
    Guid BeneficiaryId,
    decimal Percentage,
    decimal Amount,
    string? Label,
    string Status,
    DateTime CreatedAt,
    DateTime? ProcessedAt);

public record AddSplitRequest(
    Guid BeneficiaryId,
    decimal Percentage,
    string? Label = null);

public record ErrorResponse(string Error, int StatusCode);
