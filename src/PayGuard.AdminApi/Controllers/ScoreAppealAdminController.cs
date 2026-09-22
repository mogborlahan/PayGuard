using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayGuard.AdminApi.Authorization;
using PayGuard.AdminApi.Infrastructure;
using PayGuard.Identity.Domain;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Enums;
using IdentityDbContext = PayGuard.Identity.Infrastructure.IdentityDbContext;

namespace PayGuard.AdminApi.Controllers;

/// <summary>
/// Admin score appeal management (§10) — list, escalate, grant, and deny appeals.
/// Score appeals allow users to contest dispute and admin-adjustment score changes.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize(Policy = "AdminOnly")]
[EnableRateLimiting("Global")]
public class ScoreAppealAdminController : AdminBaseController
{
    private readonly TrustScoreEventService _trustScoreEvents;
    private readonly ILogger<ScoreAppealAdminController> _logger;

    public ScoreAppealAdminController(
        TrustScoreEventService trustScoreEvents,
        ILogger<ScoreAppealAdminController> logger)
    {
        _trustScoreEvents = trustScoreEvents;
        _logger = logger;
    }

    /// <summary>
    /// List score appeals, optionally filtered by status.
    /// GET /api/v1/ScoreAppealAdmin?status=Open
    /// </summary>
    [HttpGet]
    [Authorize(Policy = Permissions.DisputesView)]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetScoreAppeals([FromQuery] string? status)
    {
        var idCtx = HttpContext.RequestServices
            .GetRequiredService<IdentityDbContext>();

        IQueryable<ScoreAppeal> query = idCtx.ScoreAppeals
            .Include(a => a.User)
            .Include(a => a.RelatedEvent)
            .OrderByDescending(a => a.CreatedAt);

        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<ScoreAppealStatus>(status, true, out var parsedStatus))
        {
            query = query.Where(a => a.Status == parsedStatus);
        }

        var appeals = await query.Take(100).ToListAsync();

        return Ok(appeals.Select(a => new
        {
            a.Id,
            a.UserId,
            UserName = $"{a.User.FirstName} {a.User.LastName}",
            UserEmail = a.User.Email,
            a.RelatedEventId,
            EventReason = a.RelatedEvent.ReasonText,
            EventType = a.RelatedEvent.EventType.ToString(),
            ScoreDelta = a.RelatedEvent.AppliedScoreDelta,
            Status = a.Status.ToString(),
            a.UserStatement,
            a.AdminNotes,
            a.CreatedAt,
            a.ResolvedAt
        }).ToList());
    }

    /// <summary>
    /// Grant a score appeal — reverses the penalty and triggers recompute.
    /// POST /api/v1/ScoreAppealAdmin/{appealId}/grant
    /// </summary>
    [HttpPost("{appealId:guid}/grant")]
    [Authorize(Policy = Permissions.DisputesResolve)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GrantScoreAppeal(Guid appealId, [FromBody] ResolveAppealRequest request)
    {
        var adminId = GetUserId();
        var idCtx = HttpContext.RequestServices
            .GetRequiredService<IdentityDbContext>();

        var appeal = await idCtx.ScoreAppeals
            .Include(a => a.RelatedEvent)
            .FirstOrDefaultAsync(a => a.Id == appealId);

        if (appeal is null)
            return NotFound(new ErrorResponse("Appeal not found", 404));

        if (appeal.Status != ScoreAppealStatus.Open && appeal.Status != ScoreAppealStatus.UnderReview)
            return BadRequest(new ErrorResponse("Appeal is already resolved", 400));

        appeal.Status = ScoreAppealStatus.Granted;
        appeal.ResolvedBy = adminId;
        appeal.AdminNotes = request.Notes;
        appeal.ResolvedAt = DateTime.UtcNow;
        await idCtx.SaveChangesAsync();

        // Create compensating ledger entry
        var ledgerEntry = new TrustScoreEventLedger
        {
            UserId = appeal.UserId,
            EventType = TrustScoreEventType.AppealGranted,
            RawScoreDelta = -appeal.RelatedEvent.AppliedScoreDelta,
            AppliedScoreDelta = -appeal.RelatedEvent.AppliedScoreDelta,
            RunningStandingScoreAfter = 0,
            RunningDisplayedTierAfter = StandingTier.Good,
            ScoringConfigVersionId = appeal.RelatedEvent.ScoringConfigVersionId,
            ReasonText = $"Appeal granted: reversed penalty of {appeal.RelatedEvent.AppliedScoreDelta} points",
            CreatedAt = DateTime.UtcNow
        };
        idCtx.TrustScoreEventLedgers.Add(ledgerEntry);
        await idCtx.SaveChangesAsync();

        // Trigger full recompute — recalculates standing score, tier, and trend
        // from all current ledger events (including the compensating entry we just added)
        await _trustScoreEvents.RecordAppealGrantedAsync(appeal.UserId);

        _logger.LogInformation("Score appeal {AppealId} granted by admin {AdminId}: {Notes}",
            appealId, adminId, request.Notes);
        return Ok(new { message = "Appeal granted. Score penalty reversed. Full recompute triggered." });
    }

    /// <summary>
    /// Deny a score appeal.
    /// POST /api/v1/ScoreAppealAdmin/{appealId}/deny
    /// </summary>
    [HttpPost("{appealId:guid}/deny")]
    [Authorize(Policy = Permissions.DisputesResolve)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> DenyScoreAppeal(Guid appealId, [FromBody] ResolveAppealRequest request)
    {
        var adminId = GetUserId();
        var idCtx = HttpContext.RequestServices
            .GetRequiredService<IdentityDbContext>();

        var appeal = await idCtx.ScoreAppeals
            .FirstOrDefaultAsync(a => a.Id == appealId);

        if (appeal is null)
            return NotFound(new ErrorResponse("Appeal not found", 404));

        if (appeal.Status != ScoreAppealStatus.Open && appeal.Status != ScoreAppealStatus.UnderReview)
            return BadRequest(new ErrorResponse("Appeal is already resolved", 400));

        appeal.Status = ScoreAppealStatus.Denied;
        appeal.ResolvedBy = adminId;
        appeal.AdminNotes = request.Notes;
        appeal.ResolvedAt = DateTime.UtcNow;
        await idCtx.SaveChangesAsync();

        _logger.LogInformation("Score appeal {AppealId} denied by admin {AdminId}: {Notes}",
            appealId, adminId, request.Notes);
        return Ok(new { message = "Appeal denied." });
    }

    /// <summary>
    /// Escalate a score appeal to UnderReview status.
    /// POST /api/v1/ScoreAppealAdmin/{appealId}/escalate
    /// </summary>
    [HttpPost("{appealId:guid}/escalate")]
    [Authorize(Policy = Permissions.DisputesEscalate)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> EscalateScoreAppeal(Guid appealId, [FromBody] ResolveAppealRequest request)
    {
        var adminId = GetUserId();
        var idCtx = HttpContext.RequestServices
            .GetRequiredService<IdentityDbContext>();

        var appeal = await idCtx.ScoreAppeals
            .FirstOrDefaultAsync(a => a.Id == appealId);

        if (appeal is null)
            return NotFound(new ErrorResponse("Appeal not found", 404));

        if (appeal.Status != ScoreAppealStatus.Open)
            return BadRequest(new ErrorResponse("Only open appeals can be escalated", 400));

        appeal.Status = ScoreAppealStatus.UnderReview;
        appeal.AdminNotes = request.Notes;
        await idCtx.SaveChangesAsync();

        _logger.LogInformation("Score appeal {AppealId} escalated by admin {AdminId}: {Notes}",
            appealId, adminId, request.Notes);
        return Ok(new { message = "Appeal escalated for review." });
    }
}
