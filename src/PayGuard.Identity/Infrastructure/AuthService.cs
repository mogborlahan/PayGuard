using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PayGuard.Identity.Application;
using PayGuard.Identity.Domain;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;
using StackExchange.Redis;

namespace PayGuard.Identity.Infrastructure;

public class AuthService
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly JwtService _jwtService;
    private readonly OtpService _otpService;
    private readonly IEmailService _emailService;
    private readonly ISmsService _smsService;
    private readonly IVoiceOtpService _voiceOtpService;
    private readonly EmailTemplateService _templateService;
    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        JwtService jwtService,
        OtpService otpService,
        IEmailService emailService,
        ISmsService smsService,
        IVoiceOtpService voiceOtpService,
        EmailTemplateService templateService,
        IConnectionMultiplexer redis,
        ITokenBlacklistService tokenBlacklist,
        ILogger<AuthService> logger)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _jwtService = jwtService;
        _otpService = otpService;
        _emailService = emailService;
        _smsService = smsService;
        _voiceOtpService = voiceOtpService;
        _templateService = templateService;
        _redis = redis;
        _tokenBlacklist = tokenBlacklist;
        _logger = logger;
    }

    private readonly ITokenBlacklistService _tokenBlacklist;

    private static TimeSpan OtpExpiry => TimeSpan.FromMinutes(15);
    private static TimeSpan FailedLoginTrackingWindow => TimeSpan.FromMinutes(15);
    private const int MaxFailedLoginAttempts = 5;

    public async Task<Result<AuthResult>> RegisterAsync(RegisterCommand command)
    {
        var existingEmail = await _userManager.FindByEmailAsync(command.Email);
        if (existingEmail is not null)
            return Result.Failure<AuthResult>("Email already registered");

        var existingPhone = await _userManager.Users
            .FirstOrDefaultAsync(u => u.PhoneNumber == command.Phone);
        if (existingPhone is not null)
            return Result.Failure<AuthResult>("Phone number already registered");

        var user = new ApplicationUser
        {
            UserName = command.Email,
            Email = command.Email,
            PhoneNumber = command.Phone,
            FirstName = command.FirstName,
            LastName = command.LastName
        };

        var result = await _userManager.CreateAsync(user, command.Password);
        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(e => e.Description));
            return Result.Failure<AuthResult>(errors);
        }

        await _userManager.AddToRoleAsync(user, "Buyer");

        var emailOtp = await _otpService.GenerateOtpAsync($"verify_email:{command.Email}", OtpExpiry);
        var phoneOtp = await _otpService.GenerateOtpAsync($"verify_phone:{command.Phone}", OtpExpiry);

        // Send OTPs via email and SMS (fire-and-forget — don't block registration on delivery)
        await SendEmailOtpAsync(command.Email, emailOtp);
        await SendSmsOtpAsync(command.Phone, phoneOtp);

        var (accessToken, expiresAt) = await _jwtService.GenerateAccessTokenAsync(user, "Buyer");
        var refreshToken = _jwtService.GenerateRefreshToken();

        var db = _redis.GetDatabase();
        await db.StringSetAsync($"refresh:{refreshToken}", user.Id.ToString(), TimeSpan.FromDays(7));
        await db.SetAddAsync($"user_tokens:{user.Id}", refreshToken);

        return Result.Success(new AuthResult(
            accessToken, refreshToken, expiresAt,
            user.Id, user.Email!, user.FirstName, user.LastName,
            ["Buyer"]));
    }

    private async Task SendEmailOtpAsync(string email, string otp)
    {
        try
        {
            var parameters = new Dictionary<string, string>
            {
                ["OTP"] = otp,
                ["EXPIRY_MINUTES"] = OtpExpiry.TotalMinutes.ToString("F0")
            };
            await _emailService.SendTemplatedEmailAsync(email, "otp-email", parameters);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send email OTP to {Email}", email);
        }
    }

    private async Task SendSmsOtpAsync(string phone, string otp)
    {
        try
        {
            var parameters = new Dictionary<string, string>
            {
                ["OTP"] = otp,
                ["EXPIRY_MINUTES"] = OtpExpiry.TotalMinutes.ToString("F0")
            };
            await _smsService.SendTemplatedSmsAsync(phone, "otp-sms", parameters);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send SMS OTP to {Phone}", phone);
        }
    }

    public async Task<Result<AuthResult>> LoginAsync(LoginCommand command)
    {
        var db = _redis.GetDatabase();
        var failedLoginKey = $"failed_login:{command.Email.ToLowerInvariant()}";

        // Check if the account is temporarily locked due to too many failed attempts
        var failedCount = (int)await db.StringGetAsync(failedLoginKey);
        if (failedCount >= MaxFailedLoginAttempts)
        {
            var ttl = await db.KeyTimeToLiveAsync(failedLoginKey);
            var minutesRemaining = ttl?.TotalMinutes is > 0 ? (int)ttl!.Value.TotalMinutes : 15;
            _logger.LogWarning(
                "Login blocked for {Email}: {Count} failed attempts, {MinutesRemaining} min remaining",
                command.Email, failedCount, minutesRemaining);
            return Result.Failure<AuthResult>(
                $"Too many login attempts. Please try again in {minutesRemaining} minute(s).");
        }

        var user = await _userManager.FindByEmailAsync(command.Email);
        if (user is null)
        {
            // Increment failed attempt tracking regardless (prevents email enumeration by timing)
            await db.StringIncrementAsync(failedLoginKey);
            await db.KeyExpireAsync(failedLoginKey, FailedLoginTrackingWindow);
            return Result.Failure<AuthResult>("Invalid email or password");
        }

        var result = await _signInManager.CheckPasswordSignInAsync(user, command.Password, false);
        if (!result.Succeeded)
        {
            // Increment failed attempt counter in Redis with sliding window
            await db.StringIncrementAsync(failedLoginKey);
            await db.KeyExpireAsync(failedLoginKey, FailedLoginTrackingWindow);

            var remainingAttempts = Math.Max(0, MaxFailedLoginAttempts - failedCount - 1);
            _logger.LogWarning(
                "Failed login for {Email}: {FailedCount} attempts, {Remaining} remaining before lockout",
                command.Email, failedCount + 1, remainingAttempts);
            return Result.Failure<AuthResult>("Invalid email or password");
        }

        // Successful login — reset failed attempt counter
        await db.KeyDeleteAsync(failedLoginKey);

        user.LastLoginAt = DateTime.UtcNow;
        await _userManager.UpdateAsync(user);

        // Fetch roles to embed in the JWT scope claim
        var roles = await _userManager.GetRolesAsync(user);
        var primaryRole = roles.FirstOrDefault() ?? "Buyer";

        var (accessToken, expiresAt) = await _jwtService.GenerateAccessTokenAsync(user, primaryRole);
        var refreshToken = _jwtService.GenerateRefreshToken();

        await db.StringSetAsync($"refresh:{refreshToken}", user.Id.ToString(), TimeSpan.FromDays(7));
        await db.SetAddAsync($"user_tokens:{user.Id}", refreshToken);

        return Result.Success(new AuthResult(
            accessToken, refreshToken, expiresAt,
            user.Id, user.Email!, user.FirstName, user.LastName,
            roles.ToList()));
    }

    public async Task<Result<AuthResult>> RefreshTokenAsync(RefreshTokenCommand command)
    {
        var db = _redis.GetDatabase();
        var userId = await db.StringGetAsync($"refresh:{command.RefreshToken}");

        if (userId.IsNullOrEmpty)
            return Result.Failure<AuthResult>("Invalid or expired refresh token");

        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return Result.Failure<AuthResult>("User not found");

        await db.KeyDeleteAsync($"refresh:{command.RefreshToken}");
        await db.SetRemoveAsync($"user_tokens:{user.Id}", command.RefreshToken);

        var roles = await _userManager.GetRolesAsync(user);
        var primaryRole = roles.FirstOrDefault() ?? "Buyer";

        var (accessToken, expiresAt) = await _jwtService.GenerateAccessTokenAsync(user, primaryRole);
        var newRefreshToken = _jwtService.GenerateRefreshToken();

        await db.StringSetAsync($"refresh:{newRefreshToken}", user.Id.ToString(), TimeSpan.FromDays(7));
        await db.SetAddAsync($"user_tokens:{user.Id}", newRefreshToken);

        return Result.Success(new AuthResult(
            accessToken, newRefreshToken, expiresAt,
            user.Id, user.Email!, user.FirstName, user.LastName,
            roles.ToList()));
    }

    public async Task<Result> VerifyEmailAsync(VerifyEmailCommand command)
    {
        var valid = await _otpService.ValidateOtpAsync($"verify_email:{command.Email}", command.Otp);
        if (!valid)
            return Result.Failure("Invalid or expired OTP");

        var user = await _userManager.FindByEmailAsync(command.Email);
        if (user is null)
            return Result.Failure("User not found");

        user.EmailVerified = true;
        await _userManager.UpdateAsync(user);

        return Result.Success();
    }

    public async Task<Result> VerifyPhoneAsync(VerifyPhoneCommand command)
    {
        var valid = await _otpService.ValidateOtpAsync($"verify_phone:{command.Phone}", command.Otp);
        if (!valid)
            return Result.Failure("Invalid or expired OTP");

        var user = await _userManager.Users
            .FirstOrDefaultAsync(u => u.PhoneNumber == command.Phone);
        if (user is null)
            return Result.Failure("User not found");

        user.PhoneVerified = true;
        await _userManager.UpdateAsync(user);

        return Result.Success();
    }

    public async Task GenerateAndSendVoiceOtpAsync(string phone)
    {
        var otp = await _otpService.GenerateOtpAsync($"verify_phone:{phone}", OtpExpiry);

        try
        {
            await _voiceOtpService.SendVoiceOtpAsync(phone, otp);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send voice OTP to {Phone}", phone);
        }
    }

    public async Task<Result> ForgotPasswordAsync(ForgotPasswordCommand command)
    {
        var user = await _userManager.FindByEmailAsync(command.Email);
        if (user is null)
        {
            // Don't reveal whether the email exists; return success regardless
            _logger.LogInformation("Password reset requested for non-existent email: {Email}", command.Email);
            return Result.Success();
        }

        // Generate a reset token using ASP.NET Identity's built-in token provider
        var resetToken = await _userManager.GeneratePasswordResetTokenAsync(user);

        // Store in Redis with expiry for quick validation
        var db = _redis.GetDatabase();
        await db.StringSetAsync($"password_reset:{command.Email}", resetToken, OtpExpiry);

        // Send the reset code via email
        try
        {
            var parameters = new Dictionary<string, string>
            {
                ["USER_NAME"] = user.FirstName,
                ["RESET_CODE"] = resetToken,
                ["EXPIRY_MINUTES"] = OtpExpiry.TotalMinutes.ToString("F0")
            };
            await _emailService.SendTemplatedEmailAsync(command.Email, "password-reset", parameters);

            // Also send SMS if user has a phone number
            if (!string.IsNullOrEmpty(user.PhoneNumber))
            {
                var smsParams = new Dictionary<string, string>
                {
                    ["RESET_CODE"] = resetToken,
                    ["EXPIRY_MINUTES"] = OtpExpiry.TotalMinutes.ToString("F0")
                };
                await _smsService.SendTemplatedSmsAsync(user.PhoneNumber, "password-reset-sms", smsParams);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send password reset notification to {Email}", command.Email);
        }

        return Result.Success();
    }

    public async Task<Result> ResetPasswordAsync(ResetPasswordCommand command)
    {
        var user = await _userManager.FindByEmailAsync(command.Email);
        if (user is null)
            return Result.Failure("Invalid request");

        // Retrieve stored reset token from Redis
        var db = _redis.GetDatabase();
        var storedToken = await db.StringGetAsync($"password_reset:{command.Email}");

        if (storedToken.IsNullOrEmpty || storedToken != command.ResetCode)
            return Result.Failure("Invalid or expired reset code");

        // Validate new password strength before attempting reset
        if (command.NewPassword.Length < 8)
            return Result.Failure("Password must be at least 8 characters long");

        // Reset the password using the Identity token
        var result = await _userManager.ResetPasswordAsync(user, storedToken!, command.NewPassword);
        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(e => e.Description));
            return Result.Failure(errors);
        }

        // Delete the used token
        await db.KeyDeleteAsync($"password_reset:{command.Email}");

        _logger.LogInformation("Password reset successful for {Email}", command.Email);
        return Result.Success();
    }

    public async Task<Result<UserProfileResult>> GetProfileAsync(Guid userId)
    {
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return Result.Failure<UserProfileResult>("User not found");

        var roles = await _userManager.GetRolesAsync(user);
        var primaryRole = roles.FirstOrDefault() ?? "Buyer";

        return Result.Success(new UserProfileResult(
            user.Id,
            user.Email ?? string.Empty,
            user.FirstName,
            user.LastName,
            user.EmailVerified,
            user.PhoneVerified,
            user.KYCStatus.ToString(),
            user.TrustScore,
            user.CreatedAt));
    }

    public async Task<Result> LogoutAllAsync(Guid userId, string currentJti, DateTime currentJwtExpiresAt)
    {
        var db = _redis.GetDatabase();

        // Blacklist the current JWT so it can't be used further
        var remainingTtl = currentJwtExpiresAt - DateTime.UtcNow;
        if (remainingTtl > TimeSpan.Zero)
        {
            await _tokenBlacklist.BlacklistJwtAsync(currentJti, remainingTtl);
        }

        // Delete all refresh tokens for this user
        var userTokenSetKey = $"user_tokens:{userId}";
        var refreshTokens = await db.SetMembersAsync(userTokenSetKey);

        if (refreshTokens.Length > 0)
        {
            var batch = db.CreateBatch();
            var tasks = new List<Task>(refreshTokens.Length + 1);

            foreach (var token in refreshTokens)
            {
                tasks.Add(batch.KeyDeleteAsync($"refresh:{token}"));
            }

            tasks.Add(batch.KeyDeleteAsync(userTokenSetKey));
            batch.Execute();
            await Task.WhenAll(tasks);

            _logger.LogInformation("Revoked {Count} refresh tokens and blacklisted JWT for user {UserId}",
                refreshTokens.Length, userId);
        }
        else
        {
            _logger.LogInformation("Blacklisted JWT for user {UserId} (no refresh tokens to revoke)", userId);
        }

        return Result.Success();
    }
}
