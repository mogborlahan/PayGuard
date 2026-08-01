using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using PayGuard.Shared.DTOs;

namespace PayGuard.AdminApi.Infrastructure;

/// <summary>
/// Blocks admin API actions while the authenticated admin's token carries the
/// <c>must_change_password</c> claim (i.e. their password has not yet been rotated),
/// except for the admin auth endpoints that implement login/verify/change-password.
/// This enforces the MustChangePassword flag set by the bootstrap/admin-user seeding.
/// </summary>
public sealed class MustChangePasswordFilter : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var mustChange = string.Equals(
            context.HttpContext.User.FindFirst("must_change_password")?.Value,
            "1", StringComparison.Ordinal);

        if (mustChange && !IsExempt(context.ActionDescriptor))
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

    private static bool IsExempt(ActionDescriptor descriptor)
        => descriptor is ControllerActionDescriptor cad
           && string.Equals(cad.ControllerName, "AdminAuth", StringComparison.Ordinal);
}
