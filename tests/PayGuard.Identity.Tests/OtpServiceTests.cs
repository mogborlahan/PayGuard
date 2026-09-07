using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Moq;
using PayGuard.Identity.Infrastructure;
using StackExchange.Redis;

namespace PayGuard.Identity.Tests;

public class OtpServiceTests
{
    /// <summary>
    /// Builds an OtpService wired to a shared mocked Redis database, returning both
    /// so tests can configure StringGet/Set responses and verify KeyDelete calls on
    /// the SAME mock instance the service actually uses.
    /// </summary>
    private static (OtpService Service, Mock<IDatabase> Db) CreateService(string? allowMockValidation = null, bool isProduction = false)
    {
        var redis = new Mock<IConnectionMultiplexer>();
        var db = new Mock<IDatabase>();
        redis.Setup(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object?>()))
             .Returns(db.Object);

        var config = new Mock<IConfiguration>();
        config.Setup(c => c["Otp:AllowMockValidation"]).Returns(allowMockValidation);

        var env = new Mock<IHostEnvironment>();
        env.Setup(e => e.EnvironmentName).Returns(isProduction ? "Production" : "Development");

        return (new OtpService(redis.Object, config.Object, env.Object), db);
    }

    [Fact]
    public async Task GenerateOtpAsync_ReturnsSixDigitCryptoRandom_NotHardcoded()
    {
        var (service, db) = CreateService();
        string? stored = null;
        // NOTE: the actual method parameter is TimeSpan? (nullable) — using
        // It.IsAny<TimeSpan?>() is required for Moq to match the invocation.
        db.Setup(d => d.StringSetAsync(
                It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<TimeSpan?>(),
                It.IsAny<bool>(), It.IsAny<When>(), It.IsAny<CommandFlags>()))
          .ReturnsAsync(true)
          .Callback((RedisKey k, RedisValue v, TimeSpan? t, bool keep, When when, CommandFlags flags) => stored = v.ToString());

        // Generate two OTPs. If the generator were a hardcoded constant (the
        // original vulnerability), both values would be identical and this test
        // would fail. (Crypto-RNG collision chance is ~1/900,000 per pair.)
        var otp1 = await service.GenerateOtpAsync("verify_email:test@example.com", TimeSpan.FromMinutes(5));
        var stored1 = stored;
        var otp2 = await service.GenerateOtpAsync("verify_email:test@example.com", TimeSpan.FromMinutes(5));

        Assert.NotNull(otp1);
        Assert.NotNull(otp2);
        Assert.True(Regex.IsMatch(otp1, @"^\d{6}$"), $"OTP '{otp1}' is not 6 digits");
        Assert.True(Regex.IsMatch(otp2, @"^\d{6}$"), $"OTP '{otp2}' is not 6 digits");
        // Each generated OTP must equal what was written to Redis — proves the
        // value flows through the store rather than being a constant.
        Assert.Equal(otp1, stored1);
        Assert.Equal(otp2, stored);
        // Distinct values across calls — not a hardcoded constant.
        Assert.NotEqual(otp1, otp2);
    }

    [Theory]
    [InlineData("1111")]
    [InlineData("111111")]
    [InlineData("123456")]
    public async Task ValidateOtpAsync_RejectsUniversalMockCode_WhenNotConfigured(string otp)
    {
        var (service, db) = CreateService(); // Otp:AllowMockValidation not set → mock bypass OFF
        db.Setup(d => d.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
          .ReturnsAsync(new RedisValue("481516"));

        var valid = await service.ValidateOtpAsync("verify_email:test@example.com", otp);

        Assert.False(valid);
        db.Verify(d => d.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()), Times.Never);
    }

    [Fact]
    public async Task ValidateOtpAsync_AcceptsCorrectStoredOtp()
    {
        var (service, db) = CreateService();
        db.Setup(d => d.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
          .ReturnsAsync(new RedisValue("481516"));

        var valid = await service.ValidateOtpAsync("verify_email:test@example.com", "481516");

        Assert.True(valid);
        db.Verify(d => d.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()), Times.Once);
    }

    [Fact]
    public async Task ValidateOtpAsync_RejectsIncorrectOtp()
    {
        var (service, db) = CreateService();
        db.Setup(d => d.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
          .ReturnsAsync(new RedisValue("481516"));

        var valid = await service.ValidateOtpAsync("verify_email:test@example.com", "999999");

        Assert.False(valid);
        db.Verify(d => d.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()), Times.Never);
    }

    [Fact]
    public async Task ValidateOtpAsync_AcceptsUniversalMockCode_WhenExplicitlyEnabled()
    {
        var (service, db) = CreateService(allowMockValidation: "true"); // mock bypass ON (non-Production)

        var valid = await service.ValidateOtpAsync("verify_email:test@example.com", "1111");

        Assert.True(valid);
        db.Verify(d => d.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()), Times.Once);
    }

    [Theory]
    [InlineData("1111")]
    [InlineData("111111")]
    [InlineData("123456")]
    public async Task ValidateOtpAsync_RejectsUniversalMockCode_InProduction_EvenWhenConfigured(string otp)
    {
        // Defense-in-depth: the per-environment gate is dead + unconfigurable in
        // Production — a misconfigured flag must NOT resurrect the universal code.
        var (service, db) = CreateService(allowMockValidation: "true", isProduction: true);
        db.Setup(d => d.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
          .ReturnsAsync(new RedisValue("481516"));

        var valid = await service.ValidateOtpAsync("verify_email:test@example.com", otp);

        Assert.False(valid);
        db.Verify(d => d.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()), Times.Never);
    }
}
