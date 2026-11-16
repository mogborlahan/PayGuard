using System.Collections;
using System.IdentityModel.Tokens.Jwt;
using System.Linq.Expressions;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PayGuard.Identity.Application;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.Abstractions;
using Microsoft.Extensions.Configuration;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.Infrastructure;
using StackExchange.Redis;

namespace PayGuard.Identity.Tests;

// Async query provider for EF Core in-memory queries (required for mocking _userManager.Users)
internal class TestAsyncQueryProvider<T> : IAsyncQueryProvider
{
    private readonly IQueryProvider _inner;
    internal TestAsyncQueryProvider(IQueryProvider inner) => _inner = inner;
    public IQueryable CreateQuery(Expression expression) => new TestAsyncEnumerable<T>(expression);
    public IQueryable<TElement> CreateQuery<TElement>(Expression expression) => new TestAsyncEnumerable<TElement>(expression);
    public object? Execute(Expression expression) => _inner.Execute(expression);
    public TResult Execute<TResult>(Expression expression) => _inner.Execute<TResult>(expression);
    public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default) =>
        (TResult)typeof(Task).GetMethod(nameof(Task.FromResult))!
            .MakeGenericMethod(typeof(TResult).GenericTypeArguments[0])
            .Invoke(null, [_inner.Execute(expression)])!;
}

internal class TestAsyncEnumerable<T> : EnumerableQuery<T>, IAsyncEnumerable<T>, IQueryable<T>
{
    public TestAsyncEnumerable(IEnumerable<T> enumerable) : base(enumerable) { }
    public TestAsyncEnumerable(Expression expression) : base(expression) { }
    public IAsyncEnumerator<T> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
        new TestAsyncEnumerator<T>(this.AsEnumerable().GetEnumerator());
    IQueryProvider IQueryable.Provider => new TestAsyncQueryProvider<T>(this);
}

internal class TestAsyncEnumerator<T> : IAsyncEnumerator<T>
{
    private readonly IEnumerator<T> _inner;
    public TestAsyncEnumerator(IEnumerator<T> inner) => _inner = inner;
    public T Current => _inner.Current;
    public ValueTask<bool> MoveNextAsync() => new(_inner.MoveNext());
    public ValueTask DisposeAsync() { _inner.Dispose(); return ValueTask.CompletedTask; }
}

public class AuthServiceTests
{
    private readonly Mock<UserManager<ApplicationUser>> _userManager;
    private readonly Mock<SignInManager<ApplicationUser>> _signInManager;
    private readonly Mock<JwtService> _jwtService;
    private readonly Mock<OtpService> _otpService;
    private readonly Mock<IEmailService> _emailService;
    private readonly Mock<ISmsService> _smsService;
    private readonly Mock<IVoiceOtpService> _voiceOtpService;
    private readonly Mock<EmailTemplateService> _templateService;
    private readonly Mock<IConnectionMultiplexer> _redis;
    private readonly Mock<IDatabase> _redisDb;
    private readonly Mock<ILogger<AuthService>> _logger;
    private readonly Mock<ITokenBlacklistService> _tokenBlacklist;
    private readonly Mock<IIdentityVendorAdapter> _identityVendor;
    private readonly IdentityDbContext _dbContext;
    private readonly NinHashingService _ninHashing;
    private readonly AuthService _authService;

    public AuthServiceTests()
    {
        _userManager = MockUserManager();
        _signInManager = MockSignInManager();
        _jwtService = new Mock<JwtService>(Mock.Of<Microsoft.Extensions.Configuration.IConfiguration>());
        _otpService = new Mock<OtpService>(
            Mock.Of<IConnectionMultiplexer>(),
            Mock.Of<Microsoft.Extensions.Configuration.IConfiguration>(),
            Mock.Of<Microsoft.Extensions.Hosting.IHostEnvironment>());
        _emailService = new Mock<IEmailService>();
        _smsService = new Mock<ISmsService>();
        _voiceOtpService = new Mock<IVoiceOtpService>();
        _templateService = new Mock<EmailTemplateService>(Mock.Of<ILogger<EmailTemplateService>>());
        _redis = new Mock<IConnectionMultiplexer>();
        _redisDb = new Mock<IDatabase>();
        _logger = new Mock<ILogger<AuthService>>();
        _tokenBlacklist = new Mock<ITokenBlacklistService>();
        _identityVendor = new Mock<IIdentityVendorAdapter>();
        _dbContext = new IdentityDbContext(
            new DbContextOptionsBuilder<IdentityDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options);

        _redis.Setup(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object?>()))
              .Returns(_redisDb.Object);

        var sessionCacheMock = new Mock<RedisSessionCacheService>(
            _redis.Object,
            _dbContext,
            Mock.Of<ILogger<RedisSessionCacheService>>());

        var ninHashingConfig = new Mock<IConfiguration>();
        ninHashingConfig.Setup(c => c[NinHashingService.ConfigKey]).Returns(new string('k', 64));
        _ninHashing = new NinHashingService(ninHashingConfig.Object);

        _authService = CreateAuthService(_ninHashing, sessionCacheMock.Object);
    }

    private AuthService CreateAuthService(NinHashingService ninHashing, RedisSessionCacheService sessionCache) =>
        new(
            _userManager.Object,
            _signInManager.Object,
            _jwtService.Object,
            _otpService.Object,
            _emailService.Object,
            _smsService.Object,
            _voiceOtpService.Object,
            _templateService.Object,
            _redis.Object,
            _tokenBlacklist.Object,
            _identityVendor.Object,
            _dbContext,
            sessionCache,
            Mock.Of<UserConnectionTracker>(),
            Mock.Of<Microsoft.Extensions.Configuration.IConfiguration>(),
            ninHashing,
            _logger.Object);

    // ── Register ───────────────────────────────────────────────────────────

    [Fact]
    public async Task RegisterAsync_WithoutConsent_ReturnsFailure()
    {
        var emptyUsers = new TestAsyncEnumerable<ApplicationUser>(new List<ApplicationUser>());
        _userManager.Setup(x => x.Users).Returns(() => emptyUsers);

        var command = new RegisterCommand("12345678901", ConsentToNinVerification: false, ContractVersion: "v1.0");
        var result = await _authService.RegisterAsync(command);

        Assert.True(result.IsFailure);
        Assert.Contains("consent", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RegisterAsync_WithoutContractVersion_ReturnsFailure()
    {
        var emptyUsers = new TestAsyncEnumerable<ApplicationUser>(new List<ApplicationUser>());
        _userManager.Setup(x => x.Users).Returns(() => emptyUsers);

        var result = await _authService.RegisterAsync(
            new RegisterCommand("12345678901", ConsentToNinVerification: true));

        Assert.True(result.IsFailure);
        Assert.Contains("Acceptance and Usage Contract", result.Error);
    }

    [Fact]
    public async Task RegisterAsync_WhenNinAlreadyExists_ReturnsFailure()
    {
        // UserManager.Users must support async queries (RegisterAsync queries Users.FirstOrDefaultAsync by NIN)
        var ninHash = _ninHashing.Hash("12345678901");
        var existingUser = new ApplicationUser
        {
            UserName = "existing@test.com",
            Email = "existing@test.com",
            NinHash = ninHash,
            PasswordHash = "hash" // not abandoned
        };
        var userList = new List<ApplicationUser> { existingUser };
        var queryable = new TestAsyncEnumerable<ApplicationUser>(userList);
        _userManager.Setup(x => x.Users).Returns(() => queryable);

        var command = new RegisterCommand("12345678901", ConsentToNinVerification: true, ContractVersion: "v1.0");
        var result = await _authService.RegisterAsync(command);

        Assert.True(result.IsFailure);
        Assert.Equal("This NIN is already registered on another account", result.Error);
    }

    [Fact]
    public async Task RegisterAsync_WhenNinHashingUnconfigured_ReturnsFailure()
    {
        var config = new Mock<IConfiguration>();
        config.Setup(c => c[NinHashingService.ConfigKey]).Returns((string?)null);
        var sessionCache = new Mock<RedisSessionCacheService>(
            _redis.Object, _dbContext, Mock.Of<ILogger<RedisSessionCacheService>>()).Object;
        var service = CreateAuthService(new NinHashingService(config.Object), sessionCache);

        var result = await service.RegisterAsync(
            new RegisterCommand("12345678901", ConsentToNinVerification: true, ContractVersion: "v1.0"));

        Assert.True(result.IsFailure);
        Assert.Contains("temporarily unavailable", result.Error);
    }

    [Fact]
    public async Task RegisterAsync_WithInvalidNin_ReturnsFailure()
    {
        var emptyUsers = new TestAsyncEnumerable<ApplicationUser>(new List<ApplicationUser>());
        _userManager.Setup(x => x.Users).Returns(() => emptyUsers);

        var command = new RegisterCommand("12345ABCDE1", ConsentToNinVerification: true, ContractVersion: "v1.0");
        var result = await _authService.RegisterAsync(command);

        Assert.True(result.IsFailure);
        Assert.Equal("NIN must be exactly 11 digits.", result.Error);
    }

    [Fact]
    public async Task RegisterAsync_WhenValid_ReturnsRegistrationToken()
    {
        // RegisterAsync queries _userManager.Users.FirstOrDefaultAsync by NIN first — must support async
        var emptyUsers = new TestAsyncEnumerable<ApplicationUser>(new List<ApplicationUser>());
        _userManager.Setup(x => x.Users).Returns(() => emptyUsers);
        _userManager.Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>()))
                    .Callback<ApplicationUser>(user => _dbContext.Users.Add(user))
                    .ReturnsAsync(IdentityResult.Success);
        _userManager.Setup(x => x.UpdateAsync(It.IsAny<ApplicationUser>()))
                    .ReturnsAsync(IdentityResult.Success);
        _redisDb.Setup(x => x.StringSetAsync(It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<TimeSpan>(), It.IsAny<bool>(), It.IsAny<When>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);

        var command = new RegisterCommand("12345678901", ConsentToNinVerification: true, ContractVersion: "v1.0");
        var result = await _authService.RegisterAsync(command);

        Assert.True(result.IsSuccess);
        Assert.False(string.IsNullOrEmpty(result.Value!.RegistrationToken)); // Returns a registration token

        var user = _dbContext.Users.Single();
        Assert.Equal("v1.0", user.AcceptedContractVersion);
        Assert.NotNull(user.ContractAcceptedAtUtc);
        Assert.NotNull(user.NinHash);
        Assert.Equal(64, user.NinHash.Length);
        Assert.NotEqual("12345678901", user.NinHash);
        var acceptance = _dbContext.ConsentAcceptances.Single();
        Assert.Equal(user.Id, acceptance.UserId);
        Assert.Equal("v1.0", acceptance.ContractVersion);
    }

    // ── Login ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task LoginAsync_WhenUserNotFound_ReturnsFailure()
    {
        _userManager.Setup(x => x.FindByEmailAsync("unknown@test.com"))
                    .ReturnsAsync((ApplicationUser?)null);
        // LoginAsync falls through to Users.FirstOrDefaultAsync — must support async queries
        var emptyUsers = new TestAsyncEnumerable<ApplicationUser>(new List<ApplicationUser>());
        _userManager.Setup(x => x.Users).Returns(() => emptyUsers);

        var command = new LoginCommand("unknown@test.com", "Pass123!");
        var result = await _authService.LoginAsync(command);

        Assert.True(result.IsFailure);
        Assert.Equal("Invalid login or password", result.Error);
    }

    [Fact]
    public async Task LoginAsync_WhenPasswordInvalid_ReturnsFailure()
    {
        var user = new ApplicationUser { Email = "test@test.com" };
        _userManager.Setup(x => x.FindByEmailAsync("test@test.com"))
                    .ReturnsAsync(user);
        _signInManager.Setup(x => x.CheckPasswordSignInAsync(user, "wrong", false))
                      .ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Failed);

        var command = new LoginCommand("test@test.com", "wrong");
        var result = await _authService.LoginAsync(command);

        Assert.True(result.IsFailure);
        Assert.Equal("Invalid login or password", result.Error);
    }

    [Fact]
    public async Task LoginAsync_WhenValid_ReturnsTokens()
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = "test@test.com",
            FirstName = "John",
            LastName = "Doe"
        };

        _userManager.Setup(x => x.FindByEmailAsync("test@test.com"))
                    .ReturnsAsync(user);
        _signInManager.Setup(x => x.CheckPasswordSignInAsync(user, "Pass123!", false))
                      .ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Success);
        _userManager.Setup(x => x.UpdateAsync(user))
                    .ReturnsAsync(IdentityResult.Success);
        _userManager.Setup(x => x.GetRolesAsync(user))
                    .ReturnsAsync(new List<string> { "Buyer" });
        _jwtService.Setup(x => x.GenerateAccessTokenAsync(user, "Buyer"))
                   .ReturnsAsync(("access-token", DateTime.UtcNow.AddHours(1)));
        _jwtService.Setup(x => x.GenerateRefreshToken())
                   .Returns("refresh-token");
        _redisDb.Setup(x => x.StringSetAsync(It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<TimeSpan>(), It.IsAny<bool>(), It.IsAny<When>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);

        var command = new LoginCommand("test@test.com", "Pass123!");
        var result = await _authService.LoginAsync(command);

        Assert.True(result.IsSuccess);
        Assert.Equal("access-token", result.Value!.AccessToken);
    }

    [Fact]
    public async Task LoginAsync_WhenValid_ClearsUserBlacklist()
    {
        // Regression: RevokeAllUserTokensAsync (admin revoke-tokens, device clear,
        // refresh-reuse detection) stores a 7-day blacklist:user:{id} entry to kill
        // EXISTING tokens — "the user will need to log in again". A successful login
        // must clear it, or every freshly-minted token keeps being rejected by the
        // JWT middleware for the full TTL (which surfaced on mobile as a verified
        // user being rendered "Incomplete" because profile/KYC calls all 401'd).
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = "test@test.com",
            FirstName = "John",
            LastName = "Doe"
        };

        _userManager.Setup(x => x.FindByEmailAsync("test@test.com"))
                    .ReturnsAsync(user);
        _signInManager.Setup(x => x.CheckPasswordSignInAsync(user, "Pass123!", false))
                      .ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Success);
        _userManager.Setup(x => x.UpdateAsync(user))
                    .ReturnsAsync(IdentityResult.Success);
        _userManager.Setup(x => x.GetRolesAsync(user))
                    .ReturnsAsync(new List<string> { "Buyer" });
        _jwtService.Setup(x => x.GenerateAccessTokenAsync(user, "Buyer"))
                   .ReturnsAsync(("access-token", DateTime.UtcNow.AddHours(1)));
        _jwtService.Setup(x => x.GenerateRefreshToken())
                   .Returns("refresh-token");
        _redisDb.Setup(x => x.StringSetAsync(It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<TimeSpan>(), It.IsAny<bool>(), It.IsAny<When>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);

        var result = await _authService.LoginAsync(new LoginCommand("test@test.com", "Pass123!"));

        Assert.True(result.IsSuccess);
        // The stale user-level blacklist must be lifted for the fresh token to pass
        // the JWT middleware's IsUserBlacklistedAsync check.
        _tokenBlacklist.Verify(x => x.ClearUserBlacklistAsync(user.Id), Times.Once);
    }

    [Fact]
    public async Task LoginAsync_WhenPasswordInvalid_DoesNotClearUserBlacklist()
    {
        // The blacklist must only be lifted after CREDENTIALS are verified — a
        // failed login must not clear a revocation marker (e.g. refresh-reuse).
        var user = new ApplicationUser { Id = Guid.NewGuid(), Email = "test@test.com" };
        _userManager.Setup(x => x.FindByEmailAsync("test@test.com"))
                    .ReturnsAsync(user);
        _signInManager.Setup(x => x.CheckPasswordSignInAsync(user, "wrong", false))
                      .ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Failed);

        var result = await _authService.LoginAsync(new LoginCommand("test@test.com", "wrong"));

        Assert.True(result.IsFailure);
        _tokenBlacklist.Verify(x => x.ClearUserBlacklistAsync(It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task LoginAsync_WhenDeviceMismatch_DoesNotClearUserBlacklist()
    {
        // Device binding is a second authentication factor: a wrong device must
        // NOT lift a revocation marker — only verified credentials + the registered
        // device may (a stolen session must not self-heal the user blacklist).
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = "test@test.com",
            DeviceId = "registered-device"
        };
        _userManager.Setup(x => x.FindByEmailAsync("test@test.com"))
                    .ReturnsAsync(user);
        _signInManager.Setup(x => x.CheckPasswordSignInAsync(user, "Pass123!", false))
                      .ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Success);

        var result = await _authService.LoginAsync(
            new LoginCommand("test@test.com", "Pass123!", "other-device"));

        Assert.True(result.IsFailure);
        _tokenBlacklist.Verify(x => x.ClearUserBlacklistAsync(It.IsAny<Guid>()), Times.Never);
    }

    [Fact]
    public async Task LoginAsync_StoresTheRealTokenJti_OnTheSession()
    {
        // Regression: CreateSessionAsync previously stored a RANDOM Guid as
        // session.CurrentJti instead of the access token's actual jti, so the
        // per-request session check and admin jti-blacklisting could never match
        // a real token (revocation had no effect on live access tokens).
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = "test@test.com",
            FirstName = "John",
            LastName = "Doe"
        };

        var jti = Guid.NewGuid().ToString("N");
        var realToken = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "test",
            audience: "test",
            claims: new[] { new Claim(JwtRegisteredClaimNames.Jti, jti) },
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes("test-secret-key-32-bytes-minimum!")),
                SecurityAlgorithms.HmacSha256)));

        _userManager.Setup(x => x.FindByEmailAsync("test@test.com"))
                    .ReturnsAsync(user);
        _signInManager.Setup(x => x.CheckPasswordSignInAsync(user, "Pass123!", false))
                      .ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Success);
        _userManager.Setup(x => x.UpdateAsync(user))
                    .ReturnsAsync(IdentityResult.Success);
        _userManager.Setup(x => x.GetRolesAsync(user))
                    .ReturnsAsync(new List<string> { "Buyer" });
        _jwtService.Setup(x => x.GenerateAccessTokenAsync(user, "Buyer"))
                   .ReturnsAsync((realToken, DateTime.UtcNow.AddHours(1)));
        _jwtService.Setup(x => x.GenerateRefreshToken())
                   .Returns("refresh-token");
        _redisDb.Setup(x => x.StringSetAsync(It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<TimeSpan>(), It.IsAny<bool>(), It.IsAny<When>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);

        var result = await _authService.LoginAsync(new LoginCommand("test@test.com", "Pass123!"));

        Assert.True(result.IsSuccess);
        var session = _dbContext.UserSessions.FirstOrDefault(s => s.UserId == user.Id);
        Assert.NotNull(session);
        // The stored jti must equal the jti inside the token the user received
        Assert.Equal(jti, session!.CurrentJti);
        // A real jti parsed cleanly — the session is NOT legacy-flagged
        Assert.False(session.CurrentJtiLegacy);
    }

    [Fact]
    public async Task LoginAsync_WhenJtiUnparseable_FlagsSessionLegacy()
    {
        // F3: when the token's jti cannot be extracted, the session is marked
        // CurrentJtiLegacy so the admin Sessions view can surface it (and the
        // per-request self-heal clears it as soon as a real jti proves valid).
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = "test@test.com",
            FirstName = "John",
            LastName = "Doe"
        };

        _userManager.Setup(x => x.FindByEmailAsync("test@test.com"))
                    .ReturnsAsync(user);
        _signInManager.Setup(x => x.CheckPasswordSignInAsync(user, "Pass123!", false))
                      .ReturnsAsync(Microsoft.AspNetCore.Identity.SignInResult.Success);
        _userManager.Setup(x => x.UpdateAsync(user))
                    .ReturnsAsync(IdentityResult.Success);
        _userManager.Setup(x => x.GetRolesAsync(user))
                    .ReturnsAsync(new List<string> { "Buyer" });
        _jwtService.Setup(x => x.GenerateAccessTokenAsync(user, "Buyer"))
                   .ReturnsAsync(("not-a-jwt-token", DateTime.UtcNow.AddHours(1)));
        _jwtService.Setup(x => x.GenerateRefreshToken())
                   .Returns("refresh-token");
        _redisDb.Setup(x => x.StringSetAsync(It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<TimeSpan>(), It.IsAny<bool>(), It.IsAny<When>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);

        var result = await _authService.LoginAsync(new LoginCommand("test@test.com", "Pass123!"));

        Assert.True(result.IsSuccess);
        var session = _dbContext.UserSessions.FirstOrDefault(s => s.UserId == user.Id);
        Assert.NotNull(session);
        Assert.True(session!.CurrentJtiLegacy);
    }

    // ── Refresh Token ──────────────────────────────────────────────────────

    [Fact]
    public async Task RefreshTokenAsync_WhenTokenInvalid_ReturnsFailure()
    {
        _redisDb.Setup(x => x.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(RedisValue.Null);

        var command = new RefreshTokenCommand("invalid-token");
        var result = await _authService.RefreshTokenAsync(command);

        Assert.True(result.IsFailure);
        Assert.Equal("Invalid or expired refresh token", result.Error);
    }

    [Fact]
    public async Task RefreshTokenAsync_PreservesSessionActiveRole()
    {
        // Regression: a user who switched to Seller view must get a refreshed JWT
        // with the Seller active role — NOT silently demoted to Buyer (which caused
        // 403 "Access denied. Required role: Seller" after the 401 auto-refresh).
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = "test@test.com",
            FirstName = "John",
            LastName = "Doe"
        };

        var familyId = Guid.NewGuid().ToString("N")[..16];
        var jti = Guid.NewGuid().ToString("N");
        // RefreshTokenAsync matches the session by SHA-256 hash of the presented refresh token
        var refreshHash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("refresh-token")))
            .ToLowerInvariant();

        // Seed an ACTIVE session whose ActiveRole is Seller (as SwitchRoleAsync creates)
        _dbContext.UserSessions.Add(new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Status = "Active",
            ActiveRole = "Seller",
            CurrentJti = jti,
            RefreshTokenFamilyId = familyId,
            RefreshTokenHash = refreshHash,
            RefreshTokenVersion = 1,
            LastActivityAt = DateTime.UtcNow,
        });
        await _dbContext.SaveChangesAsync();

        _userManager.Setup(x => x.FindByIdAsync(user.Id.ToString()))
                    .ReturnsAsync(user);
        _userManager.Setup(x => x.GetRolesAsync(user))
                    .ReturnsAsync(new List<string> { "Buyer", "Seller" }); // FirstOrDefault would be Buyer!
        _jwtService.Setup(x => x.GenerateAccessTokenAsync(user, "Seller"))
                   .ReturnsAsync(("seller-access-token", DateTime.UtcNow.AddHours(1)));
        _jwtService.Setup(x => x.GenerateRefreshToken())
                   .Returns("new-refresh-token");
        // `refresh:{token}` → user id; reuse-check and other keys → empty
        _redisDb.Setup(x => x.StringGetAsync("refresh:refresh-token", It.IsAny<CommandFlags>()))
                .ReturnsAsync(new RedisValue(user.Id.ToString()));
        _redisDb.Setup(x => x.StringGetAsync(It.Is<RedisKey>(k => !k.ToString().StartsWith("refresh:")), It.IsAny<CommandFlags>()))
                .ReturnsAsync(RedisValue.Null);
        _redisDb.Setup(x => x.StringGetAsync(It.Is<RedisKey>(k => k.ToString().StartsWith("refresh_used:")), It.IsAny<CommandFlags>()))
                .ReturnsAsync(RedisValue.Null);
        _redisDb.Setup(x => x.StringSetAsync(It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<TimeSpan>(), It.IsAny<bool>(), It.IsAny<When>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);

        var command = new RefreshTokenCommand("refresh-token");
        var result = await _authService.RefreshTokenAsync(command);

        Assert.True(result.IsSuccess);
        Assert.Equal("seller-access-token", result.Value!.AccessToken);

        // The session's active role was honored instead of roles.FirstOrDefault() (Buyer)
        _jwtService.Verify(x => x.GenerateAccessTokenAsync(user, "Seller"), Times.Once);
    }

    // ── My Sessions (user-facing) ──────────────────────────────────────────

    [Fact]
    public async Task GetUserSessionsAsync_ReturnsUsersOwnSessions_ActiveFirst()
    {
        var user = new ApplicationUser { Id = Guid.NewGuid(), Email = "test@test.com" };
        var other = new ApplicationUser { Id = Guid.NewGuid(), Email = "other@test.com" };
        _dbContext.UserSessions.AddRange(
            new UserSession { Id = Guid.NewGuid(), UserId = user.Id, Status = "Revoked", DeviceLabel = "Old phone", CreatedAt = DateTime.UtcNow.AddDays(-5) },
            new UserSession { Id = Guid.NewGuid(), UserId = user.Id, Status = "Active", DeviceLabel = "Chrome", CreatedAt = DateTime.UtcNow.AddDays(-1) },
            new UserSession { Id = Guid.NewGuid(), UserId = other.Id, Status = "Active", DeviceLabel = "Someone else" });
        await _dbContext.SaveChangesAsync();

        var sessions = await _authService.GetUserSessionsAsync(user.Id);

        // Only the caller's own sessions, Active first
        Assert.Equal(2, sessions.Count);
        Assert.Equal("Active", sessions[0].Status);
        Assert.Equal("Revoked", sessions[1].Status);
        Assert.DoesNotContain(sessions, s => s.UserId == other.Id);
    }

    [Fact]
    public async Task RevokeSessionAsync_RejectsCurrentSession()
    {
        var user = new ApplicationUser { Id = Guid.NewGuid(), Email = "test@test.com" };
        var jti = Guid.NewGuid().ToString("N");
        var sessionId = Guid.NewGuid();
        _dbContext.UserSessions.Add(new UserSession
        {
            Id = sessionId, UserId = user.Id, Status = "Active", CurrentJti = jti
        });
        await _dbContext.SaveChangesAsync();

        var result = await _authService.RevokeSessionAsync(
            user.Id, sessionId, jti, DateTime.UtcNow.AddHours(1));

        Assert.True(result.IsFailure);
        Assert.Contains("currently using", result.Error);
        Assert.Equal("Active", _dbContext.UserSessions.First().Status); // untouched
    }

    [Fact]
    public async Task RevokeSessionAsync_RejectsSessionNotOwned()
    {
        var user = new ApplicationUser { Id = Guid.NewGuid(), Email = "test@test.com" };
        var other = new ApplicationUser { Id = Guid.NewGuid(), Email = "other@test.com" };
        var otherSessionId = Guid.NewGuid();
        _dbContext.UserSessions.Add(new UserSession
        {
            Id = otherSessionId, UserId = other.Id, Status = "Active",
            CurrentJti = Guid.NewGuid().ToString("N")
        });
        await _dbContext.SaveChangesAsync();

        var result = await _authService.RevokeSessionAsync(
            user.Id, otherSessionId, Guid.NewGuid().ToString("N"), DateTime.UtcNow.AddHours(1));

        Assert.True(result.IsFailure);
        Assert.Equal("Session not found", result.Error);
        Assert.Equal("Active", _dbContext.UserSessions.First().Status); // untouched
    }

    [Fact]
    public async Task RevokeSessionAsync_RejectsAlreadyInactive()
    {
        var user = new ApplicationUser { Id = Guid.NewGuid(), Email = "test@test.com" };
        var sessionId = Guid.NewGuid();
        _dbContext.UserSessions.Add(new UserSession
        {
            Id = sessionId, UserId = user.Id, Status = "ExpiredIdle",
            CurrentJti = Guid.NewGuid().ToString("N")
        });
        await _dbContext.SaveChangesAsync();

        var result = await _authService.RevokeSessionAsync(
            user.Id, sessionId, Guid.NewGuid().ToString("N"), DateTime.UtcNow.AddHours(1));

        Assert.True(result.IsFailure);
        Assert.Contains("already", result.Error);
    }

    [Fact]
    public async Task RevokeSessionAsync_RevokesAndCleansCacheAndBlacklists()
    {
        var user = new ApplicationUser { Id = Guid.NewGuid(), Email = "test@test.com" };
        var targetJti = Guid.NewGuid().ToString("N");
        var currentJti = Guid.NewGuid().ToString("N");
        var sessionId = Guid.NewGuid();
        _dbContext.UserSessions.Add(new UserSession
        {
            Id = sessionId, UserId = user.Id, Status = "Active",
            DeviceLabel = "Old phone", CurrentJti = targetJti,
            AbsoluteExpiresAt = DateTime.UtcNow.AddDays(2)
        });
        await _dbContext.SaveChangesAsync();

        _redisDb.Setup(x => x.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);
        _redisDb.Setup(x => x.SetRemoveAsync(It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);
        _tokenBlacklist.Setup(x => x.BlacklistJwtAsync(It.IsAny<string>(), It.IsAny<TimeSpan>()))
                       .Returns(Task.CompletedTask);

        var result = await _authService.RevokeSessionAsync(
            user.Id, sessionId, currentJti, DateTime.UtcNow.AddHours(1));

        Assert.True(result.IsSuccess);

        // DB authoritative revoke + REVOKED audit event
        var session = _dbContext.UserSessions.First(s => s.Id == sessionId);
        Assert.Equal("Revoked", session.Status);
        Assert.Equal("USER", session.RevokedBy);
        Assert.Contains("My Sessions", session.RevocationReason!);
        Assert.Contains(_dbContext.SessionEventLogs,
            e => e.SessionId == sessionId && e.EventType == "REVOKED");

        // Redis jti reverse index dropped + jti blacklisted (belt-and-suspenders)
        _redisDb.Verify(x => x.KeyDeleteAsync(
            $"jti:{targetJti}", It.IsAny<CommandFlags>()), Times.Once);
        _tokenBlacklist.Verify(x => x.BlacklistJwtAsync(
            targetJti, It.IsAny<TimeSpan>()), Times.Once);
    }

    // ── Sign-out: revoke by refresh token ────────────────────────────────

    private static string HashRefreshToken(string token) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(token)))
        .ToLowerInvariant();

    [Fact]
    public async Task RevokeRefreshTokenAsync_RevokesOwningSessionAndDropsRedisHandles()
    {
        // The mobile Sign Out calls this with only the refresh token in hand — and it
        // calls it for the CURRENT session, which RevokeSessionAsync deliberately refuses.
        // Regression guard for the client-facing /api/v1/auth/revoke contract.
        var user = new ApplicationUser { Id = Guid.NewGuid(), Email = "test@test.com" };
        const string refreshToken = "sign-out-refresh-token";
        var jti = Guid.NewGuid().ToString("N");
        var sessionId = Guid.NewGuid();

        _dbContext.UserSessions.Add(new UserSession
        {
            Id = sessionId,
            UserId = user.Id,
            Status = "Active",
            CurrentJti = jti,
            RefreshTokenHash = HashRefreshToken(refreshToken),
            AbsoluteExpiresAt = DateTime.UtcNow.AddDays(5),
        });
        await _dbContext.SaveChangesAsync();

        _redisDb.Setup(x => x.StringGetAsync($"refresh:{refreshToken}", It.IsAny<CommandFlags>()))
                .ReturnsAsync(user.Id.ToString());
        _redisDb.Setup(x => x.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);
        _redisDb.Setup(x => x.SetRemoveAsync(It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);
        _tokenBlacklist.Setup(x => x.BlacklistJwtAsync(It.IsAny<string>(), It.IsAny<TimeSpan>()))
                       .Returns(Task.CompletedTask);

        var result = await _authService.RevokeRefreshTokenAsync(refreshToken);

        Assert.True(result.IsSuccess);

        var session = _dbContext.UserSessions.First(s => s.Id == sessionId);
        Assert.Equal("Revoked", session.Status);
        Assert.Equal("USER", session.RevokedBy);
        Assert.Contains("signed out", session.RevocationReason!);
        Assert.Contains(_dbContext.SessionEventLogs,
            e => e.SessionId == sessionId && e.EventType == "REVOKED");

        // The refresh handle must be gone from BOTH Redis indexes, or the token stays
        // exchangeable for a fresh access token for the rest of its 7-day TTL.
        _redisDb.Verify(x => x.KeyDeleteAsync(
            $"refresh:{refreshToken}", It.IsAny<CommandFlags>()), Times.Once);
        _redisDb.Verify(x => x.SetRemoveAsync(
            $"user_tokens:{user.Id}", refreshToken, It.IsAny<CommandFlags>()), Times.Once);

        // The access token minted from that session dies with it.
        _tokenBlacklist.Verify(x => x.BlacklistJwtAsync(jti, It.IsAny<TimeSpan>()), Times.Once);
    }

    [Fact]
    public async Task RevokeRefreshTokenAsync_UnknownToken_IsIdempotentSuccess()
    {
        // Sign Out must never fail the client: a token already expired/rotated server-side
        // is the expected case on an auth-expired logout. A failure would also leak, via
        // response code, whether an arbitrary refresh token is still live.
        _redisDb.Setup(x => x.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(RedisValue.Null);
        _redisDb.Setup(x => x.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);

        var result = await _authService.RevokeRefreshTokenAsync("never-issued-token");

        Assert.True(result.IsSuccess);
        Assert.Empty(_dbContext.UserSessions);
    }

    [Fact]
    public async Task RevokeRefreshTokenAsync_SessionAlreadyRevoked_StillClearsRedisHandle()
    {
        // Redis and the session table can disagree (session revoked by an admin, or by
        // logout-all) — the orphaned refresh:{token} key must still be dropped.
        var user = new ApplicationUser { Id = Guid.NewGuid(), Email = "test@test.com" };
        const string refreshToken = "orphaned-refresh-token";

        _dbContext.UserSessions.Add(new UserSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            Status = "Revoked",
            CurrentJti = Guid.NewGuid().ToString("N"),
            RefreshTokenHash = HashRefreshToken(refreshToken),
        });
        await _dbContext.SaveChangesAsync();

        _redisDb.Setup(x => x.StringGetAsync($"refresh:{refreshToken}", It.IsAny<CommandFlags>()))
                .ReturnsAsync(user.Id.ToString());
        _redisDb.Setup(x => x.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);
        _redisDb.Setup(x => x.SetRemoveAsync(It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);

        var result = await _authService.RevokeRefreshTokenAsync(refreshToken);

        Assert.True(result.IsSuccess);
        _redisDb.Verify(x => x.KeyDeleteAsync(
            $"refresh:{refreshToken}", It.IsAny<CommandFlags>()), Times.Once);
        // Already-revoked row is left alone (no second REVOKED audit event).
        Assert.DoesNotContain(_dbContext.SessionEventLogs, e => e.EventType == "REVOKED");
    }

    [Fact]
    public async Task RefreshTokenAsync_RepointsRedisIndexesAndClearsLegacyFlag()
    {
        // F2/F3 regression: after rotation the Redis session cache + jti reverse index
        // must be rebuilt with the NEW token's jti (so the old token's jti can no longer
        // pass the per-request session check), and a legacy session whose jti couldn't
        // previously be matched must have its flag cleared once a real jti is stored.
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = "test@test.com",
            FirstName = "John",
            LastName = "Doe"
        };

        var oldJti = Guid.NewGuid().ToString("N");
        var newJti = Guid.NewGuid().ToString("N");
        var realToken = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "test",
            audience: "test",
            claims: new[] { new Claim(JwtRegisteredClaimNames.Jti, newJti) },
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes("test-secret-key-32-bytes-minimum!")),
                SecurityAlgorithms.HmacSha256)));

        var refreshHash = Convert.ToHexString(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("refresh-token")))
            .ToLowerInvariant();
        var sessionId = Guid.NewGuid();
        _dbContext.UserSessions.Add(new UserSession
        {
            Id = sessionId,
            UserId = user.Id,
            Status = "Active",
            ActiveRole = "Buyer",
            CurrentJti = oldJti,
            CurrentJtiLegacy = true, // pre-fix legacy session
            RefreshTokenHash = refreshHash,
            RefreshTokenVersion = 1,
            LastActivityAt = DateTime.UtcNow,
        });
        await _dbContext.SaveChangesAsync();

        _userManager.Setup(x => x.FindByIdAsync(user.Id.ToString()))
                    .ReturnsAsync(user);
        _userManager.Setup(x => x.GetRolesAsync(user))
                    .ReturnsAsync(new List<string> { "Buyer" });
        _jwtService.Setup(x => x.GenerateAccessTokenAsync(user, "Buyer"))
                   .ReturnsAsync((realToken, DateTime.UtcNow.AddHours(1)));
        _jwtService.Setup(x => x.GenerateRefreshToken())
                   .Returns("new-refresh-token");
        _redisDb.Setup(x => x.StringGetAsync("refresh:refresh-token", It.IsAny<CommandFlags>()))
                .ReturnsAsync(new RedisValue(user.Id.ToString()));
        _redisDb.Setup(x => x.StringGetAsync(It.Is<RedisKey>(k => k.ToString().StartsWith("refresh_used:")), It.IsAny<CommandFlags>()))
                .ReturnsAsync(RedisValue.Null);
        _redisDb.Setup(x => x.StringGetAsync(It.Is<RedisKey>(k => !k.ToString().StartsWith("refresh:")), It.IsAny<CommandFlags>()))
                .ReturnsAsync(RedisValue.Null);
        _redisDb.Setup(x => x.StringSetAsync(It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<TimeSpan>(), It.IsAny<bool>(), It.IsAny<When>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);
        _redisDb.Setup(x => x.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);

        var result = await _authService.RefreshTokenAsync(new RefreshTokenCommand("refresh-token"));

        Assert.True(result.IsSuccess);

        // F3: the session now stores the refreshed token's REAL jti with the flag cleared
        var session = _dbContext.UserSessions.First(s => s.UserId == user.Id);
        Assert.Equal(newJti, session.CurrentJti);
        Assert.False(session.CurrentJtiLegacy);

        // F2: the Redis indexes were repointed — new jti reverse index written,
        // old jti reverse index deleted, session entry re-cached with the new jti.
        // (A 3-arg StringSetAsync call binds to the StackExchange.Redis 3.x overload
        // — key, value, Expiration expiry, ValueCondition when, CommandFlags flags.)
        _redisDb.Verify(x => x.StringSetAsync(
            $"jti:{newJti}", It.IsAny<RedisValue>(), It.IsAny<Expiration>(),
            It.IsAny<ValueCondition>(), It.IsAny<CommandFlags>()), Times.Once);
        _redisDb.Verify(x => x.KeyDeleteAsync(
            $"jti:{oldJti}", It.IsAny<CommandFlags>()), Times.Once);
        _redisDb.Verify(x => x.StringSetAsync(
            $"session:{sessionId:N}", It.IsAny<RedisValue>(), It.IsAny<Expiration>(),
            It.IsAny<ValueCondition>(), It.IsAny<CommandFlags>()), Times.AtLeastOnce);
    }

    // ── Verify Email ───────────────────────────────────────────────────────

    [Fact]
    public async Task VerifyEmailAsync_WhenOtpInvalid_ReturnsFailure()
    {
        _otpService.Setup(x => x.ValidateOtpAsync(It.IsAny<string>(), "wrong"))
                   .ReturnsAsync(false);

        var command = new VerifyEmailCommand("test@test.com", "wrong");
        var result = await _authService.VerifyEmailAsync(command);

        Assert.True(result.IsFailure);
        Assert.Equal("Invalid or expired OTP", result.Error);
    }

    [Fact]
    public async Task VerifyEmailAsync_WhenValid_MarksEmailVerified()
    {
        var user = new ApplicationUser { Id = Guid.NewGuid(), Email = "test@test.com" };
        _otpService.Setup(x => x.ValidateOtpAsync("verify_email:test@test.com", "123456"))
                   .ReturnsAsync(true);
        _userManager.Setup(x => x.FindByEmailAsync("test@test.com"))
                    .ReturnsAsync(user);
        _userManager.Setup(x => x.UpdateAsync(user))
                    .ReturnsAsync(IdentityResult.Success);

        var command = new VerifyEmailCommand("test@test.com", "123456");
        var result = await _authService.VerifyEmailAsync(command);

        Assert.True(result.IsSuccess);
        Assert.True(user.EmailVerified);
    }

    // ── Verify Phone ───────────────────────────────────────────────────────

    [Fact]
    public async Task VerifyPhoneAsync_WhenOtpInvalid_ReturnsFailure()
    {
        _otpService.Setup(x => x.ValidateOtpAsync(It.IsAny<string>(), "wrong"))
                   .ReturnsAsync(false);

        var command = new VerifyPhoneCommand("+2348012345678", "wrong");
        var result = await _authService.VerifyPhoneAsync(command);

        Assert.True(result.IsFailure);
        Assert.Equal("Invalid or expired OTP", result.Error);
    }

    // ── Forgot Password ────────────────────────────────────────────────────

    [Fact]
    public async Task ForgotPasswordAsync_ForNonExistentEmail_ReturnsSuccess()
    {
        _userManager.Setup(x => x.FindByEmailAsync("unknown@test.com"))
                    .ReturnsAsync((ApplicationUser?)null);

        var command = new ForgotPasswordCommand("unknown@test.com");
        var result = await _authService.ForgotPasswordAsync(command);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task ForgotPasswordAsync_ForExistingEmail_StoresResetToken()
    {
        var user = new ApplicationUser
        {
            Email = "test@test.com",
            FirstName = "John",
            PhoneNumber = "+2348012345678"
        };

        _userManager.Setup(x => x.FindByEmailAsync("test@test.com"))
                    .ReturnsAsync(user);
        _userManager.Setup(x => x.GeneratePasswordResetTokenAsync(user))
                    .ReturnsAsync("reset-token-123");
        _redisDb.Setup(x => x.StringSetAsync(
                It.IsAny<RedisKey>(), It.IsAny<RedisValue>(),
                It.IsAny<TimeSpan>(), It.IsAny<bool>(),
                It.IsAny<When>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync(true);

        var command = new ForgotPasswordCommand("test@test.com");
        var result = await _authService.ForgotPasswordAsync(command);

        Assert.True(result.IsSuccess);
        _emailService.Verify(x => x.SendTemplatedEmailAsync(
            "test@test.com", "password-reset",
            It.Is<IReadOnlyDictionary<string, string>>(d =>
                d["USER_NAME"] == "John" && d["RESET_CODE"] == "reset-token-123"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── Reset Password ─────────────────────────────────────────────────────

    [Fact]
    public async Task ResetPasswordAsync_WhenUserNotFound_ReturnsFailure()
    {
        _userManager.Setup(x => x.FindByEmailAsync("unknown@test.com"))
                    .ReturnsAsync((ApplicationUser?)null);

        var command = new ResetPasswordCommand("unknown@test.com", "code", "NewPass1234!ab");
        var result = await _authService.ResetPasswordAsync(command);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task ResetPasswordAsync_WhenTokenInvalid_ReturnsFailure()
    {
        var user = new ApplicationUser { Email = "test@test.com" };
        _userManager.Setup(x => x.FindByEmailAsync("test@test.com"))
                    .ReturnsAsync(user);
        // Password reset now uses a UUID key — invalid code means no Redis entry
        _redisDb.Setup(x => x.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(RedisValue.Null);

        var command = new ResetPasswordCommand("test@test.com", "invalid-code", "NewPass1234!ab");
        var result = await _authService.ResetPasswordAsync(command);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task ResetPasswordAsync_WhenValid_ResetsPassword()
    {
        var user = new ApplicationUser { Email = "test@test.com" };
        _userManager.Setup(x => x.FindByEmailAsync("test@test.com"))
                    .ReturnsAsync(user);
        // Password reset now uses a UUID key (ResetCode) → "email|resetToken" in Redis
        var resetKey = Guid.NewGuid().ToString("N");
        _redisDb.Setup(x => x.StringGetAsync($"password_reset:{resetKey}", It.IsAny<CommandFlags>()))
                .ReturnsAsync(new RedisValue("test@test.com|valid-token"));
        _userManager.Setup(x => x.ResetPasswordAsync(user, "valid-token", "NewPass1234!ab"))
                    .ReturnsAsync(IdentityResult.Success);
        _redisDb.Setup(x => x.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);

        var command = new ResetPasswordCommand("test@test.com", resetKey, "NewPass1234!ab");
        var result = await _authService.ResetPasswordAsync(command);

        Assert.True(result.IsSuccess);
    }

    // ── Voice OTP ──────────────────────────────────────────────────────────

    [Fact]
    public async Task GenerateAndSendVoiceOtpAsync_GeneratesAndDeliversOtp()
    {
        _otpService.Setup(x => x.GenerateOtpAsync("verify_phone:+2348012345678", It.IsAny<TimeSpan>()))
                   .ReturnsAsync("654321");

        await _authService.GenerateAndSendVoiceOtpAsync("+2348012345678");

        _otpService.Verify(x => x.GenerateOtpAsync("verify_phone:+2348012345678", It.IsAny<TimeSpan>()), Times.Once);
        _voiceOtpService.Verify(x => x.SendVoiceOtpAsync("+2348012345678", "654321", It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── Profile (KYC self-heal) ──────────────────────────────────────────

    [Fact]
    public async Task GetProfileAsync_WhenKycComponentsComplete_ReportsVerifiedAndPersistsStaleStatus()
    {
        // Regression: a user who completed KYC (BVN verified + payout bank account)
        // but whose stored KYCStatus lags behind the component state must be reported
        // as Verified — and the stale status self-healed — so clients never ask a
        // verified user to "complete KYC" again on the next app open.
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = "verified@test.com",
            FirstName = "Jane",
            LastName = "Doe",
            BvnVerified = true,
            BankAccountNumber = "0123456789",
            EscrowIdentityId = "ESC-123",
            KYCStatus = PayGuard.Shared.Enums.KYCStatus.NotSubmitted, // stale
        };

        _userManager.Setup(x => x.FindByIdAsync(user.Id.ToString()))
                    .ReturnsAsync(user);
        _userManager.Setup(x => x.GetRolesAsync(user))
                    .ReturnsAsync(new List<string> { "Buyer", "Seller" });
        _userManager.Setup(x => x.UpdateAsync(user))
                    .ReturnsAsync(IdentityResult.Success);

        var result = await _authService.GetProfileAsync(user.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal("Verified", result.Value!.KYCStatus);
        // Self-heal persisted: the stored status now matches the reported one.
        Assert.Equal(PayGuard.Shared.Enums.KYCStatus.Verified, user.KYCStatus);
        _userManager.Verify(x => x.UpdateAsync(user), Times.Once);
        // The single escrow identity (spec §2.1) is disclosed now that verification is complete.
        Assert.Equal("ESC-123", result.Value.EscrowId);
        Assert.Equal(1, result.Value.CredentialVersion);
    }

    [Fact]
    public async Task GetProfileAsync_WhenKycComponentsIncomplete_KeepsStoredStatusUntouched()
    {
        // A user with partial progress (BVN not yet verified) must keep their
        // stored status — no self-heal write, and no Escrow-ID disclosure.
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = "pending@test.com",
            BvnVerified = false,
            KYCStatus = PayGuard.Shared.Enums.KYCStatus.Pending,
        };

        _userManager.Setup(x => x.FindByIdAsync(user.Id.ToString()))
                    .ReturnsAsync(user);
        _userManager.Setup(x => x.GetRolesAsync(user))
                    .ReturnsAsync(new List<string> { "Buyer" });

        var result = await _authService.GetProfileAsync(user.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal("Pending", result.Value!.KYCStatus);
        Assert.Equal(PayGuard.Shared.Enums.KYCStatus.Pending, user.KYCStatus);
        _userManager.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never);
        Assert.Null(result.Value.EscrowId); // verification incomplete → IDs withheld
    }

    [Fact]
    public async Task GetProfileAsync_WhenComponentsIncompleteButStatusAlreadyVerified_KeepsVerified()
    {
        // Admin-approved accounts can carry Verified without the self-service
        // components; the self-heal must never demote an explicitly granted status.
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            Email = "admin-ok@test.com",
            BvnVerified = false,
            KYCStatus = PayGuard.Shared.Enums.KYCStatus.Verified,
        };

        _userManager.Setup(x => x.FindByIdAsync(user.Id.ToString()))
                    .ReturnsAsync(user);
        _userManager.Setup(x => x.GetRolesAsync(user))
                    .ReturnsAsync(new List<string> { "Buyer" });

        var result = await _authService.GetProfileAsync(user.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal("Verified", result.Value!.KYCStatus);
        _userManager.Verify(x => x.UpdateAsync(It.IsAny<ApplicationUser>()), Times.Never);
    }

    // ── Mock Helpers ───────────────────────────────────────────────────────

    private static Mock<UserManager<ApplicationUser>> MockUserManager()
    {
        var store = new Mock<IUserStore<ApplicationUser>>();
        var options = Mock.Of<IOptions<IdentityOptions>>(o =>
            o.Value == new IdentityOptions
            {
                Lockout = new LockoutOptions { MaxFailedAccessAttempts = 5, DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15), AllowedForNewUsers = true },
                Password = new PasswordOptions { RequiredLength = 8, RequireDigit = true, RequireNonAlphanumeric = true },
                User = new UserOptions { RequireUniqueEmail = true },
                SignIn = new SignInOptions { RequireConfirmedEmail = true }
            });
        var passwordHasher = Mock.Of<IPasswordHasher<ApplicationUser>>();
        var userValidators = new List<IUserValidator<ApplicationUser>> { Mock.Of<IUserValidator<ApplicationUser>>() };
        var passwordValidators = new List<IPasswordValidator<ApplicationUser>> { Mock.Of<IPasswordValidator<ApplicationUser>>() };
        var normalizer = Mock.Of<ILookupNormalizer>(n => n.NormalizeName(It.IsAny<string>()) == null);
        var errors = Mock.Of<IdentityErrorDescriber>();
        var services = Mock.Of<IServiceProvider>();
        var logger = Mock.Of<ILogger<UserManager<ApplicationUser>>>();

        return new Mock<UserManager<ApplicationUser>>(
            store.Object, options, passwordHasher, userValidators, passwordValidators,
            normalizer, errors, services, logger);
    }

    private static Mock<SignInManager<ApplicationUser>> MockSignInManager()
    {
        var userManager = MockUserManager();
        return new Mock<SignInManager<ApplicationUser>>(
            userManager.Object,
            Mock.Of<Microsoft.AspNetCore.Http.IHttpContextAccessor>(),
            Mock.Of<IUserClaimsPrincipalFactory<ApplicationUser>>(),
            Mock.Of<IOptions<IdentityOptions>>(),
            Mock.Of<ILogger<SignInManager<ApplicationUser>>>(),
            Mock.Of<Microsoft.AspNetCore.Authentication.IAuthenticationSchemeProvider>(),
            Mock.Of<IUserConfirmation<ApplicationUser>>());
    }
}
