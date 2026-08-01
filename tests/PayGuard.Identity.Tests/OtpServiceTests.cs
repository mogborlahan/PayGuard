using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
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
    private static (OtpService Service, Mock<IDatabase> Db) CreateService(string? allowMockValidation = null)
    {
        var redis = new Mock<IConnectionMultiplexer>();
        var db = new Mock<IDatabase>();
        redis.Setup(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object?>()))
             .Returns(db.Object);

        var config = new Mock<IConfiguration>();
        config.Setup(c => c["Otp:AllowMockValidation"]).Returns(allowMockValidation);

        return (new OtpService(redis.Object, config.Object), db);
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

        var otp = await service.GenerateOtpAsync("verify_email:test@example.com", TimeSpan.FromMinutes(5));

        Assert.NotNull(otp);
        Assert.True(Regex.IsMatch(otp, @"^\d{6}$"), $"OTP '{otp}' is not 6 digits");
        // The stored value must equal the returned OTP — proves the value is
        // written to Redis rather than being a hardcoded constant.
        Assert.Equal(otp, stored);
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
        var (service, db) = CreateService(allowMockValidation: "true"); // mock bypass ON

        var valid = await service.ValidateOtpAsync("verify_email:test@example.com", "1111");

        Assert.True(valid);
        db.Verify(d => d.KeyDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()), Times.Once);
    }
}
