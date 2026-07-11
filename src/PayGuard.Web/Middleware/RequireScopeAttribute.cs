using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using PayGuard.Shared.DTOs;

namespace PayGuard.Web.Middleware;

/// <summary>
/// Action filter that enforces scope-based authorization. The required scope
/// must be present in the JWT's <c>scope</c> claim (space-separated list of
/// OAuth2-style scopes like <c>escrow:release</c>, <c>escrow:cancel</c>).
///
/// Usage:
/// <code>
/// [RequireScope("escrow:release")]
/// [HttpPost("{id:guid}/release")]
/// public async Task&lt;IActionResult&gt; ReleaseFunds(Guid id, ...)
/// </code>
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public class RequireScopeAttribute : Attribute, IAsyncActionFilter
{
    private readonly string _requiredScope;

    public RequireScopeAttribute(string requiredScope)
    {
        _requiredScope = requiredScope;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        // Extract the space-separated scope claim from the JWT
        var scopeClaim = context.HttpContext.User.FindFirst("scope")?.Value;

        if (string.IsNullOrEmpty(scopeClaim))
        {
            context.Result = new ObjectResult(new ErrorResponse(
                "Access denied. No scopes found in token.", 403))
            {
                StatusCode = 403
            };
            return;
        }

        // Scopes are space-separated (standard OAuth2 format)
        var userScopes = scopeClaim.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (!userScopes.Contains(_requiredScope, StringComparer.Ordinal))
        {
            context.Result = new ObjectResult(new ErrorResponse(
                $"Access denied. Required scope: {_requiredScope}", 403))
            {
                StatusCode = 403
            };
            return;
        }

        await next();
    }
}
