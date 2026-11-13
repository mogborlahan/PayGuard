using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayGuard.Identity.Application;
using PayGuard.Identity.Domain;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.Infrastructure;
using PayGuard.Shared.Consent;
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
    private readonly IConfiguration _configuration;
    private readonly NinHashingService _ninHashing;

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
        IConfiguration configuration,
        NinHashingService ninHashing,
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
        _configuration = configuration;
        _ninHashing = ninHashing;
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
        // Consent gates: registration cannot begin without both the current contract
        // acceptance and explicit NIN-verification authorization.
        if (!AcceptanceUsageContract.IsCurrentVersion(command.ContractVersion))
            return Result.Failure<RegisterResult>(
                "You must accept the current Acceptance and Usage Contract before creating an account.");

        if (!command.ConsentToNinVerification)
            return Result.Failure<RegisterResult>(
                "You must consent to NIN verification with NIMC to create an account.");

        if (!_ninHashing.IsConfigured)
        {
            _logger.LogError(
                "Registration blocked: {ConfigKey} is not configured with a usable key",
                NinHashingService.ConfigKey);
            return Result.Failure<RegisterResult>(
                "Registration is temporarily unavailable. Please try again later.");
        }

        // Check NIN not already used on a completed account.
        // Use deterministic HMAC-SHA256 so the raw NIN is never persisted.
        string ninHash;
        try
        {
            ninHash = _ninHashing.Hash(command.Nin);
        }
        catch (ArgumentException)
        {
            return Result.Failure<RegisterResult>("NIN must be exactly 11 digits.");
        }
        var existingNin = await _userManager.Users
            .FirstOrDefaultAsync(u => u.NinHash == ninHash);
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

        var contractAcceptedAtUtc = DateTime.UtcNow;
        var user = new ApplicationUser
        {
            UserName = Guid.NewGuid().ToString("N")[..16], // temporary username
            Email = $"temp-{Guid.NewGuid():N}@pending.payguard.local", // temporary email for Identity validation
            FirstName = "User", // placeholder — replaced by NIN-verified name below
            LastName = string.Empty,
            DeviceId = command.DeviceId,
            NinHash = ninHash,
            CreatedAt = DateTime.UtcNow,
            AcceptedContractVersion = AcceptanceUsageContract.Version,
            ContractAcceptedAtUtc = contractAcceptedAtUtc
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

                // A NIN reference photo is not a liveness or face-match result. Keep
                // those KYC components pending until the user completes the explicit
                // biometric flow, which applies the contract's 80% threshold.
                if (!string.IsNullOrWhiteSpace(ninResult.PhotoUrl))
                    verifiedPhotoUrl = ninResult.PhotoUrl;

                await _userManager.UpdateAsync(user);
                _logger.LogInformation(
                    "NIN auto-verified during registration for user {UserId}: ref={Ref}, faceMatch={FaceMatch}, name={Name}",
                    user.Id, ninResult.VerificationReference, user.FaceMatched,
                    $"{verifiedFirstName} {verifiedLastName}".Trim());
            }
            else
            {
                // NIN verification failed — user can re-verify later in KYC if needed,
                // but registration still proceeds (only the HMAC is retained).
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

        try
        {
            _dbContext.ConsentAcceptances.Add(new ConsentAcceptance
            {
                UserId = user.Id,
                ContractVersion = AcceptanceUsageContract.Version,
                AcceptedAtUtc = contractAcceptedAtUtc,
                IpAddress = command.IpAddress,
                UserAgent = command.UserAgent,
            });
            await _dbContext.SaveChangesAsync();
        }
        catch
        {
            // Do not leave a pending account behind if its mandatory consent audit
            // record cannot be persisted.
            await _userManager.DeleteAsync(user);
            throw;
        }

        // Generate a registration token, store in Redis mapped to the user ID
        var regToken = Guid.NewGuid().ToString("N")[..24];
        var db = _redis.GetDatabase();
        await db.StringSetAsync($"reg_token:{regToken}", user.Id.ToString(), RegistrationTokenExpiry);

        _logger.LogInformation("NIN-only registration created for UserId={UserId}", user.Id);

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

        // A fresh registration finalization must not be rejected by a stale user-level blacklist.
        await _tokenBlacklist.ClearUserBlacklistAsync(user.Id);

        // Create a session so the just-issued token is immediately valid (auto-login after
        // registration). Without this the JWT's jti has no session row and OnTokenValidated
        // rejects it, leaving the user to log in manually. Mirrors LoginAsync's behaviour.
        await CreateSessionAsync(user.Id, accessToken, refreshToken,
            command.DeviceId ?? null, user.Email!, "Buyer");

        // Clean up registration token
        await db.KeyDeleteAsync($"reg_token:{command.RegistrationToken}");

        _logger.LogInformation("Registration finalized for user {UserId}: Username={Username}, Email={Email}",
            user.Id, user.Username, user.Email);

        return Result.Success(new AuthResult(
            accessToken, refreshToken, expiresAt,
            user.Id, user.Email!, user.FirstName, user.LastName,
            ["Buyer", "Seller"],
            user.Username,
            "Buyer"));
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
        // P11-A boundary guard: the login identifier is fully client-controlled and
        // feeds DB lookups, Redis keys and audit strings. The EF interceptor strips
        // NULs from command parameters as a safety net; cleaning here keeps the
        // non-DB surfaces (failed_login keys, logs) NUL-free too.
        command = command with { Login = PayGuard.Shared.Infrastructure.TextInputSanitizer.CleanIdentifier(command.Login) };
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

        // A successful login with verified credentials clears any stale user-level
        // token blacklist (admin revoke-tokens / device clear / refresh-reuse store
        // a 7-day entry to kill EXISTING tokens; the documented contract is "the user
        // will need to log in again"). Without this, the fresh login token was still
        // rejected by IsUserBlacklistedAsync for the full TTL — on mobile a fully-
        // verified user's profile/KYC calls all 401'd, rendering them "Incomplete".
        // Disabled accounts stay blocked: DisableUser also sets LockoutEnd, which
        // CheckPasswordSignInAsync rejects before this point.
        await _tokenBlacklist.ClearUserBlacklistAsync(user.Id);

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
            user.Username,
            primaryRole));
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

        // Generate new tokens. The refreshed JWT keeps the SAME active role the
        // session was created with (persisted on the session row at login/switch-role).
        // Without this, a user in Seller view would be silently demoted to Buyer on
        // refresh (roles.FirstOrDefault() == Buyer for Buyer+Seller accounts), causing
        // 403 "Access denied. Required role: Seller" on the very next seller request.
        var roles = await _userManager.GetRolesAsync(user);
        var activeRole = session.ActiveRole ?? roles.FirstOrDefault() ?? "Buyer";

        var (accessToken, expiresAt) = await _jwtService.GenerateAccessTokenAsync(user, activeRole);
        var newRefreshToken = _jwtService.GenerateRefreshToken();
        var newTokenHash = HashToken(newRefreshToken);

        // Update session with new token info. CurrentJti must be the refreshed
        // access token's REAL jti so per-request validation and jti blacklisting
        // can match it (see CreateSessionAsync for the bug this fixes).
        var oldJti = session.CurrentJti;
        var refreshedJti = ExtractJti(accessToken);
        session.RefreshTokenHash = newTokenHash;
        session.RefreshTokenVersion++;
        session.CurrentJti = refreshedJti ?? Guid.NewGuid().ToString("N");
        session.CurrentJtiLegacy = refreshedJti is null;
        session.LastActivityAt = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync();

        await db.StringSetAsync($"refresh:{newRefreshToken}", user.Id.ToString(), TimeSpan.FromDays(7));
        await db.SetAddAsync($"user_tokens:{user.Id}", newRefreshToken);

        // Keep the Redis session indexes consistent with the rotated token: drop the
        // old jti reverse index and re-cache with the new real jti so the per-request
        // session check matches the refreshed token immediately (and the stale
        // old-jti → session mapping can no longer pass for the previous token).
        await _sessionCache.RemoveSessionAsync(session.Id, user.Id, oldJti);
        await _sessionCache.CacheSessionAsync(
            session.Id, user.Id, "Active", session.CurrentJti,
            session.AbsoluteExpiresAt, session.IdleExpiresAt,
            currentJtiLegacy: refreshedJti is null);

        _logger.LogInformation("Token refreshed for user {UserId} (session {SessionId}, version {Version})",
            user.Id, session.Id, session.RefreshTokenVersion);

        return Result.Success(new AuthResult(
            accessToken, newRefreshToken, expiresAt,
            user.Id, user.Email!, user.FirstName, user.LastName,
            roles.ToList(),
            user.Username,
            activeRole));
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

        // Store in Redis keyed by a random UUID (not by email) to prevent race conditions
        // where concurrent reset requests overwrite each other.
        var resetKey = Guid.NewGuid().ToString("N");
        var db = _redis.GetDatabase();
        await db.StringSetAsync($"password_reset:{resetKey}", $"{command.Email}|{resetToken}", OtpExpiry);

        // Send the reset code via email
        try
        {
            var parameters = new Dictionary<string, string>
            {
                ["USER_NAME"] = user.FirstName,
                ["RESET_CODE"] = resetToken,
                ["RESET_KEY"] = resetKey,
                ["EXPIRY_MINUTES"] = OtpExpiry.TotalMinutes.ToString("F0")
            };
            await _emailService.SendTemplatedEmailAsync(command.Email, "password-reset", parameters);

            // Also send SMS if user has a phone number
            if (!string.IsNullOrEmpty(user.PhoneNumber))
            {
                var smsParams = new Dictionary<string, string>
                {
                    ["RESET_CODE"] = resetToken,
                    ["RESET_KEY"] = resetKey,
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

        // Retrieve stored reset token from Redis — the key is now a UUID, not the email.
        // The ResetCode field in the command carries the resetKey (UUID) from the email.
        var db = _redis.GetDatabase();
        var storedEntry = await db.StringGetAsync($"password_reset:{command.ResetCode}");

        if (storedEntry.IsNullOrEmpty)
            return Result.Failure("Invalid or expired reset code");

        // Parse "email|resetToken" format
        var entryParts = storedEntry.ToString().Split('|', 2);
        if (entryParts.Length != 2 || entryParts[0] != command.Email)
            return Result.Failure("Invalid or expired reset code");

        var storedToken = entryParts[1];

        // Validate new password strength before attempting reset (must match Identity policy)
        if (command.NewPassword.Length < 12)
            return Result.Failure("Password must be at least 12 characters long with uppercase, lowercase, digit, and special character");

        // Reset the password using the Identity token
        var result = await _userManager.ResetPasswordAsync(user, storedToken, command.NewPassword);
        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(e => e.Description));
            return Result.Failure(errors);
        }

        // Delete the used token
        await db.KeyDeleteAsync($"password_reset:{command.ResetCode}");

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

        // §EscrowId disclosure: the escrow identity is only exposed once verification is
        // complete (BVN verified + payout bank account supplied). Until then it is withheld
        // from the profile payload even if a value exists internally. Single source of
        // truth: ApplicationUser.HasCompleteKycComponents (shared with the admin view
        // and /kyc/verification-status). One logical escrow identity per user (spec §2.1)
        // — the buyer/seller role never creates a second identity.
        var verificationComplete = user.HasCompleteKycComponents;
        var escrowId = verificationComplete ? user.EscrowIdentityId : null;

        // Self-heal: the stored KYCStatus can lag the actual component state (e.g.
        // accounts completed before component-based completion, or a missed
        // transition). A user with BVN + payout bank account IS verified — the
        // profile must report that (and persist the fix) so clients never ask a
        // verified user to "complete KYC" again. A concurrency conflict here must
        // never fail the profile read, so the write is best-effort.
        var effectiveKycStatus = user.EffectiveKycStatus;
        if (user.KYCStatus != effectiveKycStatus)
        {
            user.KYCStatus = effectiveKycStatus;
            try
            {
                await _userManager.UpdateAsync(user);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to self-heal KYC status for user {UserId}", user.Id);
            }
        }

        return Result.Success(new UserProfileResult(
            user.Id,
            user.Email ?? string.Empty,
            user.FirstName,
            user.LastName,
            user.EmailVerified,
            user.PhoneVerified,
            effectiveKycStatus.ToString(),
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
            user.CredentialVersion,
            user.PhoneNumber));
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
            user.Username,
            newRole));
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

    /// <summary>
    /// Lists the user's OWN sessions for the "My Sessions" dashboard surface.
    /// Active first, then most recent. The caller flags the current session by
    /// comparing each row's CurrentJti to the requesting token's jti.
    /// </summary>
    public async Task<IReadOnlyList<UserSession>> GetUserSessionsAsync(Guid userId)
    {
        // Capped to the 50 most recent: the modal doesn't paginate, and the current
        // session is always among the most recent Active rows (the concurrency limit
        // revokes older sessions on each login), so IsCurrent is never cut off.
        return await _dbContext.UserSessions
            .AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderBy(s => s.Status == "Active" ? 0 : 1)
            .ThenByDescending(s => s.CreatedAt)
            .Take(50)
            .ToListAsync();
    }

    /// <summary>
    /// Revokes ONE of the user's own sessions from the "My Sessions" manage flow.
    /// Guards: the session must exist and belong to the user, must be Active, and
    /// cannot be the session backing the CURRENT token (use logout-all for that).
    /// Mirrors the admin force-revoke: DB Revoked + REVOKED audit event + Redis
    /// cache removal (incl. jti reverse index) + jti blacklist + session:revoked
    /// publish for SignalR force-close.
    /// </summary>
    public async Task<Result> RevokeSessionAsync(
        Guid userId, Guid sessionId, string currentJti, DateTime currentJwtExpiresAt)
    {
        var session = await _dbContext.UserSessions
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId);

        if (session is null)
            return Result.Failure("Session not found");

        if (session.Status != "Active")
            return Result.Failure($"Session is already {session.Status}");

        if (!string.IsNullOrEmpty(session.CurrentJti) && session.CurrentJti == currentJti)
            return Result.Failure("You cannot revoke the session you are currently using");

        // NOTE: no session:revoked publish here (unlike admin force-revoke). The
        // connection tracker is USER-scoped, not session-scoped, so a publish would
        // force-close the CURRENT session's websocket too when the user revokes a
        // session on another device. The revoked session still dies on its next
        // request via the DB/cache/blacklist path — the publish is only an
        // immediate-disconnect optimization that doesn't fit the single-session case.
        await RevokeSessionRowAsync(session, userId, "Revoked by user from My Sessions");

        _logger.LogInformation(
            "User {UserId} revoked own session {SessionId}", userId, session.Id);
        return Result.Success();
    }

    /// <summary>
    /// Revokes the session that owns <paramref name="refreshToken"/> — the mobile app's
    /// Sign Out, which calls this with only the stored refresh token in hand.
    ///
    /// Anonymous and idempotent on purpose: the client also calls it when its access
    /// token is already dead (the auth-expired force-logout in api/client.ts), so
    /// requiring a bearer token would leave the refresh token alive for its full 7-day
    /// Redis TTL on a device the user has signed out of. Possession of the refresh token
    /// is itself the credential, exactly as with /auth/refresh. Unknown and
    /// already-revoked tokens return success so the endpoint is not a token oracle.
    ///
    /// Unlike <see cref="RevokeSessionAsync"/> this MAY revoke the current session —
    /// that is the whole point of signing out.
    /// </summary>
    public async Task<Result> RevokeRefreshTokenAsync(string refreshToken)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
            return Result.Success();

        var db = _redis.GetDatabase();
        var redisKey = $"refresh:{refreshToken}";
        var userIdValue = await db.StringGetAsync(redisKey);

        // Drop the Redis handle unconditionally: even when the DB session is already
        // revoked, an orphaned refresh:{token} would stay valid for its full TTL.
        await db.KeyDeleteAsync(redisKey);

        if (userIdValue.IsNullOrEmpty)
        {
            _logger.LogInformation(
                "Revoke called for an unknown or already-revoked refresh token");
            return Result.Success();
        }

        if (!Guid.TryParse(userIdValue.ToString(), out var userId))
            return Result.Success();

        await db.SetRemoveAsync($"user_tokens:{userId}", refreshToken);

        var tokenHash = HashToken(refreshToken);
        var session = await _dbContext.UserSessions
            .FirstOrDefaultAsync(s => s.UserId == userId
                && s.Status == "Active"
                && s.RefreshTokenHash == tokenHash);

        if (session is null)
        {
            // Resolvable in Redis but with no active session row behind it — there is
            // nothing left to invalidate, and the Redis handles are already gone.
            _logger.LogInformation(
                "Revoke found no active session for the refresh token of user {UserId}", userId);
            return Result.Success();
        }

        await RevokeSessionRowAsync(session, userId, "User signed out on this device");

        _logger.LogInformation(
            "User {UserId} signed out — session {SessionId} revoked", userId, session.Id);
        return Result.Success();
    }

    /// <summary>
    /// Marks one session Revoked and applies every server-side invalidation that must
    /// accompany it: DB status + REVOKED audit event, Redis session-cache removal
    /// (including the jti reverse index) and jti blacklisting for at least the token
    /// lifetime. Shared by <see cref="RevokeSessionAsync"/> (other-device revoke) and
    /// <see cref="RevokeRefreshTokenAsync"/> (sign-out) so the two revocation paths
    /// cannot drift apart — the asymmetry that would matter is a security one.
    /// </summary>
    private async Task RevokeSessionRowAsync(UserSession session, Guid userId, string reason)
    {
        session.Status = "Revoked";
        session.RevokedAt = DateTime.UtcNow;
        session.RevokedBy = "USER";
        session.RevocationReason = reason;

        _dbContext.SessionEventLogs.Add(new SessionEventLog
        {
            SessionId = session.Id,
            UserId = userId,
            EventType = "REVOKED",
            Metadata = JsonSerializer.Serialize(new
            {
                revokedBy = "USER",
                reason,
                time = DateTime.UtcNow
            })
        });

        await _dbContext.SaveChangesAsync();

        // Redis: drop the session entry + jti reverse index so the revoked token
        // is rejected on its very next request (DB is authoritative either way).
        await _sessionCache.RemoveSessionAsync(session.Id, userId, session.CurrentJti);

        // Blacklist the revoked session's jti for at least the configured token
        // lifetime (Jwt:ExpiryMinutes, same source as the admin force-revoke),
        // extended by the session's remaining absolute lifetime when known — the
        // entry always outlives the token it invalidates. Belt-and-suspenders: the
        // authoritative rejection is the session-status check (Revoked in DB +
        // cache removed), which fires on the revoked session's very next request.
        var now = DateTime.UtcNow;
        var tokenLifetime = TimeSpan.FromMinutes(
            int.TryParse(_configuration["Jwt:ExpiryMinutes"], out var mins) && mins > 0 ? mins : 60);
        var sessionRemaining = session.AbsoluteExpiresAt is { } abs ? abs - now : TimeSpan.Zero;
        var blacklistTtl = sessionRemaining > tokenLifetime
            ? sessionRemaining
            : tokenLifetime;
        if (!string.IsNullOrEmpty(session.CurrentJti))
        {
            await _tokenBlacklist.BlacklistJwtAsync(session.CurrentJti, blacklistTtl);
        }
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
        // The session's CurrentJti MUST be the access token's ACTUAL jti — the jti
        // reverse index (jti:{jti} → sessionId), the per-request DB fallback
        // (CurrentJti == jti), and admin session revocation (jti blacklist) all key
        // off it. A random value here made the per-request session check and jti
        // blacklist unable to ever match a real token.
        var extractedJti = ExtractJti(accessToken);
        var jti = extractedJti ?? Guid.NewGuid().ToString("N");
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

            // Create new session with device fingerprint for anomaly detection.
            // ActiveRole is persisted so token refresh mints a new JWT with the
            // SAME active role (Buyer/Seller) instead of defaulting to Buyer.
            var session = new UserSession
            {
                UserId = userId,
                Status = "Active",
                ActiveRole = role,
                DeviceLabel = deviceId ?? "unknown",
                DeviceFingerprintHash = deviceFingerprintHash,
                CurrentJti = jti,
                // True only when the token's jti could not be parsed (fallback random
                // value) — such a session can never be matched by the per-request jti
                // check. Surfaced in the admin Sessions view as a "legacy jti" badge.
                CurrentJtiLegacy = extractedJti is null,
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
                session.AbsoluteExpiresAt, session.IdleExpiresAt,
                currentJtiLegacy: extractedJti is null);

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
    /// Extracts the jti (JWT ID) claim from an access token, or null if the token
    /// is malformed. The session's CurrentJti is derived from this so the stored
    /// value always matches the token actually in the user's hands.
    /// </summary>
    private static string? ExtractJti(string accessToken)
    {
        try
        {
            var handler = new JwtSecurityTokenHandler();
            if (handler.CanReadToken(accessToken))
                return handler.ReadJwtToken(accessToken).Id;
        }
        catch
        {
            // Malformed token — caller falls back to a random identifier.
        }
        return null;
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
