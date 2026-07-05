using System.Security.Cryptography;
using StackExchange.Redis;
using PayGuard.Identity.Application;

namespace PayGuard.Identity.Infrastructure;

public class OtpService
{
    private readonly IConnectionMultiplexer _redis;

    public OtpService(IConnectionMultiplexer redis)
    {
        _redis = redis;
    }

    public virtual async Task<string> GenerateOtpAsync(string key, TimeSpan expiry)
    {
        var otp = RandomNumberGenerator.GetInt32(100000, 999999).ToString();
        var db = _redis.GetDatabase();
        await db.StringSetAsync($"otp:{key}", otp, expiry);
        return otp;
    }

    public virtual async Task<bool> ValidateOtpAsync(string key, string otp)
    {
        var db = _redis.GetDatabase();
        var stored = await db.StringGetAsync($"otp:{key}");

        if (stored.IsNullOrEmpty || stored != otp)
            return false;

        await db.KeyDeleteAsync($"otp:{key}");
        return true;
    }
}
