using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using PayGuard.Shared.DTOs;

namespace PayGuard.Web.Middleware;

/// <summary>
/// Action filter that enforces role-based authorization. The authenticated
/// user's active role (the JWT's <c>ClaimTypes.Role</c> claim — e.g.
/// <c>Seller</c>, <c>Buyer</c>) must match the required role.
///
/// This is the role-based counterpart of <see cref="RequireScopeAttribute"/>:
/// scopes distinguish operation categories while roles distinguish the active
/// view/mode (e.g. seller-only escrow creation). Note that both Buyer and
/// Seller roles carry the <c>escrow:create</c> scope, so scope checks alone
/// cannot enforce seller-only features — role checks can.
///
/// Usage:
/// <code>
/// [RequireRole("Seller")]
/// [HttpPost]
/// public async Task&lt;IActionResult&gt; Create(...)
/// </code>
/// </summary>
[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class, AllowMultiple = true)]
public class RequireRoleAttribute : Attribute, IAsyncActionFilter
{
    private readonly string _requiredRole;

    /// <summary>The role the authenticated user must be in.</summary>
    public string RequiredRole => _requiredRole;

    public RequireRoleAttribute(string requiredRole)
    {
        _requiredRole = requiredRole;
    }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        // IsInRole reads ClaimTypes.Role, which the JWT sets to the active role
        // (JwtService) and the TestAuthHandler sets from the 'role' field.
        if (!context.HttpContext.User.IsInRole(_requiredRole))
        {
            context.Result = new ObjectResult(new ErrorResponse(
                $"Access denied. Required role: {_requiredRole}", 403))
            {
                StatusCode = 403
            };
            return;
        }

        await next();
    }
}
