using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.Enums;
using StackExchange.Redis;

namespace PayGuard.AdminApi.Infrastructure;

/// <summary>
/// Lightweight service for recording trust score events and triggering recomputes.
/// Used by AdminApi controllers to wire event-driven recompute triggers (§7)
/// for dispute resolution and transaction completion flows.
/// Avoids cross-project dependency on PayGuard.Web's TrustScoreCalculationService.
/// </summary>
public class TrustScoreEventService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TrustScoreEventService> _logger;
    private readonly IConnectionMultiplexer _redis;

    // Anti-gaming: max recompute-triggering events per hour per user to prevent curve probing (§9)
    private static readonly TimeSpan RateLimitWindow = TimeSpan.FromHours(1);
    private const int MaxEventsPerHour = 20;

    public TrustScoreEventService(
        IServiceScopeFactory scopeFactory,
        ILogger<TrustScoreEventService> logger,
        IConnectionMultiplexer redis)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        _redis = redis;
    }

    /// <summary>
    /// Records a dispute-resolved event in the trust score ledger and triggers recompute.
    /// Called after a dispute is resolved against a user.
    /// </summary>
    /// <summary>
    /// Checks if this user has exceeded the recompute rate limit.
    /// Returns true if the action should be rate-limited (blocked).
    /// Anti-gaming safeguard: max N events/hour per user to prevent curve probing (§9).
    /// </summary>
    private async Task<bool> IsRateLimitedAsync(Guid userId)
    {
        try
        {
            var db = _redis.GetDatabase();
            var key = $"trust_score_recompute_rate:{userId:N}";
            var count = (int)await db.StringGetAsync(key);

            if (count >= MaxEventsPerHour)
            {
                var ttl = await db.KeyTimeToLiveAsync(key);
                var remainingMinutes = ttl?.TotalMinutes is > 0 ? (int)ttl.Value.TotalMinutes : 60;
                _logger.LogWarning(
                    "Trust score recompute rate-limited for user {UserId}: {Count}/{Max} events, {Min}m remaining",
                    userId, count, MaxEventsPerHour, remainingMinutes);
                return true;
            }

            // Increment and set expiry on first write
            await db.StringIncrementAsync(key);
            if (count == 0)
            {
                await db.KeyExpireAsync(key, RateLimitWindow);
            }

            return false;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Rate limit check failed for user {UserId} — allowing action (fail-open)", userId);
            return false;
        }
    }

    public async Task RecordDisputeResolvedAsync(Guid userId, Guid disputeId, DisputeSeverity severity, FaultParty faultParty)
    {
        try
        {
            // Anti-gaming: rate-limit recompute-triggering actions per user (§9)
            if (await IsRateLimitedAsync(userId))
            {
                _logger.LogInformation("Blocked dispute-resolved event for rate-limited user {UserId}", userId);
                return;
            }

            using var scope = _scopeFactory.CreateScope();
            var identityDbContext = scope.ServiceProvider
                .GetRequiredService<PayGuard.Identity.Infrastructure.IdentityDbContext>();
            var userManager = scope.ServiceProvider
                .GetRequiredService<UserManager<ApplicationUser>>();

            var config = await GetActiveConfigAsync(identityDbContext);
            if (config is null) return;

            var isAgainstUser = faultParty == FaultParty.SellerFault || faultParty == FaultParty.BuyerRemorse;
            var eventType = isAgainstUser
                ? TrustScoreEventType.DisputeResolvedAgainstUser
                : TrustScoreEventType.DisputeResolvedIndeterminate;

            // Record ledger entry
            var penaltyEstimate = isAgainstUser ? -20 : -5; // Approximate — full compute handles exact
            var ledgerEntry = new TrustScoreEventLedger
            {
                UserId = userId,
                EventType = eventType,
                RawScoreDelta = penaltyEstimate,
                AppliedScoreDelta = penaltyEstimate,
                RunningStandingScoreAfter = 0, // Will be set by full recompute
                RunningDisplayedTierAfter = StandingTier.Good,
                DisputeSeverity = severity,
                RelatedDisputeId = disputeId,
                ScoringConfigVersionId = config.Id,
                ReasonText = faultParty switch
                {
                    FaultParty.SellerFault => $"Dispute resolved against seller (severity: {severity})",
                    FaultParty.BuyerRemorse => $"Dispute resolved against buyer (severity: {severity})",
                    _ => $"Dispute resolved — indeterminate fault (severity: {severity})"
                },
                CreatedAt = DateTime.UtcNow
            };
            identityDbContext.TrustScoreEventLedgers.Add(ledgerEntry);
            await identityDbContext.SaveChangesAsync();

            // Trigger full recompute
            await RecomputeForUserAsync(userId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to record dispute-resolved trust score event for user {UserId}", userId);
        }
    }

    /// <summary>
    /// Records an appeal-granted event and triggers full score recompute.
    /// Called when an admin grants a score appeal — the compensating ledger entry
    /// has already been created; this method just triggers the recompute pipeline
    /// so the user's snapshot, tiers, and trends are recalculated.
    /// </summary>
    public async Task RecordAppealGrantedAsync(Guid userId)
    {
        try
        {
            // Anti-gaming: rate-limit recompute-triggering actions per user (§9)
            if (await IsRateLimitedAsync(userId))
            {
                _logger.LogInformation("Blocked appeal-granted event for rate-limited user {UserId}", userId);
                return;
            }

            await RecomputeForUserAsync(userId);
            _logger.LogInformation("Trust score recomputed for user {UserId} after appeal granted", userId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to recompute trust score for user {UserId} after appeal", userId);
        }
    }

    /// <summary>
    /// Records a transaction-completed event in the trust score ledger and triggers recompute.
    /// Called when a transaction is released/completed.
    /// </summary>
    public async Task RecordTransactionCompletedAsync(Guid buyerId, Guid sellerId, Guid transactionId)
    {
        await RecordCompletedForUserAsync(buyerId, transactionId);
        await RecordCompletedForUserAsync(sellerId, transactionId);
    }

    private async Task RecordCompletedForUserAsync(Guid userId, Guid transactionId)
    {
        try
        {
            // Anti-gaming: rate-limit recompute-triggering actions per user (§9)
            if (await IsRateLimitedAsync(userId))
            {
                _logger.LogInformation("Blocked transaction-completed event for rate-limited user {UserId}", userId);
                return;
            }

            using var scope = _scopeFactory.CreateScope();
            var identityDbContext = scope.ServiceProvider
                .GetRequiredService<PayGuard.Identity.Infrastructure.IdentityDbContext>();
            var userManager = scope.ServiceProvider
                .GetRequiredService<UserManager<ApplicationUser>>();

            var config = await GetActiveConfigAsync(identityDbContext);
            if (config is null) return;

            // Record ledger entry
            var ledgerEntry = new TrustScoreEventLedger
            {
                UserId = userId,
                EventType = TrustScoreEventType.TransactionCompleted,
                RawScoreDelta = 0,
                AppliedScoreDelta = 0,
                RunningStandingScoreAfter = 0,
                RunningDisplayedTierAfter = StandingTier.Good,
                RelatedTransactionId = transactionId,
                ScoringConfigVersionId = config.Id,
                ReasonText = "Transaction completed successfully",
                CreatedAt = DateTime.UtcNow
            };
            identityDbContext.TrustScoreEventLedgers.Add(ledgerEntry);
            await identityDbContext.SaveChangesAsync();

            // Trigger full recompute
            await RecomputeForUserAsync(userId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to record transaction-completed trust score event for user {UserId}", userId);
        }
    }

    /// <summary>
    /// Full recompute for a single user — uses the static TrustScoreEngine directly.
    /// </summary>
    private async Task RecomputeForUserAsync(Guid userId)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var identityDbContext = scope.ServiceProvider
                .GetRequiredService<PayGuard.Identity.Infrastructure.IdentityDbContext>();

            var user = await userManager.FindByIdAsync(userId.ToString());
            if (user is null) return;

            var config = await GetActiveConfigAsync(identityDbContext);
            if (config is null)
            {
                config = GetDefaultConfig();
            }

            // Gather inputs
            var totalTransactions = await GetCompletedTransactionCountAsync(user.Id);
            var experienceLevel = TrustScoreEngine.ComputeExperienceLevel(totalTransactions);

            var previousSnapshot = await identityDbContext.TrustScoreSnapshots
                .FirstOrDefaultAsync(s => s.UserId == user.Id);

            var kycVerified = user.KYCStatus == KYCStatus.Verified;

            // Dispute counts
            var againstDisputes = 0;
            var maxSeverity = DisputeSeverity.MinorQualityComplaint;
            try
            {
                using var disputeScope = _scopeFactory.CreateScope();
                var disputeDbContext = disputeScope.ServiceProvider
                    .GetRequiredService<PayGuard.Dispute.Infrastructure.DisputeDbContext>();

                var faultLinks = await disputeDbContext.DisputeFaultLinks
                    .Where(f => f.UserId == user.Id && f.FaultParty == FaultParty.SellerFault)
                    .ToListAsync();

                againstDisputes = faultLinks.Count;
                if (faultLinks.Count > 0)
                    maxSeverity = faultLinks.Max(f => f.Severity);
            }
            catch { }

            var standingInput = new ComputeStandingScoreInput(
                TotalCompletedTransactions: totalTransactions,
                RollingWindowTransactions: Math.Min(totalTransactions, 30),
                RollingWindowCompletions: Math.Min(totalTransactions, 30),
                RollingWindowOnTimeDeliveries: Math.Min(totalTransactions, 25),
                AverageTransactionValue: 0,
                CurrentTransactionValue: 0,
                DisputeCountsAgainstUser: againstDisputes,
                MaxSeverityInWindow: maxSeverity,
                KycVerified: kycVerified);

            var standingResult = TrustScoreEngine.ComputeStandingScore(standingInput, config);

            var previousTier = previousSnapshot?.StandingTier ?? StandingTier.Good;
            var newTier = TrustScoreEngine.ComputeStandingTier(standingResult.RawScore, previousTier, config);

            var previousDisplayedTier = previousSnapshot?.DisplayedStandingTier ?? StandingTier.Good;
            var displayedTier = TrustScoreEngine.ApplyTierDropCap(
                previousDisplayedTier, newTier, maxSeverity, config);

            var trend = TrustScoreEngine.ComputeTrend(
                standingResult.RawScore, previousSnapshot?.StandingScore);

            var accountAgeDays = (int)(DateTime.UtcNow - user.CreatedAt).TotalDays;

            // Record ledger event if score changed
            var scoreChanged = previousSnapshot is null ||
                previousSnapshot.StandingScore != standingResult.RawScore ||
                previousSnapshot.DisplayedStandingTier != displayedTier;

            if (scoreChanged)
            {
                var delta = standingResult.RawScore - (previousSnapshot?.StandingScore ?? 0);
                var tierChangedMsg = previousSnapshot is not null && previousSnapshot.DisplayedStandingTier != displayedTier
                    ? $". Tier changed from {previousSnapshot.DisplayedStandingTier} to {displayedTier}"
                    : "";

                var ledgerEntry = new TrustScoreEventLedger
                {
                    UserId = user.Id,
                    EventType = TrustScoreEventType.WindowRolloff,
                    RawScoreDelta = delta,
                    AppliedScoreDelta = delta,
                    RunningStandingScoreAfter = standingResult.RawScore,
                    RunningDisplayedTierAfter = displayedTier,
                    ScoringConfigVersionId = config.Id,
                    ReasonText = $"Score recalculated ({standingResult.RawScore}){tierChangedMsg}",
                    CreatedAt = DateTime.UtcNow
                };
                identityDbContext.TrustScoreEventLedgers.Add(ledgerEntry);
            }

            // Upsert snapshot
            if (previousSnapshot is not null)
            {
                previousSnapshot.StandingScore = standingResult.RawScore;
                previousSnapshot.StandingTier = newTier;
                previousSnapshot.DisplayedStandingTier = displayedTier;
                previousSnapshot.ExperienceLevel = experienceLevel;
                previousSnapshot.TotalCompletedTransactions = totalTransactions;
                previousSnapshot.AccountAgeDays = accountAgeDays;
                previousSnapshot.Trend = trend;
                previousSnapshot.LastComputedAt = DateTime.UtcNow;
                previousSnapshot.ScoringConfigVersionId = config.Id;
            }
            else
            {
                identityDbContext.TrustScoreSnapshots.Add(new TrustScoreSnapshot
                {
                    UserId = user.Id,
                    StandingScore = standingResult.RawScore,
                    StandingTier = newTier,
                    DisplayedStandingTier = displayedTier,
                    ExperienceLevel = experienceLevel,
                    TotalCompletedTransactions = totalTransactions,
                    AccountAgeDays = accountAgeDays,
                    Trend = trend,
                    LastComputedAt = DateTime.UtcNow,
                    ScoringConfigVersionId = config.Id
                });
            }

            await identityDbContext.SaveChangesAsync();

            user.TrustScore = Math.Clamp(standingResult.RawScore, 0, 100);
            user.BuyerTrustScore = Math.Clamp(standingResult.RawScore, 0, 40);
            await userManager.UpdateAsync(user);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to recompute trust score for user {UserId}", userId);
        }
    }

    private async Task<int> GetCompletedTransactionCountAsync(Guid userId)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var escrowDbContext = scope.ServiceProvider
                .GetRequiredService<PayGuard.Escrow.Infrastructure.EscrowDbContext>();

            return await escrowDbContext.Transactions
                .CountAsync(t => (t.BuyerId == userId || t.SellerId == userId)
                    && t.Status == TransactionStatus.Released);
        }
        catch { return 0; }
    }

    private static async Task<ScoringConfigVersion?> GetActiveConfigAsync(
        PayGuard.Identity.Infrastructure.IdentityDbContext identityDbContext)
    {
        return await identityDbContext.ScoringConfigVersions
            .Where(c => c.ApprovedBy != null) // Two-person approval gate (§8)
            .Where(c => c.EffectiveTo == null || c.EffectiveTo > DateTime.UtcNow)
            .OrderByDescending(c => c.EffectiveFrom)
            .FirstOrDefaultAsync();
    }

    private static ScoringConfigVersion GetDefaultConfig()
    {
        return new ScoringConfigVersion
        {
            Id = Guid.Empty,
            VersionLabel = "default-initial",
            DefaultNewUserScore = 50,
            RollingWindowTransactionCount = 30, RollingWindowDays = 90,
            VolumeModifierMax = 0.5m,
            DisputeMaxPenalty = 60, DisputeCurveK = 0.5m,
            SeverityMinorQualityComplaint = 0.5m, SeverityItemNotAsDescribed = 1.0m,
            SeverityNonDeliveryConfirmed = 1.75m, SeverityConfirmedFraud = 3.0m,
            ExperienceDampeningFloor = 0.7m, ExperienceDampeningDecayRate = 0.15m,
            KycBoostValue = 10,
            TierPoorMax = 29, TierFairMax = 54, TierGoodMax = 74, TierStrongMax = 89,
            HysteresisBand = 2, MaxTierDropPerSingleEvent = 1,
            ExperienceNewMax = 4, ExperienceDevelopingMax = 49, ExperienceExperiencedMax = 499,
            EffectiveFrom = new DateTime(2026, 1, 1),
            CreatedBy = Guid.Empty
        };
    }
}
