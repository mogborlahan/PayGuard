using System.Collections;
using System.Linq.Expressions;
using Microsoft.AspNetCore.Identity;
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
using PayGuard.Shared.Extensions;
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
    private readonly AuthService _authService;

    public AuthServiceTests()
    {
        _userManager = MockUserManager();
        _signInManager = MockSignInManager();
        _jwtService = new Mock<JwtService>(Mock.Of<Microsoft.Extensions.Configuration.IConfiguration>());
        _otpService = new Mock<OtpService>(
            Mock.Of<IConnectionMultiplexer>(),
            Mock.Of<Microsoft.Extensions.Configuration.IConfiguration>());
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

        _authService = new AuthService(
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
            sessionCacheMock.Object,
            Mock.Of<UserConnectionTracker>(),
            _logger.Object);
    }

    // ── Register ───────────────────────────────────────────────────────────

    [Fact]
    public async Task RegisterAsync_WithoutConsent_ReturnsFailure()
    {
        var emptyUsers = new TestAsyncEnumerable<ApplicationUser>(new List<ApplicationUser>());
        _userManager.Setup(x => x.Users).Returns(() => emptyUsers);

        var command = new RegisterCommand("12345678901", ConsentToNinVerification: false);
        var result = await _authService.RegisterAsync(command);

        Assert.True(result.IsFailure);
        Assert.Contains("consent", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RegisterAsync_WhenNinAlreadyExists_ReturnsFailure()
    {
        // UserManager.Users must support async queries (RegisterAsync queries Users.FirstOrDefaultAsync by NIN)
        var existingUser = new ApplicationUser
        {
            UserName = "existing@test.com",
            Email = "existing@test.com",
            NinNumber = "12345678901",
            PasswordHash = "hash" // not abandoned
        };
        var userList = new List<ApplicationUser> { existingUser };
        var queryable = new TestAsyncEnumerable<ApplicationUser>(userList);
        _userManager.Setup(x => x.Users).Returns(() => queryable);

        var command = new RegisterCommand("12345678901", ConsentToNinVerification: true);
        var result = await _authService.RegisterAsync(command);

        Assert.True(result.IsFailure);
        Assert.Equal("This NIN is already registered on another account", result.Error);
    }

    [Fact]
    public async Task RegisterAsync_WhenValid_ReturnsRegistrationToken()
    {
        // RegisterAsync queries _userManager.Users.FirstOrDefaultAsync by NIN first — must support async
        var emptyUsers = new TestAsyncEnumerable<ApplicationUser>(new List<ApplicationUser>());
        _userManager.Setup(x => x.Users).Returns(() => emptyUsers);
        _userManager.Setup(x => x.CreateAsync(It.IsAny<ApplicationUser>()))
                    .ReturnsAsync(IdentityResult.Success);
        _userManager.Setup(x => x.UpdateAsync(It.IsAny<ApplicationUser>()))
                    .ReturnsAsync(IdentityResult.Success);
        _redisDb.Setup(x => x.StringSetAsync(It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<TimeSpan>(), It.IsAny<bool>(), It.IsAny<When>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);

        var command = new RegisterCommand("12345678901", ConsentToNinVerification: true);
        var result = await _authService.RegisterAsync(command);

        Assert.True(result.IsSuccess);
        Assert.False(string.IsNullOrEmpty(result.Value!.RegistrationToken)); // Returns a registration token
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

        var command = new ResetPasswordCommand("unknown@test.com", "code", "NewPass123!");
        var result = await _authService.ResetPasswordAsync(command);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task ResetPasswordAsync_WhenTokenInvalid_ReturnsFailure()
    {
        var user = new ApplicationUser { Email = "test@test.com" };
        _userManager.Setup(x => x.FindByEmailAsync("test@test.com"))
                    .ReturnsAsync(user);
        _redisDb.Setup(x => x.StringGetAsync("password_reset:test@test.com", It.IsAny<CommandFlags>()))
                .ReturnsAsync(RedisValue.Null);

        var command = new ResetPasswordCommand("test@test.com", "invalid-code", "NewPass123!");
        var result = await _authService.ResetPasswordAsync(command);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task ResetPasswordAsync_WhenValid_ResetsPassword()
    {
        var user = new ApplicationUser { Email = "test@test.com" };
        _userManager.Setup(x => x.FindByEmailAsync("test@test.com"))
                    .ReturnsAsync(user);
        _redisDb.Setup(x => x.StringGetAsync("password_reset:test@test.com", It.IsAny<CommandFlags>()))
                .ReturnsAsync(new RedisValue("valid-token"));
        _userManager.Setup(x => x.ResetPasswordAsync(user, "valid-token", "NewPass123!"))
                    .ReturnsAsync(IdentityResult.Success);
        _redisDb.Setup(x => x.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);

        var command = new ResetPasswordCommand("test@test.com", "valid-token", "NewPass123!");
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
