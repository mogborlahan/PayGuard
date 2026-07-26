using System.Text.Json;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace PayGuard.KYC.Infrastructure;

/// <summary>
/// Redis-backed implementation of the pending verification queue.
/// Stores queued verifications when vendors are unavailable (fail-closed),
/// and tracks rate limits per user.
/// </summary>
public class RedisVerificationQueue : IVerificationQueue
{
    private readonly IDatabase _db;
    private readonly ILogger<RedisVerificationQueue> _logger;
    private static readonly string QueueKey = "verify:queue";
    private static readonly string RateLimitPrefix = "verify:ratelimit:";

    public RedisVerificationQueue(IConnectionMultiplexer redis, ILogger<RedisVerificationQueue> logger)
    {
        _db = redis.GetDatabase();
        _logger = logger;
    }

    public async Task EnqueueAsync(PendingVerification verification, CancellationToken ct = default)
    {
        try
        {
            var serialized = JsonSerializer.Serialize(verification);
            await _db.ListRightPushAsync(QueueKey, serialized);
            _logger.LogInformation(
                "Verification queued for user {UserId} at {Time}",
                verification.UserId, verification.QueuedAt);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to queue verification for user {UserId}", verification.UserId);
        }
    }

    public async Task<bool> CanAttemptAsync(Guid userId, int maxAttempts, TimeSpan window, CancellationToken ct = default)
    {
        var key = $"{RateLimitPrefix}{userId:N}";
        var count = (int)await _db.StringGetAsync(key);
        return count < maxAttempts;
    }

    public async Task RecordAttemptAsync(Guid userId, TimeSpan window, CancellationToken ct = default)
    {
        var key = $"{RateLimitPrefix}{userId:N}";
        var newValue = await _db.StringIncrementAsync(key);
        // Set TTL on first increment so the counter auto-cleans after the window
        if (newValue <= 1)
        {
            await _db.KeyExpireAsync(key, window);
        }
    }
}
