using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayGuard.AdminApi.Authorization;
using PayGuard.AdminApi.Controllers;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;

namespace PayGuard.AdminApi.Controllers;

/// <summary>
/// Admin payment operations dashboard API (§11). Provides visibility into
/// outbox operations, failed operation retry, and health summary for payment ops.
///
/// NOTE: this controller had NO authorization attribute at all, which made every endpoint
/// anonymous — including the retry mutation and the payload dump. Nothing else covered it:
/// the Admin API host has no fallback authorization policy, and the network allowlist is not
/// an authentication boundary (see AdminHostRestrictionMiddleware).
/// </summary>
[ApiController]
[Route("api/admin/payment-ops")]
[Authorize(Policy = "AdminOnly")]
public class PaymentOpsController : AdminBaseController
{
    private readonly EscrowDbContext _db;

    public PaymentOpsController(EscrowDbContext db)
    {
        _db = db;
    }

    /// <summary>
    /// List payment operations with optional status filter and paging.
    /// </summary>
    [HttpGet("operations")]
    [Authorize(Policy = Permissions.PaymentsView)]
    public async Task<IActionResult> ListOperations(
        [FromQuery] string? status = null,
        [FromQuery] string? opType = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 50)
    {
        pageSize = Math.Clamp(pageSize, 1, 200);
        var safePage = Math.Max(page, 1);
        var query = _db.PendingPaymentOperations.AsNoTracking().AsQueryable();

        if (!string.IsNullOrEmpty(status) && Enum.TryParse<PaymentOpStatus>(status, ignoreCase: true, out var statusEnum))
            query = query.Where(o => o.Status == statusEnum);

        if (!string.IsNullOrEmpty(opType) && Enum.TryParse<PaymentOpType>(opType, ignoreCase: true, out var typeEnum))
            query = query.Where(o => o.OpType == typeEnum);

        var total = await query.CountAsync();
        var items = await query
            .OrderByDescending(o => o.CreatedAt)
            .Skip((safePage - 1) * pageSize)
            .Take(pageSize)
            .Select(o => new PaymentOpDto
            {
                Id = o.Id,
                TransactionId = o.TransactionId,
                DisputeId = o.DisputeId,
                OpType = o.OpType.ToString(),
                Status = o.Status.ToString(),
                IdempotencyKey = o.IdempotencyKey,
                AttemptCount = o.AttemptCount,
                LastError = o.LastError,
                ProviderReference = o.ProviderReference,
                CreatedAt = o.CreatedAt,
                SubmittedAt = o.SubmittedAt,
                ConfirmedAt = o.ConfirmedAt
            })
            .ToListAsync();

        return Ok(new { total, page, pageSize, items });
    }

    /// <summary>
    /// Detail view of a single payment operation.
    /// </summary>
    [HttpGet("operations/{id:guid}")]
    [Authorize(Policy = Permissions.PaymentsView)]
    public async Task<IActionResult> GetOperation(Guid id)
    {
        var op = await _db.PendingPaymentOperations
            .AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == id);

        if (op is null) return NotFound();

        return Ok(new PaymentOpDetailDto
        {
            Id = op.Id,
            TransactionId = op.TransactionId,
            DisputeId = op.DisputeId,
            OpType = op.OpType.ToString(),
            Status = op.Status.ToString(),
            PayloadJson = op.PayloadJson,
            IdempotencyKey = op.IdempotencyKey,
            AttemptCount = op.AttemptCount,
            LastError = op.LastError,
            ProviderReference = op.ProviderReference,
            CreatedAt = op.CreatedAt,
            SubmittedAt = op.SubmittedAt,
            ConfirmedAt = op.ConfirmedAt
        });
    }

    /// <summary>
    /// Force-retry a failed operation by resetting it to Pending.
    /// Only allowed for Failed operations. The background executor will pick it up.
    /// </summary>
    [HttpPost("operations/{id:guid}/retry")]
    [Authorize(Policy = Permissions.TransactionsManage)]
    public async Task<IActionResult> RetryOperation(Guid id)
    {
        var op = await _db.PendingPaymentOperations.FirstOrDefaultAsync(o => o.Id == id);
        if (op is null) return NotFound();

        if (op.Status != PaymentOpStatus.Failed)
            return BadRequest(new { error = "Only failed operations can be retried." });

        op.ResetForRetry($"retry-{DateTimeOffset.UtcNow.Ticks}");
        await _db.SaveChangesAsync();

        return Ok(new { op.Id, op.Status, message = "Operation reset to Pending for retry." });
    }

    /// <summary>
    /// Payment ops health summary: counts by status and op type.
    /// </summary>
    [HttpGet("health")]
    [Authorize(Policy = Permissions.PaymentsView)]
    public async Task<IActionResult> GetHealth()
    {
        var ops = _db.PendingPaymentOperations.AsNoTracking();

        var byStatus = await ops
            .GroupBy(o => o.Status)
            .Select(g => new { Status = g.Key.ToString(), Count = g.Count() })
            .ToListAsync();

        var byType = await ops
            .GroupBy(o => o.OpType)
            .Select(g => new { OpType = g.Key.ToString(), Count = g.Count() })
            .ToListAsync();

        var staleCount = await ops
            .CountAsync(o => o.Status == PaymentOpStatus.Submitted && o.SubmittedAt < DateTimeOffset.UtcNow.AddMinutes(-30));

        return Ok(new
        {
            byStatus,
            byType,
            staleSubmittedCount = staleCount
        });
    }
}

public class PaymentOpDto
{
    public Guid Id { get; set; }
    public Guid TransactionId { get; set; }
    public Guid? DisputeId { get; set; }
    public string OpType { get; set; } = "";
    public string Status { get; set; } = "";
    public string IdempotencyKey { get; set; } = "";
    public int AttemptCount { get; set; }
    public string? LastError { get; set; }
    public string? ProviderReference { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public DateTimeOffset? ConfirmedAt { get; set; }
}

public class PaymentOpDetailDto : PaymentOpDto
{
    public string PayloadJson { get; set; } = "";
}
