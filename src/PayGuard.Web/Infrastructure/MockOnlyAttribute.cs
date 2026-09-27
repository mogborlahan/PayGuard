using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace PayGuard.Web.Infrastructure;

/// <summary>
/// Gates mock-only endpoints (mock flow controller, mock DTMF simulation) so they
/// return 404 in Production unless Mock:Enabled=true is explicitly configured.
/// Development and Staging environments are always allowed.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class MockOnlyAttribute : Attribute, IAuthorizationFilter
{
    /// <summary>
    /// The single source of truth for whether mock surfaces are available.
    /// <para>
    /// Both this filter and the client capability endpoint
    /// (<c>GET /api/v1/mockcapability/status</c>)
    /// call this, so the flag the web and mobile clients gate their mock UI on can never
    /// disagree with what the server actually serves. If these two ever diverge, the clients
    /// would either hide mock controls that work, or — far worse — show controls that 404.
    /// </para>
    /// </summary>
    public static bool IsEnabled(IHostEnvironment env, IConfiguration configuration)
        => env.IsDevelopment()
        || env.IsStaging()
        || string.Equals(configuration["Mock:Enabled"], "true", StringComparison.OrdinalIgnoreCase);

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var env = context.HttpContext.RequestServices.GetRequiredService<IHostEnvironment>();
        var config = context.HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        if (IsEnabled(env, config))
            return;

        context.Result = new NotFoundResult();
    }
}
