using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;
using StackExchange.Redis;

namespace PayGuard.Web.Infrastructure;

/// <summary>
/// Redis-backed JWT blacklist service. Blacklisted tokens are stored with a TTL
/// matching the token's remaining lifetime, so they auto-clean without manual eviction.
///
/// Key patterns:
/// - <c>blacklist:jwt:{jti}</c> → value is the blacklist timestamp.
/// - <c>blacklist:user:{userId}</c> → value is the blacklist timestamp (7-day TTL).
/// - <c>refresh:{refreshToken}</c> → userId (7-day TTL).
/// - <c>user_tokens:{userId}</c> → set of refresh tokens.
/// </summary>
public sealed class RedisTokenBlacklistService : ITokenBlacklistService
{
    private const string JwtBlacklistPrefix = "blacklist:jwt:";
    private const string UserBlacklistPrefix = "blacklist:user:";
    private const string RefreshTokenPrefix = "refresh:";
    private const string UserTokensPrefix = "user_tokens:";
    private static readonly TimeSpan UserBlacklistTtl = TimeSpan.FromDays(7);

    private readonly IDatabase _redis;
    private readonly ILogger<RedisTokenBlacklistService> _logger;

    public RedisTokenBlacklistService(IConnectionMultiplexer redis, ILogger<RedisTokenBlacklistService> logger)
    {
        _redis = redis.GetDatabase();
        _logger = logger;
    }

    public async Task BlacklistJwtAsync(string jti, TimeSpan ttl)
    {
        var key = $"{JwtBlacklistPrefix}{jti}";
        await _redis.StringSetAsync(key, DateTime.UtcNow.Ticks.ToString(), ttl);
        _logger.LogInformation("Blacklisted JWT {Jti} for {TtlSeconds}s", jti, ttl.TotalSeconds);
    }

    public async Task<bool> IsJwtBlacklistedAsync(string jti)
    {
        var key = $"{JwtBlacklistPrefix}{jti}";
        var exists = await _redis.KeyExistsAsync(key);
        return exists;
    }

    public async Task RevokeAllUserTokensAsync(Guid userId)
    {
        var userTokenSetKey = $"{UserTokensPrefix}{userId}";
        var refreshTokens = await _redis.SetMembersAsync(userTokenSetKey);

        // Delete all refresh tokens in a batch
        if (refreshTokens.Length > 0)
        {
            var batch = _redis.CreateBatch();
            var tasks = new List<Task>(refreshTokens.Length + 1);

            foreach (var token in refreshTokens)
            {
                tasks.Add(batch.KeyDeleteAsync($"{RefreshTokenPrefix}{token}"));
            }

            tasks.Add(batch.KeyDeleteAsync(userTokenSetKey));
            batch.Execute();
            await Task.WhenAll(tasks);
        }

        // Store a user-level blacklist entry so existing JWTs are rejected
        var userBlacklistKey = $"{UserBlacklistPrefix}{userId}";
        await _redis.StringSetAsync(userBlacklistKey, DateTime.UtcNow.Ticks.ToString(), UserBlacklistTtl);

        _logger.LogInformation("Revoked all tokens for user {UserId}: {TokenCount} refresh tokens deleted, user blacklisted for {TtlDays}d",
            userId, refreshTokens.Length, UserBlacklistTtl.TotalDays);
    }

    public async Task<bool> IsUserBlacklistedAsync(Guid userId)
    {
        var key = $"{UserBlacklistPrefix}{userId}";
        return await _redis.KeyExistsAsync(key);
    }

    public async Task ClearUserBlacklistAsync(Guid userId)
    {
        var key = $"{UserBlacklistPrefix}{userId}";
        await _redis.KeyDeleteAsync(key);
        _logger.LogInformation("Cleared user-level blacklist for user {UserId}", userId);
    }
}
