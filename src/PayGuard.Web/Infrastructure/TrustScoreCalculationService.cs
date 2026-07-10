using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.Web.Infrastructure;

/// <summary>
/// Background service that periodically recalculates trust scores for all users.
/// Runs every hour. The trust score (0-100) is computed from:
/// - KYC status (Verified = +30, Rejected = -20)
/// - Completed transactions (Released/Refunded/Cancelled) × 5, capped at +30
/// - Account age in months × 2, capped at +20
/// - Disputes opened by the user × -15, capped at -30
/// - Base score: 20
/// </summary>
public class TrustScoreCalculationService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TrustScoreCalculationService> _logger;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);

    // Test hook: completes after the first calculation cycle finishes.
    // Tests await this instead of polling (which causes EF Core InMemory concurrency errors).
    private TaskCompletionSource _initialCalculationTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Returns a task that completes when the first calculation cycle finishes.</summary>
    public async Task WaitForInitialCalculationAsync(int timeoutMs = 10_000)
    {
        var timeout = Task.Delay(timeoutMs);
        var completed = await Task.WhenAny(_initialCalculationTcs.Task, timeout);
        if (completed == timeout)
            throw new TimeoutException("Trust score calculation did not complete within the timeout.");
    }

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
            "Trust score calculation service started (interval: {Hours}h)", CheckInterval.Hours);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CalculateTrustScoresAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error occurred while calculating trust scores");
            }

            // Signal tests that the first calculation cycle completed.
            // Must be OUTSIDE the try block so it fires even if CalculateTrustScoresAsync throws.
            _initialCalculationTcs.TrySetResult();

            await Task.Delay(CheckInterval, stoppingToken);
        }
    }

    private async Task CalculateTrustScoresAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var escrowRepository = scope.ServiceProvider.GetRequiredService<EscrowRepository>();
        var disputeRepository = scope.ServiceProvider.GetRequiredService<DisputeRepository>();

        var users = await userManager.Users.ToListAsync(cancellationToken);
        if (users.Count == 0)
            return;

        _logger.LogInformation("Calculating trust scores for {Count} users", users.Count);
        var updatedCount = 0;

        foreach (var user in users)
        {
            try
            {
                var newScore = await CalculateScoreAsync(
                    user, escrowRepository, disputeRepository, cancellationToken);

                // Only persist when the score changes by at least 1 point
                if (Math.Abs(user.TrustScore - newScore) >= 1m)
                {
                    user.TrustScore = newScore;
                    var result = await userManager.UpdateAsync(user);
                    if (result.Succeeded)
                        updatedCount++;
                    else
                        _logger.LogWarning(
                            "Failed to update trust score for user {UserId}: {Errors}",
                            user.Id, string.Join("; ", result.Errors.Select(e => e.Description)));
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to calculate trust score for user {UserId}", user.Id);
            }
        }

        _logger.LogInformation(
            "Trust score calculation complete: {UpdatedCount}/{TotalCount} scores updated",
            updatedCount, users.Count);
    }

    /// <summary>
    /// Computes a comprehensive trust score for a user based on multiple weighted factors.
    /// Score is clamped to the [0, 100] range.
    /// </summary>
    private static async Task<decimal> CalculateScoreAsync(
        ApplicationUser user,
        EscrowRepository escrowRepository,
        DisputeRepository disputeRepository,
        CancellationToken cancellationToken)
    {
        // 1. Base score (all users start at 20)
        var score = 20m;

        // 2. KYC status bonus/penalty
        score += user.KYCStatus switch
        {
            KYCStatus.Verified => 30m,
            KYCStatus.Rejected => -20m,
            _ => 0m
        };

        // 3. Completed transactions: +5 per Released/Refunded/Cancelled transaction (cap +30)
        var userTransactions = await escrowRepository.GetByUserAsync(user.Id);
        var completedCount = userTransactions.Count(t =>
            t.Status is TransactionStatus.Released or TransactionStatus.Refunded or TransactionStatus.Cancelled);
        score += Math.Min(completedCount * 5m, 30m);

        // 4. Account age: +2 per month since creation (cap +20)
        var ageInMonths = (int)(DateTime.UtcNow - user.CreatedAt).TotalDays / 30;
        score += Math.Min(ageInMonths * 2m, 20m);

        // 5. Dispute penalty: -15 per dispute opened by user (cap -30)
        var userDisputes = await disputeRepository.GetByUserAsync(user.Id);
        var disputePenalty = Math.Min(userDisputes.Count * 15m, 30m);
        score -= disputePenalty;

        // Clamp to [0, 100]
        return Math.Clamp(score, 0m, 100m);
    }
}
