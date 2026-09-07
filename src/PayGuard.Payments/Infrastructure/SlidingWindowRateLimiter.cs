using System.Diagnostics;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace PayGuard.Payments.Infrastructure;

/// <summary>
/// Redis-backed sliding window rate limiter (§2). Provides a standalone,
/// testable rate limiting service independent of ASP.NET Core middleware.
/// Uses sorted sets with timestamp scores for sliding window counting.
/// </summary>
public sealed class SlidingWindowRateLimiter
{
    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<SlidingWindowRateLimiter> _logger;

    public SlidingWindowRateLimiter(IConnectionMultiplexer redis, ILogger<SlidingWindowRateLimiter> logger)
    {
        _redis = redis;
        _logger = logger;
    }

    /// <summary>
    /// Checks whether the given key is within the rate limit for the specified window.
    /// Uses Redis sorted sets (ZREMRANGEBYSCORE + ZADD + ZCARD) for a sliding window.
    /// </summary>
    public async Task<bool> IsAllowedAsync(string key, int limit, TimeSpan window)
    {
        if (limit <= 0) return false;

        var db = _redis.GetDatabase();
        var now = Stopwatch.GetTimestamp();
        var windowStart = now - (long)(window.TotalSeconds * Stopwatch.Frequency);

        var script = @"
            local key = KEYS[1]
            local window_start = tonumber(ARGV[1])
            local now = tonumber(ARGV[2])
            local limit = tonumber(ARGV[3])
            local ttl = tonumber(ARGV[4])
            redis.call('ZREMRANGEBYSCORE', key, 0, window_start)
            local count = redis.call('ZCARD', key)
            if count < limit then
                redis.call('ZADD', key, now, now .. '-' .. math.random(1000000))
                redis.call('PEXPIRE', key, ttl)
                return 1
            end
            return 0";

        var ttlMs = (int)window.TotalMilliseconds + 1000;
        var result = await db.ScriptEvaluateAsync(
            script,
            new RedisKey[] { new($"ratelimit:{key}") },
            new RedisValue[] { windowStart, now, limit, ttlMs });

        var allowed = (int)result == 1;
        if (!allowed)
            _logger.LogDebug("Rate limit hit for key {Key} (limit={Limit}, window={Window})", key, limit, window);
        return allowed;
    }

    /// <summary>
    /// Returns the current count of requests within the window for diagnostics.
    /// </summary>
    public async Task<int> GetCurrentCountAsync(string key, TimeSpan window)
    {
        var db = _redis.GetDatabase();
        var now = Stopwatch.GetTimestamp();
        var windowStart = now - (long)(window.TotalSeconds * Stopwatch.Frequency);

        var count = await db.ScriptEvaluateAsync(
            $"local k = KEYS[1] redis.call('ZREMRANGEBYSCORE', k, 0, ARGV[1]) return redis.call('ZCARD', k)",
            new RedisKey[] { new($"ratelimit:{key}") },
            new RedisValue[] { windowStart });

        return (int)count;
    }
}
