using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using PayGuard.Identity.Domain;
using PayGuard.Shared.DTOs;

namespace PayGuard.AdminApi.Infrastructure;

/// <summary>
/// Blocks admin API actions while the signed-in admin must change their password,
/// except for the admin auth endpoints that implement login/verify/change-password.
///
/// Enforcement is <b>live</b>: the token's <c>must_change_password</c> claim is the
/// fast path, but the user's current flag is also read from the database so a flag
/// flipped <em>after</em> a token was issued takes effect immediately on that token.
/// This closes the gap where a token minted before the flag was set would otherwise
/// bypass the enforcement until re-login.
/// </summary>
public sealed class MustChangePasswordFilter : IAsyncActionFilter
{
    private readonly UserManager<ApplicationUser> _userManager;

    public MustChangePasswordFilter(UserManager<ApplicationUser> userManager)
    {
        _userManager = userManager;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        // Exempt endpoints skip the check entirely (no DB hit on auth routes).
        if (!IsExempt(context.ActionDescriptor) && await MustChangePasswordAsync(context.HttpContext))
        {
            context.Result = new ObjectResult(new ErrorResponse(
                "You must change your password before continuing.", 403))
            {
                StatusCode = 403
            };
            return;
        }

        await next();
    }

    private async Task<bool> MustChangePasswordAsync(HttpContext httpContext)
    {
        var user = httpContext.User;

        // Fast path: the token was issued while the flag was already set.
        if (string.Equals(user.FindFirst("must_change_password")?.Value, "1", StringComparison.Ordinal))
            return true;

        // Anonymous endpoints (e.g. login) have no principal to check.
        if (user.Identity?.IsAuthenticated != true)
            return false;

        // Live DB check: the flag may have been set AFTER this token was issued.
        // A single PK lookup per admin request is the cost of immediate enforcement.
        var sub = user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(sub, out var userId))
            return false;

        var dbUser = await _userManager.FindByIdAsync(userId.ToString());
        return dbUser?.MustChangePassword == true;
    }

    private static bool IsExempt(ActionDescriptor descriptor)
        => descriptor is ControllerActionDescriptor cad
           && string.Equals(cad.ControllerName, "AdminAuth", StringComparison.Ordinal);
}
