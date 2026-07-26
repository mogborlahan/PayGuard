using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Enums;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Trust score endpoints — self-view and counterparty-view.
/// Self-view shows full detail including factors, recent changes, and appeal availability.
/// Counterparty-view shows only experience + standing tier + verified badge.
/// </summary>
[ApiController]
[Authorize]
[EnableRateLimiting("Global")]
public class TrustScoreController : BaseController
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly Identity.Infrastructure.IdentityDbContext _identityDbContext;
    private readonly ILogger<TrustScoreController> _logger;

    public TrustScoreController(
        UserManager<ApplicationUser> userManager,
        Identity.Infrastructure.IdentityDbContext identityDbContext,
        ILogger<TrustScoreController> logger)
    {
        _userManager = userManager;
        _identityDbContext = identityDbContext;
        _logger = logger;
    }

    /// <summary>
    /// Self-view trust score — full detail including factors, recent changes, and appeal availability.
    /// GET /api/trust-score
    /// </summary>
    [HttpGet("~/api/trust-score/me")]
    [ProducesResponseType(typeof(TrustScoreSelfViewResponse), 200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> GetMyTrustScore()
    {
        var userId = GetUserId();
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return NotFound(new { error = "User not found" });

        var snapshot = await _identityDbContext.TrustScoreSnapshots
            .FirstOrDefaultAsync(s => s.UserId == userId);

        if (snapshot is null)
        {
            // No computed snapshot yet — return default with FAIR standing
            // (DEFAULT_NEW_USER_SCORE = 50 → FAIR tier = 30-54)
            return Ok(new TrustScoreSelfViewResponse(
                "New",
                "New User",
                "Fair",
                "Fair Standing",
                "Stable",
                0,
                [new TrustScoreFactor("HISTORY", "NEUTRAL", "Not enough history yet")],
                [],
                false));
        }

        // Recent changes from the ledger (last 50 — more for filtering)
        var recentChanges = await _identityDbContext.TrustScoreEventLedgers
            .Where(l => l.UserId == userId)
            .OrderByDescending(l => l.CreatedAt)
            .Take(50)
            .ToListAsync();

        // Visibility threshold: suppress WINDOW_ROLLOFF events with small deltas (< 5 points)
        // from the user-facing change log to avoid a confusing stream of tiny automatic adjustments.
        // See §9 (Anti-Gaming Safeguards) of Trust Score System — Hardened Architecture.
        var changes = recentChanges
            .Where(c => c.EventType != TrustScoreEventType.WindowRolloff
                || Math.Abs(c.AppliedScoreDelta) >= 5)
            .Take(10)
            .Select(c => new TrustScoreChange(
                c.CreatedAt,
                c.ReasonText,
                c.AppliedScoreDelta >= 0 ? "UP" : "DOWN",
                c.EventType == TrustScoreEventType.ManualAdminAdjustment || c.EventType == TrustScoreEventType.DisputeResolvedAgainstUser,
                c.Id.ToString()))
            .ToList();

        // Factors — reconstruct from the snapshot's scoring context
        var factors = new List<TrustScoreFactor>();

        if (user.KYCStatus == Shared.Enums.KYCStatus.Verified)
            factors.Add(new TrustScoreFactor("KYC", "POSITIVE", "Identity verified"));

        if (snapshot.TotalCompletedTransactions > 0)
            factors.Add(new TrustScoreFactor("COMPLETION_RATE", "POSITIVE",
                $"{snapshot.TotalCompletedTransactions} completed transactions"));

        if (factors.Count == 0)
            factors.Add(new TrustScoreFactor("HISTORY", "NEUTRAL", "Not enough history yet"));

        var experienceLabel = snapshot.ExperienceLevel switch
        {
            ExperienceLevel.New => "New User",
            ExperienceLevel.Developing => "Developing",
            ExperienceLevel.Experienced => "Experienced",
            ExperienceLevel.Veteran => "Veteran",
            _ => "New User"
        };

        var standingLabel = snapshot.DisplayedStandingTier switch
        {
            StandingTier.Poor => "Poor Standing",
            StandingTier.Fair => "Fair Standing",
            StandingTier.Good => "Good Standing",
            StandingTier.Strong => "Strong Standing",
            StandingTier.Excellent => "Excellent Standing",
            _ => "Good Standing"
        };

        return Ok(new TrustScoreSelfViewResponse(
            snapshot.ExperienceLevel.ToString(),
            experienceLabel,
            snapshot.DisplayedStandingTier.ToString(),
            standingLabel,
            snapshot.Trend.ToString(),
            snapshot.TotalCompletedTransactions,
            factors,
            changes,
            changes.Any(c => c.Appealable)));
    }

    /// <summary>
    /// Counterparty-view trust badge — deliberately minimal.
    /// GET /api/users/{userId:guid}/trust-badge
    /// </summary>
    [HttpGet("~/api/users/{userId:guid}/trust-badge")]
    [ProducesResponseType(typeof(TrustScoreBadgeResponse), 200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> GetUserTrustBadge(Guid userId)
    {
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return NotFound(new { error = "User not found" });

        var snapshot = await _identityDbContext.TrustScoreSnapshots
            .FirstOrDefaultAsync(s => s.UserId == userId);

        if (snapshot is null)
        {
            return Ok(new TrustScoreBadgeResponse(
                "New", "Good",
                user.KYCStatus == Shared.Enums.KYCStatus.Verified,
                0));
        }

        return Ok(new TrustScoreBadgeResponse(
            snapshot.ExperienceLevel.ToString(),
            snapshot.DisplayedStandingTier.ToString(),
            user.KYCStatus == Shared.Enums.KYCStatus.Verified,
            snapshot.TotalCompletedTransactions));
    }
}
