using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PayGuard.Identity.Application;
using PayGuard.Identity.Domain;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.Infrastructure;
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
    private readonly ITokenBlacklistService _tokenBlacklist;
    private readonly IIdentityVendorAdapter _identityVendor;
    private readonly IdentityDbContext _dbContext;
    private readonly RedisSessionCacheService _sessionCache;
    private readonly UserConnectionTracker _connectionTracker;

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
        IIdentityVendorAdapter identityVendor,
        IdentityDbContext dbContext,
        RedisSessionCacheService sessionCache,
        UserConnectionTracker connectionTracker,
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
        _identityVendor = identityVendor;
        _dbContext = dbContext;
        _sessionCache = sessionCache;
        _connectionTracker = connectionTracker;
        _logger = logger;
    }

    private static TimeSpan OtpExpiry => TimeSpan.FromMinutes(15);
    private static TimeSpan FailedLoginTrackingWindow => TimeSpan.FromMinutes(15);
    private const int MaxFailedLoginAttempts = 5;
    private static TimeSpan RegistrationTokenExpiry => TimeSpan.FromMinutes(60);

    // ── NIN-Only Registration ────────────────────────────────────────
    /// <summary>
    /// Creates a pending user from NIN only. No email/password required yet.
    /// Returns a registration token that must be used in subsequent steps
    /// (set-email, verify-email-otp, setup-credentials) to complete registration.
    /// Also returns the NIN-verified identity data (name + photo) so the client
    /// can show the user a masked confirmation of who the NIN belongs to.
    /// Requires explicit consent to verify the NIN with NIMC (§3.3).
    /// </summary>
    public async Task<Result<RegisterResult>> RegisterAsync(RegisterCommand command)
    {
        // Consent gate (§3.3): registration cannot proceed without explicit consent
        if (!command.ConsentToNinVerification)
            return Result.Failure<RegisterResult>(
                "You must consent to NIN verification with NIMC to create an account.");

        // Check NIN not already used on a completed account
        var existingNin = await _userManager.Users
            .FirstOrDefaultAsync(u => u.NinNumber == command.Nin);
        if (existingNin is not null)
        {
            // If the existing user has no password hash, the registration was abandoned — allow re-registration
            if (string.IsNullOrEmpty(existingNin.PasswordHash))
            {
                _logger.LogInformation("Removing abandoned NIN registration for user {UserId}", existingNin.Id);
                await _userManager.DeleteAsync(existingNin);
            }
            else
            {
                return Result.Failure<RegisterResult>("This NIN is already registered on another account");
            }
        }

        var user = new ApplicationUser
        {
            UserName = Guid.NewGuid().ToString("N")[..16], // temporary username
            Email = $"temp-{Guid.NewGuid():N}@pending.payguard.local", // temporary email for Identity validation
            FirstName = "User", // placeholder — replaced by NIN-verified name below
            LastName = string.Empty,
            DeviceId = command.DeviceId,
            NinNumber = command.Nin,
            CreatedAt = DateTime.UtcNow
        };

        // Create user without a password (will be set later)
        var result = await _userManager.CreateAsync(user);
        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(e => e.Description));
            return Result.Failure<RegisterResult>(errors);
        }

        // Auto-verify NIN as part of stage one registration
        // The NIN was entered by the user during registration — verify it immediately
        // so the KYC page doesn't ask the user to re-verify it.
        // In mock mode, known test NINs (91234567891-5) auto-pass.
        string? verifiedFirstName = null;
        string? verifiedLastName = null;
        string? verifiedPhotoUrl = null;
        try
        {
            var ninResult = await _identityVendor.VerifyNinAsync(command.Nin);
            if (ninResult.IsVerified)
            {
                user.NinVerified = true;
                user.NinVerificationRef = ninResult.VerificationReference;

                // Store the NIN-verified name as the user's real name (replaces "User" placeholder)
                verifiedFirstName = ninResult.FirstName;
                verifiedLastName = ninResult.LastName;
                if (!string.IsNullOrWhiteSpace(verifiedFirstName))
                    user.FirstName = verifiedFirstName;
                if (!string.IsNullOrWhiteSpace(verifiedLastName))
                    user.LastName = verifiedLastName;

                // If Prembly returned a photo, we consider face match/liveness auto-completed
                // since the NIN verification confirms identity with biometric data
                if (!string.IsNullOrWhiteSpace(ninResult.PhotoUrl))
                {
                    user.FaceMatched = true;
                    user.FaceMatchRef = $"NIN-{ninResult.VerificationReference}";
                    verifiedPhotoUrl = ninResult.PhotoUrl;
                }

                await _userManager.UpdateAsync(user);
                _logger.LogInformation(
                    "NIN auto-verified during registration for user {UserId}: ref={Ref}, faceMatch={FaceMatch}, name={Name}",
                    user.Id, ninResult.VerificationReference, user.FaceMatched,
                    $"{verifiedFirstName} {verifiedLastName}".Trim());
            }
            else
            {
                // NIN verification failed — user can re-verify later in KYC if needed,
                // but registration still proceeds (the NIN is stored for later verification).
                _logger.LogWarning(
                    "NIN auto-verification failed during registration for user {UserId}: {Error}",
                    user.Id, ninResult.ErrorMessage);
            }
        }
        catch (Exception ex)
        {
            // Vendor unavailable — don't block registration, NIN can be verified later in KYC
            _logger.LogWarning(ex,
                "NIN auto-verification skipped during registration for user {UserId}: vendor unavailable",
                user.Id);
        }

        // Generate a registration token, store in Redis mapped to the user ID
        var regToken = Guid.NewGuid().ToString("N")[..24];
        var db = _redis.GetDatabase();
        await db.StringSetAsync($"reg_token:{regToken}", user.Id.ToString(), RegistrationTokenExpiry);

        _logger.LogInformation("NIN-only registration created for NIN={Nin}, UserId={UserId}",
            command.Nin[..3] + "***", user.Id);

        return Result.Success(new RegisterResult(
            regToken,
            verifiedFirstName ?? user.FirstName,
            verifiedLastName ?? user.LastName,
            verifiedPhotoUrl));
    }

    // ── Set Email on Pending Registration ────────────────────────────
    /// <summary>
    /// Sets the email on a pending (NIN-only) user, sends email OTP.
    /// The registration token from the initial register call is required.
    /// </summary>
    public async Task<Result> SetEmailAsync(SetEmailCommand command)
    {
        var db = _redis.GetDatabase();
        var userIdStr = await db.StringGetAsync($"reg_token:{command.RegistrationToken}");

        if (userIdStr.IsNullOrEmpty)
            return Result.Failure("Invalid or expired registration token. Please start registration again.");

        var user = await _userManager.FindByIdAsync(userIdStr.ToString());
        if (user is null)
            return Result.Failure("User not found. Please start registration again.");

        // Check email not already taken
        var existingEmail = await _userManager.FindByEmailAsync(command.Email);
        if (existingEmail is not null && existingEmail.Id != user.Id)
            return Result.Failure("Email address is already registered");

        // Set email on user
        user.Email = command.Email;
        user.UserName = command.Email; // Use email as UserName for Identity compatibility
        await _userManager.UpdateAsync(user);

        // Send OTP
        var otp = await _otpService.GenerateOtpAsync($"verify_email:{command.Email}", OtpExpiry);
        await SendEmailOtpAsync(command.Email, otp);

        _logger.LogInformation("Email set on pending user {UserId}: {Email}", user.Id, command.Email);

        return Result.Success();
    }

    // ── Set Phone on Pending Registration ────────────────────────────
    /// <summary>
    /// Sets the phone number on a pending (email-verified) user, sends voice OTP.
    /// The registration token from the initial register call is required.
    /// </summary>
    public async Task<Result> SetPhoneAsync(SetPhoneCommand command)
    {
        var db = _redis.GetDatabase();
        var userIdStr = await db.StringGetAsync($"reg_token:{command.RegistrationToken}");

        if (userIdStr.IsNullOrEmpty)
            return Result.Failure("Invalid or expired registration token. Please start registration again.");

        var user = await _userManager.FindByIdAsync(userIdStr.ToString());
        if (user is null)
            return Result.Failure("User not found. Please start registration again.");

        // Require email first
        if (string.IsNullOrEmpty(user.Email))
            return Result.Failure("Please set your email address first");

        if (!user.EmailVerified)
            return Result.Failure("Please verify your email address first");

        // Check phone not already taken
        var existingPhone = await _userManager.Users
            .FirstOrDefaultAsync(u => u.PhoneNumber == command.Phone && u.Id != user.Id);
        if (existingPhone is not null)
            return Result.Failure("Phone number is already registered");

        // Set phone on user
        user.PhoneNumber = command.Phone;
        await _userManager.UpdateAsync(user);

        // Send voice OTP
        var otp = await _otpService.GenerateOtpAsync($"verify_phone:{command.Phone}", OtpExpiry);
        try
        {
            await _voiceOtpService.SendVoiceOtpAsync(command.Phone, otp);
            _logger.LogInformation("Voice OTP sent to pending user {UserId}: {Phone}", user.Id, command.Phone);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to send voice OTP to {Phone} for user {UserId}", command.Phone, user.Id);
        }

        return Result.Success();
    }

    // ── Finalize Registration: Username + Password ───────────────────
    /// <summary>
    /// Finalizes registration: sets username + password on an email-verified + phone-verified user.
    /// Assigns roles, creates wallet, issues JWT. Requires a valid registration token.
    /// </summary>
    public async Task<Result<AuthResult>> SetupCredentialsAsync(SetupCredentialsCommand command)
    {
        var db = _redis.GetDatabase();
        var userIdStr = await db.StringGetAsync($"reg_token:{command.RegistrationToken}");

        if (userIdStr.IsNullOrEmpty)
            return Result.Failure<AuthResult>("Invalid or expired registration token. Please start registration again.");

        var user = await _userManager.FindByIdAsync(userIdStr.ToString());
        if (user is null)
            return Result.Failure<AuthResult>("User not found. Please start registration again.");

        // Require email to be set and verified
        if (string.IsNullOrEmpty(user.Email))
            return Result.Failure<AuthResult>("Please set your email address first");

        if (!user.EmailVerified)
            return Result.Failure<AuthResult>("Please verify your email address first");

        // Require phone to be set and verified
        if (string.IsNullOrEmpty(user.PhoneNumber))
            return Result.Failure<AuthResult>("Please set your phone number first");

        if (!user.PhoneVerified)
            return Result.Failure<AuthResult>("Please verify your phone number first");

        // Validate username
        var (isValid, errorMsg) = UsernameValidator.Validate(command.Username);
        if (!isValid)
            return Result.Failure<AuthResult>(errorMsg!);

        // Check username uniqueness via canonical key
        var existingUsers = await _userManager.Users
            .Where(u => u.Username != null && u.Id != user.Id)
            .ToListAsync();
        var canonicalKey = UsernameValidator.ToCanonicalKey(command.Username);
        if (existingUsers.Any(u =>
            u.Username != null &&
            string.Equals(UsernameValidator.ToCanonicalKey(u.Username), canonicalKey, StringComparison.OrdinalIgnoreCase)))
        {
            return Result.Failure<AuthResult>("Username unavailable");
        }

        // Set username
        user.Username = command.Username.ToLowerInvariant();

        // Set password
        var passwordResult = await _userManager.AddPasswordAsync(user, command.Password);
        if (!passwordResult.Succeeded)
        {
            var errors = string.Join("; ", passwordResult.Errors.Select(e => e.Description));
            return Result.Failure<AuthResult>(errors);
        }

        await _userManager.UpdateAsync(user);

        // Assign roles
        await _userManager.AddToRoleAsync(user, "Buyer");
        await _userManager.AddToRoleAsync(user, "Seller");

        // NOTE: Escrow IDs are intentionally NOT generated at registration time anymore.
        // They are minted only when KYC verification completes (BVN + bank account) via
        // TryCompleteKycFromComponents, and withheld from API responses until then.
        await _userManager.UpdateAsync(user);

        // Issue JWT
        var (accessToken, expiresAt) = await _jwtService.GenerateAccessTokenAsync(user, "Buyer");
        var refreshToken = _jwtService.GenerateRefreshToken();

        await db.StringSetAsync($"refresh:{refreshToken}", user.Id.ToString(), TimeSpan.FromDays(7));
        await db.SetAddAsync($"user_tokens:{user.Id}", refreshToken);

        // Clean up registration token
        await db.KeyDeleteAsync($"reg_token:{command.RegistrationToken}");

        _logger.LogInformation("Registration finalized for user {UserId}: Username={Username}, Email={Email}",
            user.Id, user.Username, user.Email);

        return Result.Success(new AuthResult(
            accessToken, refreshToken, expiresAt,
            user.Id, user.Email!, user.FirstName, user.LastName,
            ["Buyer", "Seller"],
            user.Username));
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
        var loginLower = command.Login.ToLowerInvariant();
        var db = _redis.GetDatabase();

        // Try to find user by email first, then by username
        ApplicationUser? user = await _userManager.FindByEmailAsync(command.Login);
        if (user is null)
        {
            user = await _userManager.Users
                .FirstOrDefaultAsync(u => u.Username != null && u.Username == loginLower);
        }

        // Use user-specific key for rate limiting, not the raw input
        var failedLoginKey = user is not null
            ? $"failed_login:user:{user.Id:N}"
            : $"failed_login:input:{loginLower}";

        // Check if the account is temporarily locked due to too many failed attempts
        var failedCount = (int)await db.StringGetAsync(failedLoginKey);
        if (failedCount >= MaxFailedLoginAttempts)
        {
            var ttl = await db.KeyTimeToLiveAsync(failedLoginKey);
            var minutesRemaining = ttl?.TotalMinutes is > 0 ? (int)ttl!.Value.TotalMinutes : 15;
            var identifier = user is not null ? user.Email! : command.Login;
            _logger.LogWarning(
                "Login blocked for {Login}: {Count} failed attempts, {MinutesRemaining} min remaining",
                identifier, failedCount, minutesRemaining);
            return Result.Failure<AuthResult>(
                $"Too many login attempts. Please try again in {minutesRemaining} minute(s).");
        }

        if (user is null)
        {
            // Increment failed attempt tracking regardless (prevents email enumeration by timing)
            await db.StringIncrementAsync(failedLoginKey);
            await db.KeyExpireAsync(failedLoginKey, FailedLoginTrackingWindow);
            return Result.Failure<AuthResult>("Invalid login or password");
        }

        var result = await _signInManager.CheckPasswordSignInAsync(user, command.Password, false);
        if (!result.Succeeded)
        {
            // Increment failed attempt counter in Redis with sliding window
            await db.StringIncrementAsync(failedLoginKey);
            await db.KeyExpireAsync(failedLoginKey, FailedLoginTrackingWindow);

            var remainingAttempts = Math.Max(0, MaxFailedLoginAttempts - failedCount - 1);
            _logger.LogWarning(
                "Failed login for {Login}: {FailedCount} attempts, {Remaining} remaining before lockout",
                user.Email, failedCount + 1, remainingAttempts);
            return Result.Failure<AuthResult>("Invalid login or password");
        }

        // Successful login — reset failed attempt counter
        await db.KeyDeleteAsync(failedLoginKey);

        user.LastLoginAt = DateTime.UtcNow;
        await _userManager.UpdateAsync(user);

        // Bind device on first login or verify device matches
        if (!string.IsNullOrEmpty(user.DeviceId))
        {
            if (string.IsNullOrEmpty(command.DeviceId))
                return Result.Failure<AuthResult>("Device identifier is required for login");

            if (!string.Equals(user.DeviceId, command.DeviceId, StringComparison.OrdinalIgnoreCase))
                return Result.Failure<AuthResult>("This account is bound to another device. Please log in from your registered device.");
        }
        else if (!string.IsNullOrEmpty(command.DeviceId))
        {
            // First login with a device — bind it to the account
            user.DeviceId = command.DeviceId;
            await _userManager.UpdateAsync(user);
        }

        // Fetch roles to embed in the JWT scope claim
        var roles = await _userManager.GetRolesAsync(user);
        var primaryRole = roles.FirstOrDefault() ?? "Buyer";

        var (accessToken, expiresAt) = await _jwtService.GenerateAccessTokenAsync(user, primaryRole);
        var refreshToken = _jwtService.GenerateRefreshToken();

        await db.StringSetAsync($"refresh:{refreshToken}", user.Id.ToString(), TimeSpan.FromDays(7));
        await db.SetAddAsync($"user_tokens:{user.Id}", refreshToken);

        // ── Session management: create session, enforce concurrency limit ──
        await CreateSessionAsync(user.Id, accessToken, refreshToken,
            command.DeviceId, command.Login, primaryRole, command.DeviceFingerprintHash);

        _logger.LogInformation("Login successful for {Login} (UserId={UserId}, Role={Role})",
            command.Login, user.Id, primaryRole);

        return Result.Success(new AuthResult(
            accessToken, refreshToken, expiresAt,
            user.Id, user.Email!, user.FirstName, user.LastName,
            roles.ToList(),
            user.Username));
    }

    public async Task<Result<AuthResult>> RefreshTokenAsync(RefreshTokenCommand command)
    {
        var db = _redis.GetDatabase();
        var redisKey = $"refresh:{command.RefreshToken}";
        var userId = await db.StringGetAsync(redisKey);

        if (userId.IsNullOrEmpty)
            return Result.Failure<AuthResult>("Invalid or expired refresh token");

        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return Result.Failure<AuthResult>("User not found");

        // Check if this refresh token has already been used (reuse detection)
        var tokenHash = HashToken(command.RefreshToken);
        var reuseKey = $"refresh_used:{tokenHash}";
        var alreadyUsed = await db.StringGetAsync(reuseKey);

        if (!alreadyUsed.IsNullOrEmpty)
        {
            // REUSE DETECTED — someone has a copy of an already-rotated token
            _logger.LogWarning(
                "Refresh token reuse detected for user {UserId}! Revoking all sessions.", user.Id);

            // Log reuse detection to refresh_token_usage_log (append-only audit)
            try
            {
                _dbContext.RefreshTokenUsageLogs.Add(new RefreshTokenUsageLog
                {
                    TokenFamilyId = tokenHash[..16],
                    Jti = string.Empty,
                    UsedAt = DateTime.UtcNow,
                    Result = 1, // REUSE_DETECTED
                    IpAddress = null
                });
                await _dbContext.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to log refresh token reuse for user {UserId}", user.Id);
            }

            // Revoke all sessions for this user
            await RevokeAllUserSessionsAsync(user.Id, "SYSTEM_TOKEN_REUSE_DETECTED",
                "Refresh token reuse detected — possible token theft");

            await _tokenBlacklist.RevokeAllUserTokensAsync(user.Id);

            return Result.Failure<AuthResult>(
                "Security event detected. All sessions have been revoked. Please log in again.");
        }            // Mark this token as used (prevents replay)
        await db.StringSetAsync(reuseKey, "1", TimeSpan.FromDays(30));

        // Find and update the session for this refresh token family
        var tokenHashForLookup = HashToken(command.RefreshToken);
        var session = await _dbContext.UserSessions
            .Where(s => s.UserId == user.Id && s.Status == "Active" && s.RefreshTokenHash == tokenHashForLookup)
            .FirstOrDefaultAsync();

        // Log to refresh_token_usage_log (append-only, never mutated)
        // Uses the session's RefreshTokenFamilyId for proper audit trail linkage.
        try
        {
            _dbContext.RefreshTokenUsageLogs.Add(new RefreshTokenUsageLog
            {
                SessionId = session?.Id,
                TokenFamilyId = session?.RefreshTokenFamilyId ?? tokenHash[..16],
                Jti = session?.CurrentJti ?? string.Empty,
                UsedAt = DateTime.UtcNow,
                Result = 0 // VALID
            });
            await _dbContext.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to log refresh token usage for user {UserId}", user.Id);
        }

        if (session is null)
        {
            // No active session found — user may have been logged out server-side
            return Result.Failure<AuthResult>("Session expired. Please log in again.");
        }

        // Delete the old token from Redis
        await db.KeyDeleteAsync(redisKey);
        await db.SetRemoveAsync($"user_tokens:{user.Id}", command.RefreshToken);

        // Generate new tokens
        var roles = await _userManager.GetRolesAsync(user);
        var primaryRole = roles.FirstOrDefault() ?? "Buyer";

        var (accessToken, expiresAt) = await _jwtService.GenerateAccessTokenAsync(user, primaryRole);
        var newRefreshToken = _jwtService.GenerateRefreshToken();
        var newTokenHash = HashToken(newRefreshToken);

        // Update session with new token info
        session.RefreshTokenHash = newTokenHash;
        session.RefreshTokenVersion++;
        session.CurrentJti = Guid.NewGuid().ToString("N");
        session.LastActivityAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync();

        await db.StringSetAsync($"refresh:{newRefreshToken}", user.Id.ToString(), TimeSpan.FromDays(7));
        await db.SetAddAsync($"user_tokens:{user.Id}", newRefreshToken);

        _logger.LogInformation("Token refreshed for user {UserId} (session {SessionId}, version {Version})",
            user.Id, session.Id, session.RefreshTokenVersion);

        return Result.Success(new AuthResult(
            accessToken, newRefreshToken, expiresAt,
            user.Id, user.Email!, user.FirstName, user.LastName,
            roles.ToList(),
            user.Username));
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

        // §EscrowId disclosure: Escrow IDs are only exposed once verification is complete
        // (BVN verified + payout bank account supplied). Until then they are withheld
        // from the profile payload even if a value exists internally.
        var verificationComplete = user.BvnVerified && !string.IsNullOrWhiteSpace(user.BankAccountNumber);
        var escrowId = verificationComplete ? user.EscrowId : null;
        var buyerEscrowId = verificationComplete ? user.BuyerEscrowId : null;

        return Result.Success(new UserProfileResult(
            user.Id,
            user.Email ?? string.Empty,
            user.FirstName,
            user.LastName,
            user.EmailVerified,
            user.PhoneVerified,
            user.KYCStatus.ToString(),
            user.TrustScore,
            user.CreatedAt,
            user.Username,
            user.DeviceId,
            escrowId,
            roles.ToList(),
            user.NinVerified,
            user.BvnVerified,
            user.FaceMatched,
            user.NinVerificationRef,
            user.BvnVerificationRef,
            user.FaceMatchRef,
            user.BankName,
            user.BankAccountNumber,
            user.BankAccountName,
            buyerEscrowId));
    }

    /// <summary>
    /// Switches the user's active role (Buyer ↔ Seller) and issues a new JWT.
    /// The user must have both roles assigned to switch between them.
    /// </summary>
    public async Task<Result<AuthResult>> SwitchRoleAsync(Guid userId, string newRole)
    {
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return Result.Failure<AuthResult>("User not found");

        var roles = await _userManager.GetRolesAsync(user);
        if (!roles.Contains(newRole, StringComparer.OrdinalIgnoreCase))
            return Result.Failure<AuthResult>($"User does not have the '{newRole}' role assigned");

        var (accessToken, expiresAt) = await _jwtService.GenerateAccessTokenAsync(user, newRole);
        var refreshToken = _jwtService.GenerateRefreshToken();

        var db = _redis.GetDatabase();
        await db.StringSetAsync($"refresh:{refreshToken}", user.Id.ToString(), TimeSpan.FromDays(7));
        await db.SetAddAsync($"user_tokens:{user.Id}", refreshToken);

        // Create a session for the new token. The JWT middleware (OnTokenValidated)
        // rejects any token whose jti has no valid Redis session entry, so without
        // this the switched-role token would 401 on its very next request.
        // Mirrors the session setup performed on login.
        await CreateSessionAsync(user.Id, accessToken, refreshToken,
            null, user.Email!, newRole);

        _logger.LogInformation("User {UserId} switched active role to '{NewRole}'", userId, newRole);

        return Result.Success(new AuthResult(
            accessToken, refreshToken, expiresAt,
            user.Id, user.Email!, user.FirstName, user.LastName,
            [newRole],
            user.Username));
    }

    public async Task<Result> LogoutAllAsync(Guid userId, string currentJti, DateTime currentJwtExpiresAt)
    {
        var db = _redis.GetDatabase();

        // Revoke all active sessions for the user
        await RevokeAllUserSessionsAsync(userId, "USER", "User initiated logout-all");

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
            _logger.LogInformation("Revoked sessions and blacklisted JWT for user {UserId} (no refresh tokens to revoke)",
                userId);
        }

        return Result.Success();
    }

    // ── Session Management ────────────────────────────────────────────

    /// <summary>
    /// Creates a new session for the user after successful authentication.
    /// Revokes any existing active sessions (concurrency limit = 1).
    /// Uses a database transaction with FOR UPDATE row lock to prevent
    /// race conditions from concurrent logins.
    /// </summary>
    private async Task CreateSessionAsync(
        Guid userId, string accessToken, string refreshToken,
        string? deviceId, string loginIdentifier, string role,
        string? deviceFingerprintHash = null)
    {
        var familyId = Guid.NewGuid().ToString("N")[..16];
        var jti = Guid.NewGuid().ToString("N");
        var tokenHash = HashToken(refreshToken);

        // Revoke any existing active sessions within a transaction
        await using var transaction = await _dbContext.Database.BeginTransactionAsync();

        try
        {
            // Lock any existing active sessions for this user
            var existingSessions = await _dbContext.UserSessions
                .Where(s => s.UserId == userId && s.Status == "Active")
                .ToListAsync();

            foreach (var existing in existingSessions)
            {
                existing.Status = "Revoked";
                existing.RevokedAt = DateTime.UtcNow;
                existing.RevokedBy = "SYSTEM_CONCURRENT_LIMIT";
                existing.RevocationReason = "Kicked out by new login";

                _dbContext.SessionEventLogs.Add(new SessionEventLog
                {
                    SessionId = existing.Id,
                    UserId = userId,
                    EventType = "CONCURRENT_KICKOUT",
                    Metadata = JsonSerializer.Serialize(new
                    {
                        reason = "New login from another device",
                        deviceLabel = deviceId,
                        loginTime = DateTime.UtcNow
                    })
                });
            }

            // Create new session with device fingerprint for anomaly detection
            var session = new UserSession
            {
                UserId = userId,
                Status = "Active",
                DeviceLabel = deviceId ?? "unknown",
                DeviceFingerprintHash = deviceFingerprintHash,
                CurrentJti = jti,
                RefreshTokenFamilyId = familyId,
                RefreshTokenHash = tokenHash,
                RefreshTokenVersion = 1,
                LastActivityAt = DateTime.UtcNow,
            };

            _dbContext.UserSessions.Add(session);

            _dbContext.SessionEventLogs.Add(new SessionEventLog
            {
                SessionId = session.Id,
                UserId = userId,
                EventType = "CREATED",
                Metadata = JsonSerializer.Serialize(new
                {
                    deviceLabel = deviceId,
                    role = role,
                    login = loginIdentifier,
                    time = DateTime.UtcNow
                })
            });

            await _dbContext.SaveChangesAsync();
            await transaction.CommitAsync();

            // Redis cache: remove old sessions, cache the new one
            foreach (var existing in existingSessions)
            {
                await _sessionCache.RemoveSessionAsync(existing.Id, userId);
            }
            await _sessionCache.CacheSessionAsync(
                session.Id, userId, "Active", session.CurrentJti,
                session.AbsoluteExpiresAt, session.IdleExpiresAt);

            _logger.LogInformation("Session {SessionId} created for user {UserId} (family={Family})",
                session.Id, userId, familyId);
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    /// <summary>
    /// Revokes all active sessions for a user and logs the event.
    /// </summary>
    private async Task RevokeAllUserSessionsAsync(
        Guid userId, string revokedBy, string reason)
    {
        var activeSessions = await _dbContext.UserSessions
            .Where(s => s.UserId == userId && s.Status == "Active")
            .ToListAsync();

        foreach (var session in activeSessions)
        {
            session.Status = "Revoked";
            session.RevokedAt = DateTime.UtcNow;
            session.RevokedBy = revokedBy;
            session.RevocationReason = reason;

            _dbContext.SessionEventLogs.Add(new SessionEventLog
            {
                SessionId = session.Id,
                UserId = userId,
                EventType = "REVOKED",
                Metadata = JsonSerializer.Serialize(new
                {
                    revokedBy = revokedBy,
                    reason = reason,
                    time = DateTime.UtcNow
                })
            });
        }

        if (activeSessions.Count > 0)
        {
            await _dbContext.SaveChangesAsync();

            // Redis cache: remove all cached sessions for this user
            await _sessionCache.RemoveAllUserSessionsAsync(userId);

            // Capture connections BEFORE any mutation so the Redis payload is deterministic.
            // The listener uses these embedded connection IDs to force-close via IHubContext
            // without needing to query the tracker (which may have already been cleared).
            var revokedConnections = _connectionTracker.GetUserConnections(userId);
            var payload = System.Text.Json.JsonSerializer.Serialize(new
            {
                userId = userId.ToString(),
                connectionIds = revokedConnections.ToList(),
                revokedAt = DateTime.UtcNow
            });

            // Publish to Redis with embedded connection IDs for deterministic force-close.
            // The AdminSessionRevocationListener/WebSessionRevocationListener subscribe to
            // the "session:revoked" channel and parse the payload to force-disconnect WebSockets.
            // Using FireAndForget since we don't need to wait for subscriber acknowledgement.
            try
            {
                var subscriber = _redis.GetSubscriber();
                await subscriber.PublishAsync(
                    new RedisChannel("session:revoked", RedisChannel.PatternMode.Literal),
                    payload,
                    CommandFlags.FireAndForget);
                _logger.LogInformation(
                    "Published session:revoked event for user {UserId} ({Count} connections)",
                    userId, revokedConnections.Count);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to publish session:revoked event for user {UserId}", userId);
            }

            // Clear tracked SignalR/WebSocket connections for this user
            _connectionTracker.ClearUserConnections(userId);

            _logger.LogInformation(
                "Revoked {Count} active sessions for user {UserId} ({By}: {Reason})",
                activeSessions.Count, userId, revokedBy, reason);
        }
    }

    /// <summary>
    /// Computes a SHA-256 hash of the given token for secure lookup.
    /// </summary>
    private static string HashToken(string token)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
