using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.Enums;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Score appeal endpoints (§10) — user-facing appeal creation and status tracking.
/// Admins review, grant, or deny appeals via the AdminController.
/// </summary>
[ApiController]
[Authorize]
[EnableRateLimiting("Global")]
[Route("api/trust-score/appeals")]
public class ScoreAppealController : BaseController
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly Identity.Infrastructure.IdentityDbContext _identityDbContext;
    private readonly ILogger<ScoreAppealController> _logger;

    public ScoreAppealController(
        UserManager<ApplicationUser> userManager,
        Identity.Infrastructure.IdentityDbContext identityDbContext,
        ILogger<ScoreAppealController> logger)
    {
        _userManager = userManager;
        _identityDbContext = identityDbContext;
        _logger = logger;
    }

    /// <summary>
    /// List score appeals for the current user.
    /// GET /api/v1/trust-score/appeals
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<ScoreAppealResponse>), 200)]
    public async Task<IActionResult> GetMyAppeals()
    {
        var userId = GetUserId();
        var appeals = await _identityDbContext.ScoreAppeals
            .Where(a => a.UserId == userId)
            .OrderByDescending(a => a.CreatedAt)
            .Take(20)
            .Select(a => new ScoreAppealResponse(
                a.Id, a.RelatedEventId, a.Status.ToString(), a.UserStatement,
                a.AdminNotes, a.CreatedAt, a.ResolvedAt))
            .ToListAsync();

        return Ok(appeals);
    }

    /// <summary>
    /// Create a new score appeal against a ledger event.
    /// POST /api/v1/trust-score/appeals
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(ScoreAppealResponse), 200)]
    [ProducesResponseType(400)]
    public async Task<IActionResult> CreateAppeal([FromBody] CreateScoreAppealRequest request)
    {
        var userId = GetUserId();

        // Verify the ledger event exists and belongs to this user
        var ledgerEvent = await _identityDbContext.TrustScoreEventLedgers
            .FirstOrDefaultAsync(l => l.Id == request.EventId && l.UserId == userId);

        if (ledgerEvent is null)
            return BadRequest(new { error = "Ledger event not found or does not belong to you" });

        // Only certain event types are appealable
        if (ledgerEvent.EventType != TrustScoreEventType.DisputeResolvedAgainstUser &&
            ledgerEvent.EventType != TrustScoreEventType.ManualAdminAdjustment)
        {
            return BadRequest(new { error = "This type of score change cannot be appealed" });
        }

        // Check for existing open appeal on this event
        var existing = await _identityDbContext.ScoreAppeals
            .AnyAsync(a => a.RelatedEventId == request.EventId && a.Status == ScoreAppealStatus.Open);

        if (existing)
            return BadRequest(new { error = "An open appeal already exists for this score change" });

        var appeal = new ScoreAppeal
        {
            UserId = userId,
            RelatedEventId = request.EventId,
            UserStatement = request.Statement,
            Status = ScoreAppealStatus.Open,
            CreatedAt = DateTime.UtcNow
        };

        _identityDbContext.ScoreAppeals.Add(appeal);
        await _identityDbContext.SaveChangesAsync();

        _logger.LogInformation("Score appeal {AppealId} created by user {UserId} for event {EventId}",
            appeal.Id, userId, request.EventId);

        return Ok(new ScoreAppealResponse(
            appeal.Id, appeal.RelatedEventId, appeal.Status.ToString(),
            appeal.UserStatement, null, appeal.CreatedAt, null));
    }
}

// ── DTOs ─────────────────────────────────────────────────────────────

public record ScoreAppealResponse(
    Guid Id, Guid EventId, string Status, string Statement,
    string? AdminNotes, DateTime CreatedAt, DateTime? ResolvedAt);

public record CreateScoreAppealRequest(
    Guid EventId,
    [StringLength(2000, MinimumLength = 10)] string Statement);
