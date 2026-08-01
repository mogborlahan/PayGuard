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
    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var env = context.HttpContext.RequestServices.GetRequiredService<IHostEnvironment>();
        if (env.IsDevelopment() || env.IsStaging())
            return;

        var config = context.HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        if (string.Equals(config["Mock:Enabled"], "true", StringComparison.OrdinalIgnoreCase))
            return;

        context.Result = new NotFoundResult();
    }
}
