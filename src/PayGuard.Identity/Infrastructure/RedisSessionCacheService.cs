using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace PayGuard.Identity.Infrastructure;

/// <summary>
/// Redis read-through cache for session validation.
///
/// Design:
/// - On session mutation (create, revoke, expire), write to DB first (authoritative),
///   then immediately cache/delete the Redis key in the same request.
/// - On every authenticated request, check Redis first (~1ms). On cache miss, query DB,
///   repopulate cache with TTL, then validate.
/// - Redis TTL is set to the shorter of (idle_expires_at - now) or (absolute_expires_at - now),
///   ensuring the key auto-expires when the session would naturally expire.
///
/// Key format:
///   session:{sessionId} → JSON { userId, status, jti, absoluteExpiresAt }
///   user_sessions:{userId} → Set of session:{id} keys (for bulk invalidation on logout-all)
///   jti:{jti} → sessionId (reverse lookup for per-request validation)
/// </summary>
public class RedisSessionCacheService
{
    private readonly IConnectionMultiplexer _redis;
    private readonly IdentityDbContext _db;
    private readonly ILogger<RedisSessionCacheService> _logger;

    private const string SessionKeyPrefix = "session:";
    private const string UserSessionsSetPrefix = "user_sessions:";
    private const string JtiToSessionPrefix = "jti:";

    public RedisSessionCacheService(
        IConnectionMultiplexer redis,
        IdentityDbContext db,
        ILogger<RedisSessionCacheService> logger)
    {
        _redis = redis;
        _db = db;
        _logger = logger;
    }

    /// <summary>
    /// Caches a session's status in Redis with appropriate TTL.
    /// Called after every session mutation (create, revoke, update).
    /// </summary>
    public async Task CacheSessionAsync(
        Guid sessionId,
        Guid userId,
        string status,
        string? jti,
        DateTime? absoluteExpiresAt,
        DateTime? idleExpiresAt,
        bool currentJtiLegacy = false)
    {
        var db = _redis.GetDatabase();
        var key = $"{SessionKeyPrefix}{sessionId:N}";

        var data = new SessionCacheEntry
        {
            UserId = userId,
            Status = status,
            Jti = jti,
            AbsoluteExpiresAt = absoluteExpiresAt,
            CurrentJtiLegacy = currentJtiLegacy
        };

        // TTL = min of idle remaining, absolute remaining, or a sensible default
        var ttl = ComputeTtl(absoluteExpiresAt, idleExpiresAt);

        await db.StringSetAsync(key, JsonSerializer.Serialize(data), ttl);

        // Add to user's session set for bulk invalidation
        if (status == "Active")
        {
            await db.SetAddAsync($"{UserSessionsSetPrefix}{userId:N}", key);
            // Set a max TTL on the set so stale entries don't accumulate if cleanup is missed
            await db.KeyExpireAsync($"{UserSessionsSetPrefix}{userId:N}", ttl >= TimeSpan.FromDays(1) ? ttl : TimeSpan.FromDays(1));

            // Reverse lookup: jti → sessionId for per-request validation
            if (!string.IsNullOrEmpty(jti))
            {
                await db.StringSetAsync($"{JtiToSessionPrefix}{jti}", sessionId.ToString("N"), ttl);
            }
        }

        _logger.LogTrace("Cached session {SessionId} for user {UserId} with status={Status}, TTL={Ttl}",
            sessionId, userId, status, ttl);
    }

    /// <summary>
    /// Gets the session status from Redis by JTI (JWT ID). This is the primary lookup
    /// used by per-request validation middleware.
    /// Uses reverse index: jti:{jti} → sessionId, then session:{sessionId} → status.
    /// Falls back to DB on cache miss, repopulating both indexes.
    /// Returns null if no active session is found.
    /// </summary>
    public async Task<SessionCacheEntry?> GetSessionByJtiAsync(string jti)
    {
        var db = _redis.GetDatabase();
        var jtiKey = $"{JtiToSessionPrefix}{jti}";

        // 1. Lookup sessionId by JTI
        var sessionIdStr = await db.StringGetAsync(jtiKey);
        if (!sessionIdStr.IsNullOrEmpty && Guid.TryParse((string?)sessionIdStr, out var sessionId))
        {
            // 2. Get session status from cache
            return await GetSessionAsync(sessionId);
        }

        // 3. Cache miss — fall back to DB
        try
        {
            var session = await _db.UserSessions
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.CurrentJti == jti);

            if (session is null)
            {
                // Clean up stale JTI reverse lookup — session no longer exists
                await db.KeyDeleteAsync(jtiKey);
                return null;
            }

            // If session is not active, clean up JTI key to prevent unnecessary DB fallback
            if (session.Status != "Active")
            {
                await db.KeyDeleteAsync(jtiKey);
            }

            var entry = new SessionCacheEntry
            {
                UserId = session.UserId,
                Status = session.Status,
                Jti = session.CurrentJti,
                AbsoluteExpiresAt = session.AbsoluteExpiresAt,
                CurrentJtiLegacy = session.CurrentJtiLegacy
            };

            // Repopulate both indexes
            var ttl = ComputeTtl(session.AbsoluteExpiresAt, session.IdleExpiresAt);
            await db.StringSetAsync($"{SessionKeyPrefix}{session.Id:N}", JsonSerializer.Serialize(entry), ttl);
            await db.StringSetAsync(jtiKey, session.Id.ToString("N"), ttl);

            return entry;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Session lookup by JTI {Jti} failed (non-critical)", jti);
            return null;
        }
    }

    /// <summary>
    /// Gets the session status from Redis cache by session ID.
    /// Falls back to DB on cache miss, repopulating the cache.
    /// Returns null if the session does not exist.
    /// </summary>
    public async Task<SessionCacheEntry?> GetSessionAsync(Guid sessionId)
    {
        var db = _redis.GetDatabase();
        var key = $"{SessionKeyPrefix}{sessionId:N}";

        // 1. Check Redis first (~1ms)
        var cached = await db.StringGetAsync(key);
        if (!cached.IsNullOrEmpty)
        {
            try
            {
                return JsonSerializer.Deserialize<SessionCacheEntry>((string)cached!);
            }
            catch (JsonException ex)
            {
                _logger.LogWarning(ex, "Failed to deserialize cached session {SessionId}, falling back to DB", sessionId);
            }
        }

        // 2. Cache miss — fall back to DB, repopulate cache
        try
        {
            var session = await _db.UserSessions
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == sessionId);

            if (session is null)
                return null;

            var entry = new SessionCacheEntry
            {
                UserId = session.UserId,
                Status = session.Status,
                Jti = session.CurrentJti,
                AbsoluteExpiresAt = session.AbsoluteExpiresAt,
                CurrentJtiLegacy = session.CurrentJtiLegacy
            };

            var ttl = ComputeTtl(session.AbsoluteExpiresAt, session.IdleExpiresAt);
            await db.StringSetAsync(key, JsonSerializer.Serialize(entry), ttl);

            return entry;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Session {SessionId} DB lookup failed (non-critical)", sessionId);
            return null;
        }
    }

    /// <summary>
    /// Removes a session from cache. Called on session revocation or expire.
    /// Also cleans up the JTI reverse index.
    /// </summary>
    public async Task RemoveSessionAsync(Guid sessionId, Guid userId, string? jti = null)
    {
        var db = _redis.GetDatabase();
        var key = $"{SessionKeyPrefix}{sessionId:N}";

        await db.KeyDeleteAsync(key);
        await db.SetRemoveAsync($"{UserSessionsSetPrefix}{userId:N}", key);

        // Clean up JTI reverse lookup if known
        if (!string.IsNullOrEmpty(jti))
        {
            await db.KeyDeleteAsync($"{JtiToSessionPrefix}{jti}");
        }

        _logger.LogTrace("Removed session {SessionId} from Redis cache", sessionId);
    }

    /// <summary>
    /// Removes all sessions for a user from cache. Called on logout-all, password change, refresh token reuse.
    /// </summary>
    public async Task RemoveAllUserSessionsAsync(Guid userId)
    {
        var db = _redis.GetDatabase();
        var setKey = $"{UserSessionsSetPrefix}{userId:N}";

        // Get all session keys for this user
        var sessionKeys = await db.SetMembersAsync(setKey);

        if (sessionKeys.Length > 0)
        {
            var batch = db.CreateBatch();
            var tasks = new List<Task>(sessionKeys.Length + 1);

            foreach (var key in sessionKeys)
            {
                tasks.Add(batch.KeyDeleteAsync((string)key!));
            }

            tasks.Add(batch.KeyDeleteAsync(setKey));
            batch.Execute();
            await Task.WhenAll(tasks);
        }
        else
        {
            // No cached sessions — delete the set key anyway to be safe
            await db.KeyDeleteAsync(setKey);
        }

        _logger.LogTrace("Removed all {Count} cached sessions for user {UserId}", sessionKeys.Length, userId);
    }

    /// <summary>
    /// Computes appropriate TTL for the cache entry based on session expiration times.
    /// </summary>
    private static TimeSpan ComputeTtl(DateTime? absoluteExpiresAt, DateTime? idleExpiresAt)
    {
        var now = DateTime.UtcNow;

        // Use the shorter of idle or absolute remaining time
        var candidates = new List<TimeSpan>();
        if (absoluteExpiresAt.HasValue)
        {
            var remaining = absoluteExpiresAt.Value - now;
            if (remaining > TimeSpan.Zero)
                candidates.Add(remaining);
        }
        if (idleExpiresAt.HasValue)
        {
            var remaining = idleExpiresAt.Value - now;
            if (remaining > TimeSpan.Zero)
                candidates.Add(remaining);
        }

        if (candidates.Count > 0)
        {
            return candidates.Min();
        }

        // Default TTL if neither expiry is set: 15 minutes (matches idle timeout default)
        return TimeSpan.FromMinutes(15);
    }
}

/// <summary>
/// Lightweight session cache entry stored in Redis.
/// Contains only the fields needed for per-request validation — no PII.
/// </summary>
public class SessionCacheEntry
{
    public Guid UserId { get; set; }
    public string Status { get; set; } = "Active";
    public string? Jti { get; set; }
    public DateTime? AbsoluteExpiresAt { get; set; }

    /// <summary>
    /// Mirrors UserSession.CurrentJtiLegacy — true when the stored jti may not
    /// match a live token (pre-jti-fix session or unparseable jti). Carried in the
    /// cache so the per-request middleware can self-heal: when the session check
    /// passes with the token's real jti, the flag was a false positive and is
    /// cleared in the DB (see PayGuard.Web Program.cs OnTokenValidated).
    /// </summary>
    public bool CurrentJtiLegacy { get; set; }

    /// <summary>
    /// Returns true if the session is Active AND has not exceeded its absolute lifetime.
    /// Used by the per-request validation middleware.
    /// </summary>
    public bool IsValid => Status == "Active" && (AbsoluteExpiresAt is null || AbsoluteExpiresAt.Value > DateTime.UtcNow);
}
