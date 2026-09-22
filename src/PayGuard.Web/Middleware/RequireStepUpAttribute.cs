using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using PayGuard.Identity.Domain;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.DTOs;

namespace PayGuard.Web.Middleware;

/// <summary>
/// Action filter that enforces step-up authentication for high-risk operations.
/// The client must include a valid step-up token in the <c>X-Step-Up-Token</c> header,
/// OR provide their password in the <c>X-Step-Up-Password</c> header as an alternative.
/// Step-up tokens are obtained via <c>POST /api/v1/auth/step-up/verify</c> after OTP verification.
///
/// Supports optional action scoping via <c>[RequireStepUp(ActionType = "change_password")]</c>.///
/// Usage:
/// <code>
/// [RequireStepUp]
/// [HttpPost("{id:guid}/release")]
/// public async Task&lt;IActionResult&gt; ReleaseFunds(Guid id, ...)
/// </code>
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = false)]
public class RequireStepUpAttribute : Attribute, IAsyncActionFilter
{
    /// <summary>Optional action type to scope the step-up token (e.g., "change_password", "open_dispute").</summary>
    public string? ActionType { get; set; }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        // Get user ID from the authenticated request
        var userIdClaim = context.HttpContext.User.FindFirst(
            System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

        if (string.IsNullOrEmpty(userIdClaim) || !Guid.TryParse(userIdClaim, out var userId))
        {
            context.Result = new UnauthorizedResult();
            return;
        }

        var stepUpService = context.HttpContext.RequestServices
            .GetRequiredService<IStepUpService>();

        // Option 1: Check for password-based step-up (X-Step-Up-Password header)
        var password = context.HttpContext.Request.Headers["X-Step-Up-Password"].FirstOrDefault();
        if (!string.IsNullOrEmpty(password))
        {
            var userManager = context.HttpContext.RequestServices
                .GetRequiredService<UserManager<ApplicationUser>>();
            var user = await userManager.FindByIdAsync(userId.ToString());

            if (user is not null && await userManager.CheckPasswordAsync(user, password))
            {
                // Password verified — allow the action without OTP token
                await next();
                return;
            }

            // Password was provided but incorrect — don't fall through to token check
            context.Result = new ObjectResult(new ErrorResponse(
                "Step-up password verification failed. Try again or use POST /api/v1/auth/step-up/initiate for OTP.", 401))
            {
                StatusCode = 401
            };
            return;
        }

        // Option 2: Check for OTP-based step-up token (X-Step-Up-Token header)
        var token = context.HttpContext.Request.Headers["X-Step-Up-Token"].FirstOrDefault();

        if (string.IsNullOrEmpty(token))
        {
            var isVpnDetected = context.HttpContext.Items.ContainsKey("VPN_Detected");
            var message = isVpnDetected
                ? "Step-up authentication required due to VPN/proxy detection. Provide X-Step-Up-Password header or call POST /api/v1/auth/step-up/initiate."
                : "Step-up authentication required. Provide X-Step-Up-Password header or call POST /api/v1/auth/step-up/initiate.";

            context.Result = new ObjectResult(new ErrorResponse(message, 401))
            {
                StatusCode = 401
            };
            return;
        }

        // Validate the step-up token (optionally action-scoped)
        var isValid = await stepUpService.ValidateStepUpTokenAsync(userId, token, ActionType);

        if (!isValid)
        {
            var scopeMsg = !string.IsNullOrEmpty(ActionType)
                ? $" for action '{ActionType}'"
                : string.Empty;
            context.Result = new ObjectResult(new ErrorResponse(
                $"Step-up token is invalid or expired{scopeMsg}. Call POST /api/v1/auth/step-up/initiate to get a new one.", 401))
            {
                StatusCode = 401
            };
            return;
        }

        // Token is valid — proceed with the action
        await next();
    }
}
