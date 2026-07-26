using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;
using StackExchange.Redis;

namespace PayGuard.Web.Infrastructure;

/// <summary>
/// Redis-backed step-up authentication service. Uses existing OTP infrastructure
/// for verification and issues short-lived step-up tokens for high-risk operations.
///
/// Key patterns:
/// - <c>stepup:{userId}:session</c> → OTP hash (set during initiate, deleted on verify)
/// - <c>stepup:{userId}:token:{tokenHash}</c> → "1" (issued on successful verify, 5-min TTL)
/// </summary>
public class RedisStepUpService : IStepUpService
{
    private const string StepUpSessionPrefix = "stepup:session:";
    private const string StepUpTokenPrefix = "stepup:token:";
    private static readonly TimeSpan StepUpTokenTtl = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan OtpTtl = TimeSpan.FromMinutes(5);

    private readonly IDatabase _redis;
    private readonly OtpService _otpService;
    private readonly IEmailService _emailService;
    private readonly ISmsService _smsService;
    private readonly ILogger<RedisStepUpService> _logger;

    public RedisStepUpService(
        IConnectionMultiplexer redis,
        OtpService otpService,
        IEmailService emailService,
        ISmsService smsService,
        ILogger<RedisStepUpService> logger)
    {
        _redis = redis.GetDatabase();
        _otpService = otpService;
        _emailService = emailService;
        _smsService = smsService;
        _logger = logger;
    }

    public async Task<string> InitiateStepUpAsync(Guid userId, string email, string phone, CancellationToken cancellationToken = default)
    {
        // Generate OTP for step-up verification (reuse existing OTP infra)
        var otpKey = $"stepup:{userId}";
        var otp = await _otpService.GenerateOtpAsync(otpKey, OtpTtl);

        // Store step-up session metadata (when it was initiated)
        var sessionKey = $"{StepUpSessionPrefix}{userId}";
        await _redis.StringSetAsync(sessionKey, DateTime.UtcNow.Ticks.ToString(), OtpTtl);

        // Send OTP via available channels (fire-and-forget delivery)
        var channels = new List<string>();

        if (!string.IsNullOrEmpty(email))
        {
            try
            {
                var parameters = new Dictionary<string, string>
                {
                    ["OTP"] = otp,
                    ["EXPIRY_MINUTES"] = OtpTtl.TotalMinutes.ToString("F0"),
                    ["PURPOSE"] = "Step-up verification for high-risk action"
                };
                await _emailService.SendTemplatedEmailAsync(email, "step-up-otp", parameters, cancellationToken);
                channels.Add("email");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send step-up OTP email for user {UserId}", userId);
            }
        }

        if (!string.IsNullOrEmpty(phone))
        {
            try
            {
                var smsParams = new Dictionary<string, string>
                {
                    ["OTP"] = otp,
                    ["EXPIRY_MINUTES"] = OtpTtl.TotalMinutes.ToString("F0")
                };
                await _smsService.SendTemplatedSmsAsync(phone, "step-up-otp-sms", smsParams, cancellationToken);
                channels.Add("sms");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send step-up OTP SMS for user {UserId}", userId);
            }
        }

        var channelStr = channels.Count > 0 ? string.Join(", ", channels) : "none";
        _logger.LogInformation("Step-up initiated for user {UserId}, channels: {Channels}", userId, channelStr);

        return channelStr;
    }

    public async Task<string?> VerifyStepUpOtpAsync(Guid userId, string otp, CancellationToken cancellationToken = default)
    {
        var otpKey = $"stepup:{userId}";
        var valid = await _otpService.ValidateOtpAsync(otpKey, otp);

        if (!valid)
        {
            _logger.LogWarning("Step-up OTP verification failed for user {UserId}", userId);
            return null;
        }

        // Generate a cryptographically random step-up token
        var tokenBytes = new byte[32];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(tokenBytes);
        var stepUpToken = Convert.ToBase64String(tokenBytes)
            .Replace("/", "_").Replace("+", "-").Replace("=", "");

        // Store the token hash in Redis with 5-min TTL
        var tokenHash = ComputeSha256(stepUpToken);
        var tokenKey = $"{StepUpTokenPrefix}{userId}:{tokenHash}";
        await _redis.StringSetAsync(tokenKey, "1", StepUpTokenTtl);

        // Clean up the session
        var sessionKey = $"{StepUpSessionPrefix}{userId}";
        await _redis.KeyDeleteAsync(sessionKey);

        _logger.LogInformation("Step-up token issued for user {UserId}, expires in {TtlMinutes}m",
            userId, StepUpTokenTtl.TotalMinutes);

        return stepUpToken;
    }

    public async Task<bool> ValidateStepUpTokenAsync(Guid userId, string token, string? actionType = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(token))
            return false;

        var tokenHash = ComputeSha256(token);
        var tokenKey = $"{StepUpTokenPrefix}{userId}:{tokenHash}";

        var exists = await _redis.KeyExistsAsync(tokenKey);
        if (!exists)
        {
            _logger.LogWarning(
                "Step-up token validation failed for user {UserId}: token not found or expired (action={ActionType})",
                userId, actionType ?? "any");
            return false;
        }

        // Single-use: delete the token immediately after successful validation
        await _redis.KeyDeleteAsync(tokenKey);
        _logger.LogInformation("Step-up token consumed for user {UserId} (action={ActionType})",
            userId, actionType ?? "any");

        return true;
    }

    private static string ComputeSha256(string input)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(bytes);
    }
}
