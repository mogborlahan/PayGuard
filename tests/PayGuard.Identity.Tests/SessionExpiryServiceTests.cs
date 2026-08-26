using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using StackExchange.Redis;

namespace PayGuard.Identity.Tests;

/// <summary>
/// Tests for the background session-expiry sweep: idle and absolute timeouts mark
/// the session ExpiredIdle/ExpiredAbsolute, append an audit event, and remove the
/// Redis cache entry INCLUDING the jti reverse index (so the expired token is
/// rejected on its next request without a DB fallback).
/// </summary>
public class SessionExpiryServiceTests
{
    private readonly IdentityDbContext _db;
    private readonly Mock<IDatabase> _redisDbMock;
    private readonly SessionExpiryService _service;
    private readonly Guid _userId = Guid.NewGuid();

    public SessionExpiryServiceTests()
    {
        var dbName = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseInMemoryDatabase($"identity_expiry_{dbName}")
            .Options;
        _db = new IdentityDbContext(options);

        _redisDbMock = new Mock<IDatabase>();
        _redisDbMock.Setup(d => d.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>())).ReturnsAsync(true);
        _redisDbMock.Setup(d => d.SetRemoveAsync(It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<CommandFlags>())).ReturnsAsync(true);

        var redisMock = new Mock<IConnectionMultiplexer>();
        redisMock.Setup(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object?>())).Returns(_redisDbMock.Object);

        var sessionCache = new RedisSessionCacheService(
            redisMock.Object, _db, NullLogger<RedisSessionCacheService>.Instance);

        var services = new ServiceCollection();
        services.AddSingleton(_db);
        services.AddSingleton(sessionCache);
        var provider = services.BuildServiceProvider();
        var scopeFactory = provider.GetRequiredService<IServiceScopeFactory>();

        _service = new SessionExpiryService(scopeFactory, NullLogger<SessionExpiryService>.Instance);
    }

    private async Task RunSweepAsync()
    {
        var method = typeof(SessionExpiryService).GetMethod(
            "ExpireSessionsAsync", BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.NotNull(method);
        var task = (Task)method!.Invoke(_service, new object[] { CancellationToken.None })!;
        await task;
    }

    private UserSession SeedSession(string status, DateTime? idleExpiresAt, DateTime? absoluteExpiresAt, string jti)
    {
        var session = new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = _userId,
            Status = status,
            IdleExpiresAt = idleExpiresAt,
            AbsoluteExpiresAt = absoluteExpiresAt,
            CurrentJti = jti,
            LastActivityAt = DateTime.UtcNow.AddMinutes(-30),
        };
        _db.UserSessions.Add(session);
        _db.SaveChanges();
        return session;
    }

    [Fact]
    public async Task ExpireSessionsAsync_IdleTimeout_MarksExpiredIdleAndLogsEvent()
    {
        var idle = SeedSession("Active", DateTime.UtcNow.AddMinutes(-5), null, "idle-jti");
        var fresh = SeedSession("Active", DateTime.UtcNow.AddMinutes(30), null, "fresh-jti");
        await _db.SaveChangesAsync();

        await RunSweepAsync();

        var idleRow = _db.UserSessions.First(s => s.Id == idle.Id);
        var freshRow = _db.UserSessions.First(s => s.Id == fresh.Id);
        Assert.Equal("ExpiredIdle", idleRow.Status);
        Assert.Equal("SYSTEM_IDLE_TIMEOUT", idleRow.RevokedBy);
        Assert.Equal("Active", freshRow.Status); // untouched
        Assert.Contains(_db.SessionEventLogs,
            e => e.SessionId == idle.Id && e.EventType == "EXPIRED_IDLE");

        // Redis cleanup included the jti reverse index
        _redisDbMock.Verify(x => x.KeyDeleteAsync(
            $"jti:idle-jti", It.IsAny<CommandFlags>()), Times.Once);
        _redisDbMock.Verify(x => x.KeyDeleteAsync(
            $"jti:fresh-jti", It.IsAny<CommandFlags>()), Times.Never);
    }

    [Fact]
    public async Task ExpireSessionsAsync_AbsoluteTimeout_MarksExpiredAbsolute()
    {
        var abs = SeedSession("Active", null, DateTime.UtcNow.AddMinutes(-10), "abs-jti");
        var notDue = SeedSession("Active", null, DateTime.UtcNow.AddHours(1), "later-jti");
        await _db.SaveChangesAsync();

        await RunSweepAsync();

        Assert.Equal("ExpiredAbsolute", _db.UserSessions.First(s => s.Id == abs.Id).Status);
        Assert.Equal("SYSTEM_ABSOLUTE_TIMEOUT", _db.UserSessions.First(s => s.Id == abs.Id).RevokedBy);
        Assert.Equal("Active", _db.UserSessions.First(s => s.Id == notDue.Id).Status);
        Assert.Contains(_db.SessionEventLogs,
            e => e.SessionId == abs.Id && e.EventType == "EXPIRED_ABSOLUTE");
        _redisDbMock.Verify(x => x.KeyDeleteAsync(
            $"jti:abs-jti", It.IsAny<CommandFlags>()), Times.Once);
    }

    [Fact]
    public async Task ExpireSessionsAsync_DoesNotTouchAlreadyInactiveSessions()
    {
        var revoked = SeedSession("Revoked", DateTime.UtcNow.AddMinutes(-5), null, "revoked-jti");
        var expired = SeedSession("ExpiredIdle", DateTime.UtcNow.AddMinutes(-5), null, "expired-jti");
        await _db.SaveChangesAsync();

        await RunSweepAsync();

        Assert.Equal("Revoked", _db.UserSessions.First(s => s.Id == revoked.Id).Status);
        Assert.Equal("ExpiredIdle", _db.UserSessions.First(s => s.Id == expired.Id).Status);
        Assert.DoesNotContain(_db.SessionEventLogs,
            e => e.SessionId == revoked.Id || e.SessionId == expired.Id);
    }
}
