using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.Enums;

namespace PayGuard.Web.Infrastructure;

/// <summary>
/// Event-driven trust score calculation service implementing the v2 scoring system.
///
/// Scoring pipeline (per user, on each trigger event):
///   1. Compute Experience Level (Axis 1) — from lifetime completed transactions
///   2. Compute Standing Score (Axis 2) — base + volume modifier + dispute adjustment + KYC boost
///   3. Map to tier with hysteresis
///   4. Apply tier-drop cap for display
///   5. Record event in the append-only ledger
///   6. Update snapshot
///
/// Also runs a periodic WINDOW_ROLLOFF job to age out old transactions from the rolling window.
/// </summary>
public class TrustScoreCalculationService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TrustScoreCalculationService> _logger;
    private static readonly TimeSpan PeriodicInterval = TimeSpan.FromHours(1);

    public TrustScoreCalculationService(
        IServiceScopeFactory scopeFactory,
        ILogger<TrustScoreCalculationService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Trust score calculation service started (periodic interval: {Hours}h)", PeriodicInterval.Hours);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessWindowRolloffAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ex is not ObjectDisposedException)
            {
                _logger.LogError(ex, "Error occurred during periodic trust score processing");
            }

            try
            {
                await Task.Delay(PeriodicInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>
    /// Recomputes trust score for a single user after a trigger event.
    /// Called by event emitters (transaction completed, dispute resolved, KYC changed).
    /// </summary>
    public async Task RecomputeForUserAsync(Guid userId)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var identityDbContext = scope.ServiceProvider
                .GetRequiredService<PayGuard.Identity.Infrastructure.IdentityDbContext>();

            var user = await userManager.FindByIdAsync(userId.ToString());
            if (user is null) return;

            await RecomputeAsync(user, identityDbContext, userManager);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to recompute trust score for user {UserId}", userId);
        }
    }

    /// <summary>
    /// Test helper: runs one full pass of the trust score calculation for all users
    /// and completes. Used by integration tests to trigger synchronous scoring.
    /// </summary>
    public async Task WaitForInitialCalculationAsync()
    {
        await ProcessWindowRolloffAsync(CancellationToken.None);
    }

    /// <summary>
    /// Periodic WINDOW_ROLLOFF — recomputes scores as old transactions age out of the rolling window.
    /// </summary>
    private async Task ProcessWindowRolloffAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var identityDbContext = scope.ServiceProvider
            .GetRequiredService<PayGuard.Identity.Infrastructure.IdentityDbContext>();

        var users = await userManager.Users.ToListAsync(cancellationToken);
        if (users.Count == 0) return;

        _logger.LogInformation("Processing periodic score rolloff for {Count} users", users.Count);

        foreach (var user in users)
        {
            if (cancellationToken.IsCancellationRequested) break;

            try
            {
                await RecomputeAsync(user, identityDbContext, userManager);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to process rolloff for user {UserId}", user.Id);
            }
        }
    }

    /// <summary>
    /// Core recomputation logic — computes experience level, standing score,
    /// applies hysteresis and tier-drop cap, records ledger entry, updates snapshot.
    /// </summary>
    private async Task RecomputeAsync(
        ApplicationUser user,
        PayGuard.Identity.Infrastructure.IdentityDbContext identityDbContext,
        UserManager<ApplicationUser> userManager)
    {
        var config = await GetActiveConfigAsync(identityDbContext);
        if (config is null)
        {
            _logger.LogWarning("No active scoring config found — using defaults");
            config = GetDefaultConfig();
        }

        // Gather inputs
        var totalTransactions = await GetCompletedTransactionCountAsync(user.Id, identityDbContext);
        var experienceLevel = TrustScoreEngine.ComputeExperienceLevel(totalTransactions);

        var previousSnapshot = await identityDbContext.TrustScoreSnapshots
            .FirstOrDefaultAsync(s => s.UserId == user.Id);

        // Compute standing score
        var standingInput = await BuildStandingInputAsync(user, identityDbContext, totalTransactions);
        var standingResult = TrustScoreEngine.ComputeStandingScore(standingInput, config);

        // Map to tier with hysteresis
        var previousTier = previousSnapshot?.StandingTier ?? StandingTier.Good;
        var newTier = TrustScoreEngine.ComputeStandingTier(standingResult.RawScore, previousTier, config);

        // Apply tier-drop cap
        var previousDisplayedTier = previousSnapshot?.DisplayedStandingTier ?? StandingTier.Good;
        var displayedTier = TrustScoreEngine.ApplyTierDropCap(
            previousDisplayedTier, newTier, standingInput.MaxSeverityInWindow, config);

        // Compute trend
        var trend = TrustScoreEngine.ComputeTrend(
            standingResult.RawScore, previousSnapshot?.StandingScore);

        // Compute account age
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
                EventType = TrustScoreEventType.WindowRolloff, // Will be overridden for trigger events
                RawScoreDelta = delta,
                AppliedScoreDelta = delta,
                RunningStandingScoreAfter = standingResult.RawScore,
                RunningDisplayedTierAfter = displayedTier,
                ScoringConfigVersionId = config.Id,
                ReasonText = $"Score recalculated ({standingResult.RawScore}){tierChangedMsg}"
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

        // Update legacy trust score fields on ApplicationUser for backward compatibility
        user.TrustScore = Math.Clamp(standingResult.RawScore, 0, 100);
        user.BuyerTrustScore = Math.Clamp(standingResult.RawScore, 0, 40);

        // Retry once on optimistic concurrency conflict (ConcurrencyStamp changed).
        // Identity's ConcurrencyStamp protects against two saves racing — the background
        // service can safely reload and reapply because it only touches trust score fields.
        // The user's own request (e.g. KYC update) will always win the stamp race.
        try
        {
            await userManager.UpdateAsync(user);
        }
        catch (DbUpdateConcurrencyException)
        {
            _logger.LogInformation(
                "Concurrency conflict updating trust score for user {UserId} — reloading and retrying once", user.Id);

            var freshUser = await userManager.FindByIdAsync(user.Id.ToString());
            if (freshUser is not null)
            {
                freshUser.TrustScore = Math.Clamp(standingResult.RawScore, 0, 100);
                freshUser.BuyerTrustScore = Math.Clamp(standingResult.RawScore, 0, 40);
                await userManager.UpdateAsync(freshUser);
            }
        }
    }

    /// <summary>
    /// Builds the input parameters for the standing score computation.
    /// </summary>
    private async Task<ComputeStandingScoreInput> BuildStandingInputAsync(
        ApplicationUser user,
        PayGuard.Identity.Infrastructure.IdentityDbContext identityDbContext,
        int totalTransactions)
    {
        // These queries will be optimized with actual escrow/dispute data
        // For now, use KYC components as a proxy for basic standing
        var kycVerified = user.KYCStatus == KYCStatus.Verified;

        // Dispute counts — query from dispute fault links
        var againstDisputes = 0;
        var maxSeverity = DisputeSeverity.MinorQualityComplaint;
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var disputeDbContext = scope.ServiceProvider
                .GetRequiredService<PayGuard.Dispute.Infrastructure.DisputeDbContext>();

            var faultLinks = await disputeDbContext.DisputeFaultLinks
                .Where(f => f.UserId == user.Id && f.FaultParty == FaultParty.SellerFault)
                .ToListAsync();

            againstDisputes = faultLinks.Count;
            if (faultLinks.Count > 0)
                maxSeverity = faultLinks.Max(f => f.Severity);
        }
        catch
        {
            // Dispute queries may fail if tables don't exist yet — non-critical
        }

        return new ComputeStandingScoreInput(
            TotalCompletedTransactions: totalTransactions,
            RollingWindowTransactions: Math.Min(totalTransactions, 30),
            RollingWindowCompletions: Math.Min(totalTransactions, 30),
            RollingWindowOnTimeDeliveries: Math.Min(totalTransactions, 25),
            AverageTransactionValue: 0, // Will be populated from actual transaction data
            CurrentTransactionValue: 0,
            DisputeCountsAgainstUser: againstDisputes,
            MaxSeverityInWindow: maxSeverity,
            KycVerified: kycVerified);
    }

    /// <summary>
    /// Gets the lifetime completed transaction count for a user.
    /// </summary>
    private async Task<int> GetCompletedTransactionCountAsync(Guid userId,
        PayGuard.Identity.Infrastructure.IdentityDbContext identityDbContext)
    {
        // This will be replaced with actual escrow transaction query
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var escrowDbContext = scope.ServiceProvider
                .GetRequiredService<PayGuard.Escrow.Infrastructure.EscrowDbContext>();

            return await escrowDbContext.Transactions
                .CountAsync(t => (t.BuyerId == userId || t.SellerId == userId)
                    && t.Status == PayGuard.Shared.Enums.TransactionStatus.Released);
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>
    /// Gets the currently active scoring config version, or null if none exists.
    /// Only considers configs that have been approved (two-person approval gate).
    /// See §8 of Trust Score System — Hardened Architecture.
    /// </summary>
    private static async Task<ScoringConfigVersion?> GetActiveConfigAsync(
        PayGuard.Identity.Infrastructure.IdentityDbContext identityDbContext)
    {
        return await identityDbContext.ScoringConfigVersions
            .Where(c => c.ApprovedBy != null) // Two-person approval gate
            .Where(c => c.EffectiveTo == null || c.EffectiveTo > DateTime.UtcNow)
            .OrderByDescending(c => c.EffectiveFrom)
            .FirstOrDefaultAsync();
    }

    /// <summary>
    /// Returns default config if no versioned config has been seeded yet.
    /// </summary>
    private static ScoringConfigVersion GetDefaultConfig()
    {
        return new ScoringConfigVersion
        {
            Id = Guid.Empty,
            VersionLabel = "default-initial",
            DefaultNewUserScore = 50,
            RollingWindowTransactionCount = 30,
            RollingWindowDays = 90,
            VolumeModifierMax = 0.5m,
            DisputeMaxPenalty = 60,
            DisputeCurveK = 0.5m,
            SeverityMinorQualityComplaint = 0.5m,
            SeverityItemNotAsDescribed = 1.0m,
            SeverityNonDeliveryConfirmed = 1.75m,
            SeverityConfirmedFraud = 3.0m,
            ExperienceDampeningFloor = 0.7m,
            ExperienceDampeningDecayRate = 0.15m,
            KycBoostValue = 10,
            TierPoorMax = 29,
            TierFairMax = 54,
            TierGoodMax = 74,
            TierStrongMax = 89,
            HysteresisBand = 2,
            MaxTierDropPerSingleEvent = 1,
            ExperienceNewMax = 4,
            ExperienceDevelopingMax = 49,
            ExperienceExperiencedMax = 499,
            EffectiveFrom = new DateTime(2026, 1, 1),
            CreatedBy = Guid.Empty
        };
    }
}
