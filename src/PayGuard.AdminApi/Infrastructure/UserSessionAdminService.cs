using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Configuration;
using PayGuard.Admin.Application;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;
using StackExchange.Redis;

namespace PayGuard.AdminApi.Infrastructure;

/// <summary>
/// Admin-facing read/revoke service over the identity <c>user_sessions</c> table.
/// Lets ops see every user session — active role (the role token refresh preserves),
/// device/IP context, and lifecycle timestamps — and force-revoke a specific session.
/// Revocation mirrors the platform's own session revocation path: mark Revoked in the
/// DB (authoritative), drop the Redis cache entry so the JWT middleware rejects the
/// next request, and publish <c>session:revoked</c> so SignalR listeners force-close
/// live connections.
/// </summary>
public class UserSessionAdminService
{
    private readonly IdentityDbContext _db;
    private readonly RedisSessionCacheService _sessionCache;
    private readonly ITokenBlacklistService _tokenBlacklist;
    private readonly IConfiguration _config;
    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<UserSessionAdminService> _logger;

    public UserSessionAdminService(
        IdentityDbContext db,
        RedisSessionCacheService sessionCache,
        ITokenBlacklistService tokenBlacklist,
        IConfiguration config,
        IConnectionMultiplexer redis,
        ILogger<UserSessionAdminService> logger)
    {
        _db = db;
        _sessionCache = sessionCache;
        _tokenBlacklist = tokenBlacklist;
        _config = config;
        _redis = redis;
        _logger = logger;
    }

    /// <summary>
    /// Lists user sessions — active first, then newest — joined with the owning user's
    /// email/name. Filterable by exact status (Active / Revoked / ExpiredIdle /
    /// ExpiredAbsolute) and free-text search over email, name, or device label.
    /// </summary>
    public async Task<(IReadOnlyList<UserSessionAdminResult> Items, int TotalCount)> GetSessionsAsync(
        int page, int pageSize, string? status, string? search)
    {
        var query = _db.UserSessions.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(status))
            query = query.Where(s => s.Status == status.Trim());

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(s =>
                (s.User != null && s.User.Email != null && s.User.Email.ToLower().Contains(term)) ||
                (s.User != null && s.User.FirstName != null && s.User.FirstName.ToLower().Contains(term)) ||
                (s.User != null && s.User.LastName != null && s.User.LastName.ToLower().Contains(term)) ||
                (s.DeviceLabel != null && s.DeviceLabel.ToLower().Contains(term)));
        }

        var totalCount = await query.CountAsync();

        var items = await query
            .OrderBy(s => s.Status == "Active" ? 0 : 1)
            .ThenByDescending(s => s.CreatedAt)
            .Skip((Math.Max(page, 1) - 1) * pageSize)
            .Take(pageSize)
            .Select(s => new UserSessionAdminResult(
                s.Id,
                s.UserId,
                s.User != null ? (s.User.Email ?? s.User.UserName ?? s.UserId.ToString()) : s.UserId.ToString(),
                s.User != null ? $"{s.User.FirstName} {s.User.LastName}".Trim() : string.Empty,
                s.ActiveRole,
                s.Status,
                s.DeviceLabel,
                s.IpAddress,
                s.CreatedAt,
                s.LastActivityAt,
                s.IdleExpiresAt,
                s.AbsoluteExpiresAt,
                s.RevokedAt,
                s.RevokedBy,
                s.RevocationReason,
                s.RefreshTokenVersion,
                s.CurrentJtiLegacy))
            .ToListAsync();

        return (items, totalCount);
    }

    /// <summary>
    /// Force-revokes a single session. Returns Failure("Session not found") when the
    /// session id is unknown and Failure("Session is already ...") for non-active sessions.
    /// </summary>
    public async Task<Result> RevokeSessionAsync(Guid sessionId, Guid adminId, string? reason)
    {
        var session = await _db.UserSessions.FirstOrDefaultAsync(s => s.Id == sessionId);
        if (session is null)
            return Result.Failure("Session not found");

        // Admin logins share the same user_sessions table — never let an admin
        // revoke their own active session and lock themselves out.
        if (session.UserId == adminId)
            return Result.Failure("You cannot revoke your own session");

        if (session.Status != "Active")
            return Result.Failure($"Session is already {session.Status}");

        var now = DateTime.UtcNow;
        var revocationReason = string.IsNullOrWhiteSpace(reason) ? "Revoked by admin" : reason.Trim();

        session.Status = "Revoked";
        session.RevokedAt = now;
        session.RevokedBy = "ADMIN";
        session.RevocationReason = revocationReason;

        // Append-only audit trail (never mutated)
        _db.SessionEventLogs.Add(new SessionEventLog
        {
            SessionId = session.Id,
            UserId = session.UserId,
            EventType = "REVOKED",
            Metadata = JsonSerializer.Serialize(new
            {
                revokedBy = "ADMIN",
                adminId = adminId.ToString(),
                reason = revocationReason,
                time = now
            })
        });

        await _db.SaveChangesAsync();

        // Kill the Redis cache entry — this is what makes the very next authenticated
        // request fail with "Session has been terminated" (per-request session check).
        await _sessionCache.RemoveSessionAsync(session.Id, session.UserId, session.CurrentJti);

        // Blacklist the access token's jti so it dies IMMEDIATELY — the jti blacklist
        // check runs unconditionally on every authenticated request (unlike the session
        // status check). TTL is at least the configured access-token lifetime (sessions
        // don't persist their own token expiry), so a revoked token can never outlive
        // the blacklist entry and become usable again before it naturally expires.
        if (!string.IsNullOrEmpty(session.CurrentJti))
        {
            // NOTE: assumes Jwt:ExpiryMinutes is the same in the AdminApi and the
            // PayGuard.Web appsettings (both mint/validate the same JWT config), so a
            // TTL >= this value always outlives the web-minted access token.
            var tokenLifetime = TimeSpan.FromMinutes(_config.GetValue<int>("Jwt:ExpiryMinutes", 60));
            var sessionRemaining = session.AbsoluteExpiresAt.HasValue
                ? session.AbsoluteExpiresAt.Value - now
                : session.IdleExpiresAt.HasValue ? session.IdleExpiresAt.Value - now : (TimeSpan?)null;
            var remaining = sessionRemaining.HasValue && sessionRemaining.Value > TimeSpan.Zero
                ? sessionRemaining.Value
                : tokenLifetime;
            if (remaining < tokenLifetime)
                remaining = tokenLifetime;
            try
            {
                await _tokenBlacklist.BlacklistJwtAsync(session.CurrentJti, remaining);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to blacklist jti for session {SessionId}", sessionId);
            }
        }

        // Publish so AdminSessionRevocationListener / WebSessionRevocationListener can
        // force-close live SignalR connections. FireAndForget: DB + cache invalidation
        // already guarantee the logout; this is a UX nicety for open sockets.
        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                userId = session.UserId.ToString(),
                connectionIds = Array.Empty<string>(),
                revokedAt = now
            });
            var subscriber = _redis.GetSubscriber();
            await subscriber.PublishAsync(
                new RedisChannel("session:revoked", RedisChannel.PatternMode.Literal),
                payload,
                CommandFlags.FireAndForget);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to publish session:revoked for session {SessionId}", sessionId);
        }

        _logger.LogInformation("Admin {AdminId} revoked session {SessionId} for user {UserId}",
            adminId, sessionId, session.UserId);

        return Result.Success();
    }
}
