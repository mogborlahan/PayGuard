using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PayGuard.AdminApi.Infrastructure;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.Abstractions;
using StackExchange.Redis;

namespace PayGuard.AdminApi.Tests.UnitTests;

/// <summary>
/// Tests for the admin Sessions view: listing user sessions (active role, device,
/// status filters, search, pagination) and surgical force-revoke (DB revoke + audit
/// event + Redis cache invalidation + session:revoked publish).
/// </summary>
public class UserSessionAdminServiceTests : IDisposable
{
    private readonly IdentityDbContext _db;
    private readonly UserSessionAdminService _service;
    private readonly Mock<IDatabase> _redisDbMock;
    private readonly Mock<ISubscriber> _subscriberMock;
    private readonly Mock<IConnectionMultiplexer> _redisMock;
    private readonly Mock<ITokenBlacklistService> _tokenBlacklistMock;

    public UserSessionAdminServiceTests()
    {
        // Unique in-memory database per test instance to avoid state leakage
        var dbName = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseInMemoryDatabase($"identity_{dbName}")
            .Options;
        _db = new IdentityDbContext(options);

        _redisDbMock = new Mock<IDatabase>();
        _redisDbMock.Setup(d => d.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>())).ReturnsAsync(true);
        _redisDbMock.Setup(d => d.SetRemoveAsync(It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<CommandFlags>())).ReturnsAsync(true);

        _subscriberMock = new Mock<ISubscriber>();
        _subscriberMock.Setup(s => s.PublishAsync(It.IsAny<RedisChannel>(), It.IsAny<RedisValue>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync(1L);

        _redisMock = new Mock<IConnectionMultiplexer>();
        _redisMock.Setup(r => r.GetSubscriber()).Returns(_subscriberMock.Object);
        _redisMock.Setup(r => r.GetDatabase(It.IsAny<int>())).Returns(_redisDbMock.Object);

        _tokenBlacklistMock = new Mock<ITokenBlacklistService>();
        _tokenBlacklistMock.Setup(b => b.BlacklistJwtAsync(It.IsAny<string>(), It.IsAny<TimeSpan>()))
            .Returns(Task.CompletedTask);

        var sessionCache = new RedisSessionCacheService(
            _redisMock.Object, _db, NullLogger<RedisSessionCacheService>.Instance);

        // Real in-memory config with an explicit Jwt:ExpiryMinutes so the test
        // proves the blacklist TTL is at least the configured token lifetime.
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:ExpiryMinutes"] = "90",
            })
            .Build();

        _service = new UserSessionAdminService(
            _db, sessionCache, _tokenBlacklistMock.Object, config,
            _redisMock.Object, NullLogger<UserSessionAdminService>.Instance);
    }

    public void Dispose() => _db.Dispose();

    private ApplicationUser SeedUser(string email, string firstName, string lastName)
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            FirstName = firstName,
            LastName = lastName,
            CreatedAt = DateTime.UtcNow,
        };
        _db.Users.Add(user);
        _db.SaveChanges();
        return user;
    }

    private UserSession SeedSession(
        ApplicationUser user,
        string status = "Active",
        string? activeRole = "Buyer",
        string? deviceLabel = "Chrome on Windows",
        bool currentJtiLegacy = false)
    {
        var session = new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            User = user,
            Status = status,
            ActiveRole = activeRole,
            DeviceLabel = deviceLabel,
            IpAddress = "127.0.0.1",
            CreatedAt = DateTime.UtcNow.AddMinutes(-5),
            LastActivityAt = DateTime.UtcNow.AddMinutes(-1),
            CurrentJti = Guid.NewGuid().ToString("N"),
            CurrentJtiLegacy = currentJtiLegacy,
        };
        _db.UserSessions.Add(session);
        _db.SaveChanges();
        return session;
    }

    // ── Listing ──────────────────────────────────────────────────

    [Fact]
    public async Task GetSessionsAsync_ReturnsSessions_WithUserAndActiveRole()
    {
        var alice = SeedUser("alice@test.com", "Alice", "Adebayo");
        var bob = SeedUser("bob@test.com", "Bob", "Okafor");
        SeedSession(alice, activeRole: "Seller", deviceLabel: "Pixel 8");
        SeedSession(bob, activeRole: "Buyer");

        var (items, total) = await _service.GetSessionsAsync(1, 20, null, null);

        Assert.Equal(2, total);
        var aliceRow = items.First(i => i.Email == "alice@test.com");
        Assert.Equal("Seller", aliceRow.ActiveRole);
        Assert.Equal("Alice Adebayo", aliceRow.Name);
        Assert.Equal("Active", aliceRow.Status);
        Assert.Equal("Pixel 8", aliceRow.DeviceLabel);
        Assert.Equal("127.0.0.1", aliceRow.IpAddress);
        Assert.NotEqual(default, aliceRow.CreatedAt);
    }

    [Fact]
    public async Task GetSessionsAsync_SurfacesCurrentJtiLegacyFlag()
    {
        var alice = SeedUser("alice@test.com", "Alice", "Adebayo");
        SeedSession(alice, activeRole: "Seller");
        SeedSession(alice, activeRole: "Buyer", currentJtiLegacy: true);

        var (items, _) = await _service.GetSessionsAsync(1, 20, null, null);

        var legacy = items.First(i => i.CurrentJtiLegacy);
        Assert.Equal("alice@test.com", legacy.Email);
        Assert.Equal("Buyer", legacy.ActiveRole);
        Assert.Equal(1, items.Count(i => !i.CurrentJtiLegacy));
    }

    [Fact]
    public async Task GetSessionsAsync_OrdersActiveFirst()
    {
        var alice = SeedUser("alice@test.com", "Alice", "A");
        SeedSession(alice, status: "Revoked", activeRole: "Seller");
        SeedSession(alice, status: "Active", activeRole: "Buyer");

        var (items, _) = await _service.GetSessionsAsync(1, 20, null, null);

        Assert.Equal(2, items.Count);
        Assert.Equal("Active", items[0].Status);
    }

    [Fact]
    public async Task GetSessionsAsync_FiltersByStatus()
    {
        var alice = SeedUser("alice@test.com", "Alice", "A");
        SeedSession(alice, status: "Active");
        SeedSession(alice, status: "ExpiredIdle");

        var (items, total) = await _service.GetSessionsAsync(1, 20, "ExpiredIdle", null);

        Assert.Equal(1, total);
        Assert.All(items, s => Assert.Equal("ExpiredIdle", s.Status));
    }

    [Fact]
    public async Task GetSessionsAsync_SearchesByEmailAndDevice()
    {
        var alice = SeedUser("alice@test.com", "Alice", "A");
        SeedSession(alice, deviceLabel: "iPhone 15");
        var bob = SeedUser("bob@test.com", "Bob", "B");
        SeedSession(bob, deviceLabel: "Pixel 8");

        var (byEmail, _) = await _service.GetSessionsAsync(1, 20, null, "alice@test.com");
        Assert.Single(byEmail);
        Assert.Equal("alice@test.com", byEmail[0].Email);

        var (byDevice, _) = await _service.GetSessionsAsync(1, 20, null, "Pixel");
        Assert.Single(byDevice);
        Assert.Equal("bob@test.com", byDevice[0].Email);
    }

    [Fact]
    public async Task GetSessionsAsync_RespectsPagination()
    {
        var alice = SeedUser("alice@test.com", "Alice", "A");
        for (var i = 0; i < 5; i++) SeedSession(alice);

        var (page1, total) = await _service.GetSessionsAsync(1, 2, null, null);
        Assert.Equal(5, total);
        Assert.Equal(2, page1.Count);

        var (page3, _) = await _service.GetSessionsAsync(3, 2, null, null);
        Assert.Single(page3);
    }

    // ── Revoke ──────────────────────────────────────────────────

    [Fact]
    public async Task RevokeSessionAsync_MarksRevoked_WritesAudit_InvalidatesCache_AndPublishes()
    {
        var alice = SeedUser("alice@test.com", "Alice", "A");
        var session = SeedSession(alice, activeRole: "Seller");

        var result = await _service.RevokeSessionAsync(session.Id, Guid.NewGuid(), "Compromised device");

        Assert.True(result.IsSuccess);

        var stored = await _db.UserSessions.FindAsync(session.Id);
        Assert.Equal("Revoked", stored!.Status);
        Assert.Equal("ADMIN", stored.RevokedBy);
        Assert.Equal("Compromised device", stored.RevocationReason);
        Assert.NotNull(stored.RevokedAt);

        var log = await _db.SessionEventLogs.FirstAsync(l => l.SessionId == session.Id);
        Assert.Equal("REVOKED", log.EventType);
        Assert.Contains("Compromised device", log.Metadata);

        // Redis cache keys for the session + its jti reverse index must be deleted
        _redisDbMock.Verify(d => d.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()), Times.AtLeastOnce);
        // The access token's jti must be blacklisted so the token dies immediately,
        // with a TTL of at least the configured access-token lifetime (90 min here).
        _tokenBlacklistMock.Verify(
            b => b.BlacklistJwtAsync(
                It.Is<string>(j => !string.IsNullOrEmpty(j)),
                It.Is<TimeSpan>(t => t >= TimeSpan.FromMinutes(90))),
            Times.Once);
        // SignalR force-close event published once
        _subscriberMock.Verify(
            s => s.PublishAsync(It.IsAny<RedisChannel>(), It.IsAny<RedisValue>(), It.IsAny<CommandFlags>()),
            Times.Once);
    }

    [Fact]
    public async Task RevokeSessionAsync_DefaultsReason()
    {
        var alice = SeedUser("alice@test.com", "Alice", "A");
        var session = SeedSession(alice);

        var result = await _service.RevokeSessionAsync(session.Id, Guid.NewGuid(), null);

        Assert.True(result.IsSuccess);
        var stored = await _db.UserSessions.FindAsync(session.Id);
        Assert.Equal("Revoked by admin", stored!.RevocationReason);
    }

    [Fact]
    public async Task RevokeSessionAsync_OwnSession_Fails()
    {
        var admin = SeedUser("admin@payguard.com", "Super", "Admin");
        var session = SeedSession(admin, activeRole: "SuperAdmin");

        // AdminId == the session's owner → must be rejected (no self-lockout)
        var result = await _service.RevokeSessionAsync(session.Id, admin.Id, null);

        Assert.True(result.IsFailure);
        Assert.Contains("own session", result.Error);
        Assert.Empty(_db.SessionEventLogs);
        var stored = await _db.UserSessions.FindAsync(session.Id);
        Assert.Equal("Active", stored!.Status);
    }

    [Fact]
    public async Task RevokeSessionAsync_MissingSession_Fails()
    {
        var result = await _service.RevokeSessionAsync(Guid.NewGuid(), Guid.NewGuid(), null);

        Assert.True(result.IsFailure);
        Assert.Contains("not found", result.Error);
        Assert.Empty(_db.SessionEventLogs);
    }

    [Fact]
    public async Task RevokeSessionAsync_AlreadyRevoked_Fails_WithoutNewAudit()
    {
        var alice = SeedUser("alice@test.com", "Alice", "A");
        var session = SeedSession(alice, status: "Revoked");

        var result = await _service.RevokeSessionAsync(session.Id, Guid.NewGuid(), "Another attempt");

        Assert.True(result.IsFailure);
        Assert.Contains("already", result.Error);
        Assert.Empty(_db.SessionEventLogs);
    }
}
