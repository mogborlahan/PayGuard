using System.Diagnostics;
using PayGuard.Shared.Abstractions;
using StackExchange.Redis;

namespace PayGuard.Web.Infrastructure;

/// <summary>
/// Redis-based distributed lock service using StackExchange.Redis's built-in LockTake/LockRelease.
/// Lock keys are prefixed with "lock:" for namespacing and Redis key scanning.
/// </summary>
public sealed class RedisDistributedLockService : IDistributedLockService
{
    private const string LockKeyPrefix = "lock:";
    private const int RetryDelayMs = 50;
    private const int MaxRetries = 3;

    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<RedisDistributedLockService> _logger;

    public RedisDistributedLockService(IConnectionMultiplexer redis, ILogger<RedisDistributedLockService> logger)
    {
        _redis = redis;
        _logger = logger;
    }

    public async Task<ILockHandle> AcquireLockAsync(string resource, TimeSpan expiry, CancellationToken cancellationToken = default)
    {
        var db = _redis.GetDatabase();
        var key = $"{LockKeyPrefix}{resource}";
        var token = Guid.NewGuid().ToString("N");

        // Try up to MaxRetries times with a small delay to handle contention
        for (var attempt = 0; attempt < MaxRetries; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var acquired = await db.LockTakeAsync(key, token, expiry);
            if (acquired)
            {
                _logger.LogDebug("Acquired distributed lock for {Resource} (key: {Key})", resource, key);
                return new RedisLockHandle(db, key, token, acquired: true, _logger);
            }

            if (attempt < MaxRetries - 1)
            {
                _logger.LogTrace("Failed to acquire lock for {Resource} (attempt {Attempt}/{MaxRetries}), retrying...", resource, attempt + 1, MaxRetries);
                await Task.Delay(RetryDelayMs, cancellationToken);
            }
        }

        _logger.LogWarning("Failed to acquire distributed lock for {Resource} after {MaxRetries} attempts", resource, MaxRetries);
        return new RedisLockHandle(db, key, null, acquired: false, _logger);
    }
}

internal sealed class RedisLockHandle : ILockHandle
{
    private readonly IDatabase _redis;
    private readonly string _key;
    private readonly string? _token;
    private readonly ILogger _logger;
    private bool _disposed;

    public bool Acquired { get; }

    internal RedisLockHandle(IDatabase redis, string key, string? token, bool acquired, ILogger logger)
    {
        _redis = redis;
        _key = key;
        _token = token;
        _logger = logger;
        Acquired = acquired;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;

        _disposed = true;

        if (Acquired)
        {
            await _redis.LockReleaseAsync(_key, _token);
            _logger.LogDebug("Released distributed lock for key: {Key}", _key);
        }
    }
}
