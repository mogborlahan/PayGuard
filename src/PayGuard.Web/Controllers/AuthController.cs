using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Identity.Application;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.DTOs;
using PayGuard.Identity.Domain;
using Microsoft.AspNetCore.Identity;
using PayGuard.Web.DTOs;
using PayGuard.Web.Middleware;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Handles user authentication operations: registration, login, token refresh,
/// email/phone verification, password reset, and profile retrieval.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[EnableRateLimiting("Auth")]
[SkipSanitization]
public class AuthController : BaseController
{
    private readonly AuthService _authService;
    private readonly IStepUpService _stepUpService;
    private readonly IKillSwitchCheck _killSwitchCheck;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly ILogger<AuthController> _logger;

    public AuthController(
        AuthService authService,
        IStepUpService stepUpService,
        IKillSwitchCheck killSwitchCheck,
        UserManager<ApplicationUser> userManager,
        ILogger<AuthController> logger)
    {
        _authService = authService;
        _stepUpService = stepUpService;
        _killSwitchCheck = killSwitchCheck;
        _userManager = userManager;
        _logger = logger;
    }

    [AllowAnonymous]
    [HttpPost("register")]
    [EnableRateLimiting("AuthRegister")]
    [ProducesResponseType(typeof(RegisterResponse), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request)
    {
        // Kill switch check (§13.6): halt new registrations
        if (await _killSwitchCheck.IsNewRegistrationsHaltedAsync())
            return BadRequest(new ErrorResponse(
                "New account registration is temporarily disabled. Please try again later.", 400));

        var result = await _authService.RegisterAsync(new RegisterCommand(
            request.Nin,
            request.DeviceId,
            request.ConsentToNinVerification,
            request.ContractVersion,
            TruncateMetadata(HttpContext.Connection.RemoteIpAddress?.ToString(), 50),
            TruncateMetadata(Request.Headers.UserAgent.ToString(), 500)));

        return result.IsSuccess
            ? Ok(new RegisterResponse(
                result.Value!.RegistrationToken,
                result.Value.FirstName,
                result.Value.LastName,
                result.Value.PhotoUrl))
            : BadRequest(new ErrorResponse(result.Error!, 400));
    }

    [AllowAnonymous]
    [HttpPost("set-email")]
    [EnableRateLimiting("Auth")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SetEmail([FromBody] SetEmailRequest request)
    {
        var result = await _authService.SetEmailAsync(
            new SetEmailCommand(request.RegistrationToken, request.Email));

        return result.IsSuccess
            ? Ok(new { message = "A verification code has been sent to your email." })
            : BadRequest(new ErrorResponse(result.Error!, 400));
    }

    [AllowAnonymous]
    [HttpPost("set-phone")]
    [EnableRateLimiting("Auth")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SetPhone([FromBody] SetPhoneRequest request)
    {
        var result = await _authService.SetPhoneAsync(
            new SetPhoneCommand(request.RegistrationToken, request.Phone));

        return result.IsSuccess
            ? Ok(new { message = "A verification code has been sent to your phone via voice call." })
            : BadRequest(new ErrorResponse(result.Error!, 400));
    }

    [AllowAnonymous]
    [HttpPost("setup-credentials")]
    [EnableRateLimiting("Auth")]
    [ProducesResponseType(typeof(AuthResponse), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SetupCredentials([FromBody] SetupCredentialsRequest request)
    {
        var result = await _authService.SetupCredentialsAsync(
            new SetupCredentialsCommand(request.RegistrationToken, request.Username, request.Password, request.DeviceId));

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(
    "What happened: Setup credentials failed\nWhy it happened: There was an error setting up your username, password, or device\nAction: Check your inputs and try again, or contact support",
    400
));

        return Ok(Map(result.Value!));
    }

    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting("AuthLogin")]
    [ProducesResponseType(typeof(AuthResponse), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 401)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        // Generate device fingerprint from request headers for anomaly detection
        var fingerprintHash = GenerateDeviceFingerprint(HttpContext);

        var result = await _authService.LoginAsync(
            new LoginCommand(request.Login, request.Password, request.DeviceId, fingerprintHash));

        return result.IsSuccess
            ? Ok(Map(result.Value!))
            : Unauthorized(new ErrorResponse(result.Error!, 401));
    }

    [AllowAnonymous]
    [HttpPost("refresh")]
    [ProducesResponseType(typeof(AuthResponse), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 401)]
    public async Task<IActionResult> Refresh([FromBody] RefreshTokenRequest request)
    {
        var result = await _authService.RefreshTokenAsync(new RefreshTokenCommand(request.RefreshToken));

        return result.IsSuccess
            ? Ok(Map(result.Value!))
            : Unauthorized(new ErrorResponse(result.Error!, 401));
    }

    /// <summary>
    /// Revokes the caller's own refresh token — the mobile app's Sign Out. Anonymous
    /// and idempotent by design; see <see cref="AuthService.RevokeRefreshTokenAsync"/>
    /// for why a bearer token must not be required. POST /api/v1/auth/revoke
    /// </summary>
    [AllowAnonymous]
    [HttpPost("revoke")]
    [ProducesResponseType(200)]
    public async Task<IActionResult> Revoke([FromBody] RefreshTokenRequest request)
    {
        await _authService.RevokeRefreshTokenAsync(request.RefreshToken);

        // Always 200, even for an unknown token: reporting "not found" here would turn
        // the endpoint into an oracle for testing whether a stolen token is still live.
        return Ok(new { message = "Session revoked successfully" });
    }

    [AllowAnonymous]
    [HttpPost("verify-email")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> VerifyEmail([FromBody] VerifyEmailRequest request)
    {
        var result = await _authService.VerifyEmailAsync(new VerifyEmailCommand(request.Email, request.Otp));

        return result.IsSuccess
            ? Ok(new { message = "Email verified successfully" })
            : BadRequest(new ErrorResponse(result.Error!, 400));
    }

    [AllowAnonymous]
    [HttpPost("verify-phone")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> VerifyPhone([FromBody] VerifyPhoneRequest request)
    {
        var result = await _authService.VerifyPhoneAsync(new VerifyPhoneCommand(request.Phone, request.Otp));

        return result.IsSuccess
            ? Ok(new { message = "Phone verified successfully" })
            : BadRequest(new ErrorResponse(result.Error!, 400));
    }

    [AllowAnonymous]
    [HttpPost("forgot-password")]
    [EnableRateLimiting("AuthForgotPassword")]
    [ProducesResponseType(200)]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request)
    {
        var result = await _authService.ForgotPasswordAsync(new ForgotPasswordCommand(request.Email));

        // Always return success to prevent email enumeration
        return Ok(new { message = "If the email exists, a reset code has been sent." });
    }

    [AllowAnonymous]
    [HttpPost("reset-password")]
    [EnableRateLimiting("AuthResetPassword")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request)
    {
        var result = await _authService.ResetPasswordAsync(
            new ResetPasswordCommand(request.Email, request.ResetCode, request.NewPassword));

        return result.IsSuccess
            ? Ok(new { message = "Password reset successfully" })
            : BadRequest(new ErrorResponse(result.Error!, 400));
    }

    [AllowAnonymous]
    [HttpPost("send-voice-otp")]
    [EnableRateLimiting("Auth")]
    [ProducesResponseType(200)]
    public async Task<IActionResult> SendVoiceOtp([FromBody] SendVoiceOtpRequest request)
    {
        // Generate OTP and send via voice call
        await _authService.GenerateAndSendVoiceOtpAsync(request.Phone);

        // Always return success to prevent phone enumeration
        return Ok(new { message = "If the phone number is registered, an OTP will be delivered via voice call." });
    }

    [Authorize]
    [HttpPost("step-up/initiate")]
    [ProducesResponseType(200)]
    public async Task<IActionResult> InitiateStepUp()
    {
        var userId = GetUserId();
        var email = User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ?? string.Empty;
        var phone = User.FindFirst("phone")?.Value ?? string.Empty;

        var channels = await _stepUpService.InitiateStepUpAsync(userId, email, phone);

        return Ok(new
        {
            message = "A verification code has been sent to your registered email and phone.",
            channels
        });
    }

    [Authorize]
    [HttpPost("step-up/verify")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> VerifyStepUp([FromBody] VerifyStepUpRequest request)
    {
        var userId = GetUserId();
        var token = await _stepUpService.VerifyStepUpOtpAsync(userId, request.Otp);

        if (token is null)
            return BadRequest(new ErrorResponse(
    "What happened: Verification code invalid or expired\nWhy it happened: The code you entered is no longer valid or has expired\nAction: Request a new verification code and try again",
    400
));
        return Ok(new { stepUpToken = token, expiresInMinutes = 5 });
    }

    [Authorize]
    [HttpPost("logout-all")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> LogoutAll()
    {
        var userId = GetUserId();
        var jti = User.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;
        if (string.IsNullOrEmpty(jti))
            return BadRequest(new ErrorResponse(
    "What happened: Cannot logout all devices\nWhy it happened: Token is missing required claims (jti/exp)\nAction: Refresh your session or log in again to establish a valid session",
    400
));
        var expClaim = User.FindFirst("exp")?.Value;
        if (expClaim is null || !long.TryParse(expClaim, out var expUnix))
            return BadRequest(new ErrorResponse(
    "What happened: Cannot logout all devices\nWhy it happened: Token is missing required claims (jti/exp)\nAction: Refresh your session or log in again to establish a valid session",
    400
));
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(expUnix).UtcDateTime;

        var result = await _authService.LogoutAllAsync(userId, jti, expiresAt);

        return result.IsSuccess
            ? Ok(new { message = "Logged out from all devices successfully" })
            : BadRequest(new ErrorResponse(result.Error!, 400));
    }

    [Authorize]
    [HttpPost("change-password")]
    [RequireStepUp(ActionType = "change_password")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
    {
        var userId = GetUserId();
        var user = await _userManager.FindByIdAsync(userId.ToString());

        if (user is null)return BadRequest(new ErrorResponse(
    "What happened: User not found\nWhy it happened: The user account could not be located in the system\nAction: Check your email/username or register a new account",
    400
));
        if (string.IsNullOrWhiteSpace(request.CurrentPassword))
            return BadRequest(new ErrorResponse(
    "What happened: Current password missing\nWhy it happened: You must provide your current password to change it\nAction: Enter your current password and try again",
    400
));
        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 12)
            return BadRequest(new ErrorResponse(
    "What happened: New password invalid\nWhy it happened: Password must be at least 12 characters with uppercase, lowercase, digit, and special character\nAction: Provide a valid password meeting the requirements",
    400
));

        var result = await _userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);

        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(e => e.Description));
            return BadRequest(new ErrorResponse(
    "What happened: Password change failed\nWhy it happened: One or more password rules were not met or the current password was incorrect\nAction: Check password requirements and ensure your current password is correct, then try again",
    400
));
        }

        return Ok(new { message = "Password changed successfully." });
    }

    [Authorize]
    [HttpGet("profile")]
    [ProducesResponseType(typeof(UserProfileResult), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> GetProfile()
    {
        var userId = GetUserId();
        var result = await _authService.GetProfileAsync(userId);

        return result.IsSuccess
            ? Ok(result.Value)
            : NotFound(new ErrorResponse(result.Error!, 404));
    }

    /// <summary>
    /// Lists the caller's own sessions — device/IP/last-activity for every session
    /// on the account, active first. IsCurrent marks the session backing this token
    /// so the UI can hide its revoke button (use logout-all to kill the current one).
    /// GET /api/v1/auth/sessions
    /// </summary>
    [Authorize]
    [HttpGet("sessions")]
    [ProducesResponseType(typeof(IReadOnlyList<UserSessionInfo>), 200)]
    public async Task<IActionResult> GetUserSessions()
    {
        var userId = GetUserId();
        var currentJti = User.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;

        var sessions = await _authService.GetUserSessionsAsync(userId);
        var items = sessions
            .Select(s => new UserSessionInfo(
                s.Id,
                s.DeviceLabel,
                s.IpAddress,
                s.ActiveRole,
                s.Status,
                s.CreatedAt,
                s.LastActivityAt,
                s.IdleExpiresAt,
                s.AbsoluteExpiresAt,
                IsCurrent: !string.IsNullOrEmpty(currentJti) && s.CurrentJti == currentJti))
            .ToList();

        return Ok(items);
    }

    /// <summary>
    /// Revokes ONE of the caller's sessions (a stale/other-device session) from the
    /// "My Sessions" manage dialog. The current session's revoke is refused — log
    /// out-all for that. POST /api/v1/auth/sessions/{id}/revoke
    /// </summary>
    [Authorize]
    [HttpPost("sessions/{id:guid}/revoke")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    [ProducesResponseType(typeof(ErrorResponse), 404)]
    public async Task<IActionResult> RevokeUserSession(Guid id)
    {
        var userId = GetUserId();
        var jti = User.FindFirst(JwtRegisteredClaimNames.Jti)?.Value;
        if (string.IsNullOrEmpty(jti))return BadRequest(new ErrorResponse(
    "What happened: Cannot revoke session\nWhy it happened: Token is missing required claims (jti/exp)\nAction: Refresh your session or use 'logout all' to revoke all sessions",
    400
));
        var expClaim = User.FindFirst("exp")?.Value;
        if (expClaim is null || !long.TryParse(expClaim, out var expUnix))
            return BadRequest(new ErrorResponse(
    "What happened: Cannot revoke session\nWhy it happened: Token is missing required claims (jti/exp)\nAction: Refresh your session or use 'logout all' to revoke all sessions",
    400
));
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(expUnix).UtcDateTime;

        var result = await _authService.RevokeSessionAsync(userId, id, jti, expiresAt);
        if (result.IsFailure)
        {
            // Unknown session → 404 (matches the admin endpoint); everything else
            // (already inactive, current session) → 400.
            if (string.Equals(result.Error, "Session not found", StringComparison.OrdinalIgnoreCase))
                return NotFound(new ErrorResponse(result.Error!, 404));
            return BadRequest(new ErrorResponse(
    "What happened: Session revocation failed\nWhy it happened: The session could not be revoked, possibly because it is already inactive or an error occurred\nAction: Try again or contact support if the issue persists",
    400
));
        }

        return Ok(new { message = "Session revoked successfully" });
    }

    /// <summary>
    /// Switches the user's active role (Buyer ↔ Seller) and returns a new JWT.
    /// The user must have both roles assigned to switch. This enables users to
    /// act as either a buyer or a seller from within the same app/account.
    /// </summary>
    [Authorize]
    [HttpPost("switch-role")]
    [ProducesResponseType(typeof(AuthResponse), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> SwitchRole([FromBody] SwitchRoleRequest request)
    {
        var userId = GetUserId();
        var result = await _authService.SwitchRoleAsync(userId, request.Role);

        return result.IsSuccess
            ? Ok(Map(result.Value!))
            : BadRequest(new ErrorResponse(result.Error!, 400));
    }

    /// <summary>
    /// Generates a privacy-preserving device fingerprint hash from request headers.
    /// Combines User-Agent, Accept-Language, Sec-CH-UA (client hints), and IP address
    /// into a SHA-256 hash. Used for anomaly detection across sessions.
    /// Never stores raw header values — only the hash is persisted.
    /// </summary>
    private static string? GenerateDeviceFingerprint(HttpContext httpContext)
    {
        try
        {
            var headers = httpContext.Request.Headers;
            var parts = new List<string>();

            // Core browser/device signals that vary between distinct devices
            if (headers.TryGetValue("User-Agent", out var ua) && ua.Count > 0)
                parts.Add(ua[0] ?? string.Empty);
            if (headers.TryGetValue("Accept-Language", out var al) && al.Count > 0)
                parts.Add(al[0] ?? string.Empty);
            if (headers.TryGetValue("Sec-CH-UA", out var ch) && ch.Count > 0)
                parts.Add(ch[0] ?? string.Empty);
            if (headers.TryGetValue("Sec-CH-UA-Platform", out var pl) && pl.Count > 0)
                parts.Add(pl[0] ?? string.Empty);
            if (headers.TryGetValue("Sec-CH-UA-Mobile", out var mb) && mb.Count > 0)
                parts.Add(mb[0] ?? string.Empty);

            if (parts.Count == 0) return null;

            var input = string.Join("|", parts);
            var bytes = System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(input));
            return Convert.ToHexString(bytes).ToLowerInvariant();
        }
        catch
        {
            return null; // Non-critical — fingerprint is best-effort
        }
    }

    private static string? TruncateMetadata(string? value, int maxLength) =>
        string.IsNullOrEmpty(value) ? value : value.Length <= maxLength ? value : value[..maxLength];

    private static AuthResponse Map(AuthResult result) => new(
        result.AccessToken,
        result.RefreshToken,
        result.ExpiresAt,
        result.UserId,
        result.Email,
        result.FirstName,
        result.LastName,
        result.Roles,
        result.Username)
    {
        // Override the computed default (Roles.FirstOrDefault() == Buyer) with the
        // session's ACTUAL active role. Refresh must report Seller when the user
        // was in Seller view — otherwise clients (web/mobile) that read activeRole
        // off the refresh response would silently flip back to Buyer.
        ActiveRole = result.ActiveRole ?? "Buyer",
    };
}
