using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using StackExchange.Redis;
using PayGuard.Identity.Application;

namespace PayGuard.Identity.Infrastructure;

public class OtpService
{
    private readonly IConnectionMultiplexer _redis;
    private readonly bool _allowMockValidation;

    public OtpService(IConnectionMultiplexer redis, IConfiguration configuration, IHostEnvironment environment)
    {
        _redis = redis;

        // Mock-validation shortcut ("1111" universal code) is opt-in ONLY via the
        // Otp:AllowMockValidation config flag AND only outside Production. The
        // environment gate is defense-in-depth: even if the flag is accidentally
        // set to true on a production deployment, the universal code is dead.
        // Defaults to off in every environment when unconfigured.
        _allowMockValidation = !string.Equals(
                                   environment.EnvironmentName, Environments.Production, StringComparison.OrdinalIgnoreCase)
                               && string.Equals(
                                   configuration["Otp:AllowMockValidation"], "true", StringComparison.OrdinalIgnoreCase);
    }

    public virtual async Task<string> GenerateOtpAsync(string key, TimeSpan expiry)
    {
        // Cryptographically secure 6-digit OTP — no hardcoded value.
        var otp = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString("D6");
        var db = _redis.GetDatabase();
        // Explicit arg list so the call binds deterministically to the 6-arg
        // StringSetAsync overload (avoids overload-resolution ambiguity).
        await db.StringSetAsync($"otp:{key}", otp, expiry, false, When.Always, CommandFlags.None);
        return otp;
    }

    public virtual async Task<bool> ValidateOtpAsync(string key, string otp)
    {
        var db = _redis.GetDatabase();

        // Dev/testing convenience ONLY when explicitly enabled via config.
        // Accept both 4-digit ("1111") and 6-digit ("111111") mock codes so the
        // DTO's 6-digit validation doesn't block the shortcut in dev.
        if (_allowMockValidation && (otp == "1111" || otp == "111111"))
        {
            await db.KeyDeleteAsync($"otp:{key}");
            return true;
        }

        var stored = await db.StringGetAsync($"otp:{key}");
        if (stored.IsNullOrEmpty || stored != otp)
            return false;

        await db.KeyDeleteAsync($"otp:{key}");
        return true;
    }
}
