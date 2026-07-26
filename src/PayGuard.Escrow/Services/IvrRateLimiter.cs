using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;

namespace PayGuard.Escrow.Services;

/// <summary>
/// System-wide rate limiter for IVR calls.
/// Prevents distributed brute-force attacks by tracking call volume and mismatch rates
/// across the entire platform, independent of any single transaction.
/// 
/// If the mismatch rate across the system spikes abnormally (>X mismatches/hour),
/// the limiter auto-throttles new call attempts.
/// </summary>
public class IvrRateLimiter
{
    private readonly EscrowRepository _repository;
    private readonly ILogger<IvrRateLimiter> _logger;

    // Rate limit thresholds are defined in IvrRateLimitCounter.IsMismatchRateExcessive()

    public IvrRateLimiter(
        EscrowRepository repository,
        ILogger<IvrRateLimiter> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    /// <summary>
    /// Checks if a new IVR call is allowed based on current rate limits.
    /// Returns (allowed: bool, reason: string?).
    /// </summary>
    public async Task<(bool Allowed, string? Reason)> CanPlaceCallAsync()
    {
        var now = DateTime.UtcNow;

        // Check per-minute rate
        var minuteWindow = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, DateTimeKind.Utc);
        var minuteCounter = await _repository.GetRateLimitCounterAsync(minuteWindow, IvrRateLimitWindow.PerMinute);

        if (minuteCounter is not null && minuteCounter.IsMismatchRateExcessive())
        {
            _logger.LogWarning(
                "IVR rate limit PER-MINUTE exceeded: {MismatchCount} mismatches in minute {Window}",
                minuteCounter.MismatchCount, minuteWindow);
            return (false, "System is currently at capacity. Please try again in a few minutes.");
        }

        // Check per-hour rate
        var hourWindow = new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Utc);
        var hourCounter = await _repository.GetRateLimitCounterAsync(hourWindow, IvrRateLimitWindow.PerHour);

        if (hourCounter is not null && hourCounter.IsMismatchRateExcessive())
        {
            _logger.LogWarning(
                "IVR rate limit PER-HOUR exceeded: {MismatchCount}/{CallCount} mismatches ({Rate:P1}) in hour {Window}",
                hourCounter.MismatchCount, hourCounter.CallCount,
                hourCounter.CallCount > 0 ? (decimal)hourCounter.MismatchCount / hourCounter.CallCount : 0m,
                hourWindow);
            return (false, "Unusual activity detected. IVR calls are temporarily paused. Please contact support.");
        }

        return (true, null);
    }

    /// <summary>
    /// Records a new IVR call in the rate limit counters.
    /// </summary>
    public async Task RecordCallAsync()
    {
        var now = DateTime.UtcNow;
        await IncrementCounterAsync(now, IvrRateLimitWindow.PerMinute, c => c.IncrementCall());
        await IncrementCounterAsync(now, IvrRateLimitWindow.PerHour, c => c.IncrementCall());
    }

    /// <summary>
    /// Records a DTMF mismatch in the rate limit counters.
    /// </summary>
    public async Task RecordMismatchAsync()
    {
        var now = DateTime.UtcNow;
        await IncrementCounterAsync(now, IvrRateLimitWindow.PerMinute, c => c.IncrementCall());
        await IncrementCounterAsync(now, IvrRateLimitWindow.PerMinute, c => c.IncrementMismatch());
        await IncrementCounterAsync(now, IvrRateLimitWindow.PerHour, c => c.IncrementCall());
        await IncrementCounterAsync(now, IvrRateLimitWindow.PerHour, c => c.IncrementMismatch());
    }

    private async Task IncrementCounterAsync(DateTime now, IvrRateLimitWindow windowType, Action<IvrRateLimitCounter> update)
    {
        DateTime windowStart = windowType switch
        {
            IvrRateLimitWindow.PerMinute => new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, DateTimeKind.Utc),
            IvrRateLimitWindow.PerHour => new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Utc),
            _ => now
        };

        var counter = await _repository.GetRateLimitCounterAsync(windowStart, windowType);
        if (counter is null)
        {
            counter = new IvrRateLimitCounter(windowStart, windowType);
            await _repository.AddRateLimitCounterAsync(counter);
        }

        update(counter);
        await _repository.UpdateRateLimitCounterAsync(counter);
    }
}
