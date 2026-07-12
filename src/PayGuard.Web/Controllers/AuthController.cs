using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Identity.Application;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Extensions;
using PayGuard.Wallet.Application;
using PayGuard.Wallet.Infrastructure;
using PayGuard.Shared.DTOs;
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
    private readonly WalletService _walletService;
    private readonly ILogger<AuthController> _logger;

    public AuthController(
        AuthService authService,
        IStepUpService stepUpService,
        WalletService walletService,
        ILogger<AuthController> logger)
    {
        _authService = authService;
        _stepUpService = stepUpService;
        _walletService = walletService;
        _logger = logger;
    }

    [AllowAnonymous]
    [HttpPost("register")]
    [EnableRateLimiting("AuthRegister")]
    [ProducesResponseType(typeof(AuthResponse), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request)
    {
        var command = new RegisterCommand(
            request.Email, request.Phone,
            request.Password, request.FirstName, request.LastName);

        var result = await _authService.RegisterAsync(command);

        if (result.IsFailure)
            return BadRequest(new ErrorResponse(result.Error!, 400));

        // Auto-create a wallet for the new user with default currency (NGN)
        var walletResult = await _walletService.EnsureWalletExistsAsync(result.Value!.UserId, "NGN");

        if (walletResult.IsFailure)
        {
            _logger.LogWarning("Failed to auto-create wallet for user {UserId}: {Error}",
                result.Value.UserId, walletResult.Error);
        }

        return Ok(Map(result.Value!));
    }

    [AllowAnonymous]
    [HttpPost("login")]
    [EnableRateLimiting("AuthLogin")]
    [ProducesResponseType(typeof(AuthResponse), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 401)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var result = await _authService.LoginAsync(new LoginCommand(request.Email, request.Password));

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
            return BadRequest(new ErrorResponse("Invalid or expired verification code.", 400));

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
            return BadRequest(new ErrorResponse("Cannot logout-all: token missing jti claim.", 400));

        var expClaim = User.FindFirst("exp")?.Value;
        if (expClaim is null || !long.TryParse(expClaim, out var expUnix))
            return BadRequest(new ErrorResponse("Cannot logout-all: token missing exp claim.", 400));

        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(expUnix).UtcDateTime;

        var result = await _authService.LogoutAllAsync(userId, jti, expiresAt);

        return result.IsSuccess
            ? Ok(new { message = "Logged out from all devices successfully" })
            : BadRequest(new ErrorResponse(result.Error!, 400));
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

    private static AuthResponse Map(AuthResult result) => new(
        result.AccessToken,
        result.RefreshToken,
        result.ExpiresAt,
        result.UserId,
        result.Email,
        result.FirstName,
        result.LastName,
        result.Roles);
}
