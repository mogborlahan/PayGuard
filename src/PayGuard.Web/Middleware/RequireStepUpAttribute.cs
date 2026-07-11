using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using PayGuard.Web.Infrastructure;
using PayGuard.Shared.DTOs;

namespace PayGuard.Web.Middleware;

/// <summary>
/// Action filter that enforces step-up authentication for high-risk operations.
/// The client must include a valid step-up token in the <c>X-Step-Up-Token</c> header.
/// Step-up tokens are obtained via <c>POST /api/auth/step-up/verify</c> after OTP verification.
///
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
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        // Check for VPN-triggered step-up requirement (set by VpnDetectionMiddleware)
        if (context.HttpContext.Items.TryGetValue("RequireStepUp", out var vpnFlag) &&
            vpnFlag is true)
        {
            // VPN/proxy detected — enforce step-up by requiring a valid token
        }

        // Extract step-up token from header
        var token = context.HttpContext.Request.Headers["X-Step-Up-Token"].FirstOrDefault();

        if (string.IsNullOrEmpty(token))
        {
            var message = context.HttpContext.Items.ContainsKey("VPN_Detected")
                ? "Step-up authentication required due to VPN/proxy detection. Call POST /api/auth/step-up/initiate to start."
                : "Step-up authentication required. Call POST /api/auth/step-up/initiate to start.";

            context.Result = new ObjectResult(new ErrorResponse(message, 401))
            {
                StatusCode = 401
            };
            return;
        }

        // Get user ID from the authenticated request
        var userIdClaim = context.HttpContext.User.FindFirst(
            System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

        if (string.IsNullOrEmpty(userIdClaim) || !Guid.TryParse(userIdClaim, out var userId))
        {
            context.Result = new UnauthorizedResult();
            return;
        }

        // Validate the step-up token
        var stepUpService = context.HttpContext.RequestServices
            .GetRequiredService<RedisStepUpService>();

        var isValid = await stepUpService.ValidateStepUpTokenAsync(userId, token);

        if (!isValid)
        {
            context.Result = new ObjectResult(new ErrorResponse(
                "Step-up token is invalid or expired. Call POST /api/auth/step-up/initiate to get a new one.", 401))
            {
                StatusCode = 401
            };
            return;
        }

        // Token is valid — proceed with the action
        await next();
    }
}
