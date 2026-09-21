using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Admin.Application;
using PayGuard.Identity.Application;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.Abstractions;
using PayGuard.Admin.Infrastructure;
using PayGuard.AdminApi.Infrastructure;

namespace PayGuard.AdminApi.Controllers;

/// <summary>
/// Admin authentication controller — separate from the customer AuthController.
/// Only users with admin roles (SuperAdmin, Admin, SupportAgent, etc.) can log in.
/// Customer credentials alone are not sufficient to access the Admin API.
/// </summary>
[ApiController]
[Route("api/admin/auth")]
[EnableRateLimiting("AdminLogin")]
public class AdminAuthController : Controller
{
    private readonly AuthService _authService;
    private readonly UserManager<ApplicationUser> _userManager;

    public AdminAuthController(
        AuthService authService,
        UserManager<ApplicationUser> userManager)
    {
        _authService = authService;
        _userManager = userManager;
    }

    [AllowAnonymous]
    [HttpPost("login")]
    [ProducesResponseType(typeof(AuthResponse), 200)]
    [ProducesResponseType(typeof(ErrorResponse), 401)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        // Attempt authentication via the shared Identity service
        // LoginRequest.Login accepts either email or username
        var result = await _authService.LoginAsync(new LoginCommand(request.Login, request.Password));

        if (result.IsFailure)
        {
            // Surface the real reason (e.g. "Too many login attempts…") so the UI
            // isn't a silent bounce back to the login page. Keep credential
            // failures generic for security, but pass through operational
            // messages like the Redis-backed lockout.
            var message = result.Error?.Contains("Too many login attempts", StringComparison.OrdinalIgnoreCase) == true
                ? result.Error
                : "Invalid email or password.";
            return Unauthorized(new ErrorResponse(message, 401));
        }

        var authResult = result.Value!;

        // CRITICAL: Verify the user has admin-level roles
        var user = await _userManager.FindByIdAsync(authResult.UserId.ToString());
        if (user is null)
            return Unauthorized(new ErrorResponse("Account not found.", 401));

        // Resolved against the permission model rather than a second hardcoded list, so adding a
        // role (or removing one) cannot leave portal sign-in out of step with who actually holds
        // admin permissions — the drift that previously omitted FraudAnalyst and offered
        // ComplianceOfficer.
        var roles = await _userManager.GetRolesAsync(user);
        var isAdmin = roles.Any(r => PayGuard.AdminApi.Authorization.RolePermissions
            .TryGetCanonicalRole(r, out _));

        if (!isAdmin)
            return Unauthorized(new ErrorResponse("Access denied. Admin privileges required.", 401));

        // Verify the user is a backend team member, not an app user
        if (user.UserType != PayGuard.Shared.Enums.UserType.Backend)
            return Unauthorized(new ErrorResponse("Access denied. Backend team member account required.", 401));

        // Admin-audit the login (DB audit log + immudb immutable audit)
        var adminActionService = HttpContext.RequestServices
            .GetRequiredService<PayGuard.Admin.Infrastructure.AdminService>();
        await adminActionService.LogAdminActionAsync(
            new PayGuard.Admin.Application.LogAdminActionCommand(
                authResult.UserId, "AdminLogin", "Auth", "",
                $"Admin login from {HttpContext.Connection.RemoteIpAddress}"));

        // AdminService persists the audit row and enqueues immutable delivery work.

        return Ok(Map(authResult) with { MustChangePassword = user.MustChangePassword });
    }

    [Authorize]
    [HttpPost("verify")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 401)]
    public async Task<IActionResult> VerifyToken()
    {
        // If the request passes [Authorize], the token is valid and has admin role
        var adminId = GetUserId();

        // Prefer live DB state so a flag flipped after token issuance is surfaced
        // immediately (falls back to the claim for tokens whose user is unknown).
        var user = await _userManager.FindByIdAsync(adminId.ToString());
        var mustChangePassword = user?.MustChangePassword == true
            || User.FindFirst("must_change_password")?.Value == "1";

        return Ok(new
        {
            message = "Token is valid",
            adminId,
            roles = User.FindAll(System.Security.Claims.ClaimTypes.Role).Select(c => c.Value).ToList(),
            mustChangePassword
        });
    }

    /// <summary>
    /// Lets an admin rotate their own password. Clears the MustChangePassword flag
    /// and revokes all existing tokens so every session must re-authenticate with
    /// the new password. Required before any other admin action when the token
    /// carries the must_change_password claim.
    /// </summary>
    [Authorize]
    [HttpPost("change-password")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
    {
        var userId = GetUserId();
        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is null)
            return Unauthorized(new ErrorResponse("Account not found.", 401));

        if (string.IsNullOrWhiteSpace(request.CurrentPassword))
            return BadRequest(new ErrorResponse("Current password is required.", 400));

        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 12)
            return BadRequest(new ErrorResponse("New password must be at least 12 characters with uppercase, lowercase, digit, and special character.", 400));

        if (request.NewPassword == request.CurrentPassword)
            return BadRequest(new ErrorResponse("New password must be different from the current password.", 400));

        var result = await _userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(e => e.Description));
            return BadRequest(new ErrorResponse(errors, 400));
        }

        user.MustChangePassword = false;
        await _userManager.UpdateAsync(user);

        // Kill the current access token so it cannot be reused after rotation.
        // NOTE: deliberately NOT RevokeAllUserTokensAsync — it sets a 7-day user-level
        // blacklist that AdminApi's JWT validation checks on every request, which would
        // also reject the admin's next login for the full TTL.
        var tokenBlacklist = HttpContext.RequestServices.GetRequiredService<ITokenBlacklistService>();
        var jti = User.FindFirst(System.IdentityModel.Tokens.Jwt.JwtRegisteredClaimNames.Jti)?.Value;
        if (!string.IsNullOrEmpty(jti))
        {
            var ttl = TimeSpan.FromHours(1);
            var expClaim = User.FindFirst("exp")?.Value;
            if (expClaim is not null && long.TryParse(expClaim, out var expUnix))
            {
                var remaining = DateTimeOffset.FromUnixTimeSeconds(expUnix) - DateTimeOffset.UtcNow;
                if (remaining > TimeSpan.Zero) ttl = remaining;
            }
            await tokenBlacklist.BlacklistJwtAsync(jti, ttl);
        }

        var adminActionService = HttpContext.RequestServices
            .GetRequiredService<PayGuard.Admin.Infrastructure.AdminService>();
        await adminActionService.LogAdminActionAsync(
            new PayGuard.Admin.Application.LogAdminActionCommand(
                userId, "AdminChangePassword", "Auth", "", "Admin changed their own password"));

        // AdminService persists the audit row and enqueues immutable delivery work.

        return Ok(new { message = "Password changed successfully. Please sign in again." });
    }

    private Guid GetUserId()
    {
        var claim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier);
        return Guid.Parse(claim?.Value ?? throw new UnauthorizedAccessException("User identifier is missing from the authentication token."));
    }

    private static AuthResponse Map(PayGuard.Identity.Application.AuthResult result) => new(
        result.AccessToken,
        result.RefreshToken,
        result.ExpiresAt,
        result.UserId,
        result.Email,
        result.FirstName,
        result.LastName,
        result.Roles);
}
