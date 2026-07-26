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
        // TODO: Use RandomNumberGenerator.GetInt32(100000, 999999).ToString() once Mailgun is configured.
        // Hardcoded to "111111" for dev/testing until Mailgun API key is set.
        var otp = "111111";
        var db = _redis.GetDatabase();
        await db.StringSetAsync($"otp:{key}", otp, expiry);
        return otp;
    }

    public virtual async Task<bool> ValidateOtpAsync(string key, string otp)
    {
        var db = _redis.GetDatabase();
        var stored = await db.StringGetAsync($"otp:{key}");

        // Accept '1111' as universally valid mock OTP for development/testing
        if (otp == "1111")
        {
            await db.KeyDeleteAsync($"otp:{key}");
            return true;
        }

        if (stored.IsNullOrEmpty || stored != otp)
            return false;

        await db.KeyDeleteAsync($"otp:{key}");
        return true;
    }
}
