using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayGuard.AdminApi.Authorization;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;

namespace PayGuard.AdminApi.Controllers;

/// <summary>
/// Admin surface for ledger-reconciliation anomalies (spec §10/§15). When the internal ledger
/// disagrees with the payment provider — unknown provider reference, amount mismatch, permanently
/// failed payment op — a <see cref="LedgerReconciliationAnomaly"/> is recorded. Amount mismatches
/// are NEVER auto-corrected; a senior operator investigates here and marks the anomaly resolved.
/// </summary>
[ApiController]
[Route("api/admin/reconciliation")]
[Authorize(Policy = "AdminOnly")]
[EnableRateLimiting("Global")]
public class LedgerReconciliationAdminController : AdminBaseController
{
    private readonly EscrowDbContext _escrowDb;
    private readonly ILogger<LedgerReconciliationAdminController> _logger;

    public LedgerReconciliationAdminController(
        EscrowDbContext escrowDb,
        ILogger<LedgerReconciliationAdminController> logger)
    {
        _escrowDb = escrowDb;
        _logger = logger;
    }

    /// <summary>Lists reconciliation anomalies, newest first. Pass <c>openOnly=true</c> for unresolved only.</summary>
    [HttpGet("anomalies")]
    [Authorize(Policy = Permissions.TransactionsView)]
    [ProducesResponseType(typeof(IReadOnlyList<ReconciliationAnomalyResult>), 200)]
    public async Task<IActionResult> List([FromQuery] bool openOnly = false)
    {
        var query = _escrowDb.LedgerReconciliationAnomalies.AsQueryable();
        if (openOnly)
            query = query.Where(a => !a.Resolved);

        var items = await query.OrderByDescending(a => a.DetectedAt).ToListAsync();
        return Ok(items.Select(a => new ReconciliationAnomalyResult(
            a.Id, a.AnomalyType, a.Details, a.TransactionId, a.DisputeId, a.Resolved, a.DetectedAt)).ToList());
    }

    /// <summary>Marks an anomaly resolved after a human operator has investigated.</summary>
    [HttpPost("anomalies/{id:guid}/resolve")]
    [Authorize(Policy = Permissions.TransactionsManage)]
    [ProducesResponseType(204)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> Resolve(Guid id)
    {
        var anomaly = await _escrowDb.LedgerReconciliationAnomalies.FindAsync(id);
        if (anomaly is null)
            return NotFound(new { message = "Anomaly not found" });

        anomaly.MarkResolved();
        await _escrowDb.SaveChangesAsync();

        _logger.LogWarning("Reconciliation anomaly {Id} ({Type}) marked resolved by admin {Admin}",
            id, anomaly.AnomalyType, GetUserId());
        return NoContent();
    }
}

/// <summary>A reconciliation anomaly row for the admin list.</summary>
public record ReconciliationAnomalyResult(
    Guid Id,
    string AnomalyType,
    string Details,
    Guid? TransactionId,
    Guid? DisputeId,
    bool Resolved,
    DateTimeOffset DetectedAt);
