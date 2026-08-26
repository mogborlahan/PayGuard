using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Identity.Domain;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Identity.Infrastructure;

/// <summary>
/// Background service that periodically expires sessions that have exceeded their
/// idle timeout or absolute lifetime. This is the cleanup complement to the per-request
/// session validation — when a session expires between requests, this job cleans it up
/// and logs the event to the session_event_logs table.
///
/// Timeline defaults: 15min idle, 8-12h absolute (configurable per session record).
///
/// Registered as a hosted service in both Web and AdminApi Program.cs.
/// </summary>
public sealed class SessionExpiryService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<SessionExpiryService> _logger;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(15);

    public SessionExpiryService(
        IServiceScopeFactory scopeFactory,
        ILogger<SessionExpiryService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Session expiry service starting (check interval: {Interval}m)", CheckInterval.TotalMinutes);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ExpireSessionsAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Session expiry check failed, will retry at next interval");
            }

            await Task.Delay(CheckInterval, stoppingToken);
        }

        _logger.LogInformation("Session expiry service stopped");
    }

    private async Task ExpireSessionsAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var now = DateTime.UtcNow;

        // Expire idle sessions: LastActivityAt + IdleExpiresAt < now
        var idleExpired = await db.UserSessions
            .Where(s => s.Status == "Active"
                     && s.IdleExpiresAt != null
                     && s.IdleExpiresAt < now)
            .ToListAsync(ct);

        foreach (var session in idleExpired)
        {
            session.Status = "ExpiredIdle";
            session.RevokedAt = now;
            session.RevokedBy = "SYSTEM_IDLE_TIMEOUT";
            session.RevocationReason = $"Session idle timeout exceeded (last activity: {session.LastActivityAt:O})";

            db.SessionEventLogs.Add(new SessionEventLog
            {
                SessionId = session.Id,
                UserId = session.UserId,
                EventType = "EXPIRED_IDLE",
                Metadata = System.Text.Json.JsonSerializer.Serialize(new
                {
                    lastActivityAt = session.LastActivityAt,
                    idleExpiresAt = session.IdleExpiresAt,
                    expiredAt = now
                })
            });
        }

        // Expire absolute sessions: AbsoluteExpiresAt < now
        var absoluteExpired = await db.UserSessions
            .Where(s => s.Status == "Active"
                     && s.AbsoluteExpiresAt != null
                     && s.AbsoluteExpiresAt < now)
            .ToListAsync(ct);

        foreach (var session in absoluteExpired)
        {
            session.Status = "ExpiredAbsolute";
            session.RevokedAt = now;
            session.RevokedBy = "SYSTEM_ABSOLUTE_TIMEOUT";
            session.RevocationReason = $"Session absolute lifetime exceeded (created: {session.CreatedAt:O})";

            db.SessionEventLogs.Add(new SessionEventLog
            {
                SessionId = session.Id,
                UserId = session.UserId,
                EventType = "EXPIRED_ABSOLUTE",
                Metadata = System.Text.Json.JsonSerializer.Serialize(new
                {
                    createdAt = session.CreatedAt,
                    absoluteExpiresAt = session.AbsoluteExpiresAt,
                    expiredAt = now
                })
            });
        }

        if (idleExpired.Count > 0 || absoluteExpired.Count > 0)
        {
            await db.SaveChangesAsync(ct);

            // Clear Redis cache for expired sessions — pass each session's CurrentJti
            // so the jti:{jti} reverse index is removed too (otherwise every request
            // with the expired token would hit the DB fallback before being rejected).
            var sessionCache = scope.ServiceProvider.GetRequiredService<RedisSessionCacheService>();
            foreach (var session in idleExpired.Concat(absoluteExpired))
            {
                await sessionCache.RemoveSessionAsync(session.Id, session.UserId, session.CurrentJti);
            }

            _logger.LogInformation(
                "Session expiry: {IdleCount} idle + {AbsoluteCount} absolute sessions expired",
                idleExpired.Count, absoluteExpired.Count);
        }
    }
}
