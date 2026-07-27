using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Admin.Application;
using PayGuard.Identity.Application;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Extensions;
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
    private readonly ImmuDbAuditService _immudb;

    public AdminAuthController(
        AuthService authService,
        UserManager<ApplicationUser> userManager,
        ImmuDbAuditService immudb)
    {
        _authService = authService;
        _userManager = userManager;
        _immudb = immudb;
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
            return Unauthorized(new ErrorResponse("Invalid email or password.", 401));

        var authResult = result.Value!;

        // CRITICAL: Verify the user has admin-level roles
        var user = await _userManager.FindByIdAsync(authResult.UserId.ToString());
        if (user is null)
            return Unauthorized(new ErrorResponse("Account not found.", 401));

        var roles = await _userManager.GetRolesAsync(user);
        var isAdmin = roles.Any(r => r is "SuperAdmin" or "Admin" or "SupportAgent"
            or "FraudAnalyst" or "Auditor" or "Viewer");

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

        // immudb immutable audit (fire-and-forget, never blocks response)
        _ = _immudb.WriteAuditAsync(
            authResult.UserId, "AdminLogin", "Auth", "",
            $"Admin login from {HttpContext.Connection.RemoteIpAddress}");

        return Ok(Map(authResult));
    }

    [Authorize]
    [HttpPost("verify")]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 401)]
    public IActionResult VerifyToken()
    {
        // If the request passes [Authorize], the token is valid and has admin role
        var adminId = GetUserId();
        return Ok(new
        {
            message = "Token is valid",
            adminId,
            roles = User.FindAll(System.Security.Claims.ClaimTypes.Role).Select(c => c.Value).ToList()
        });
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
