using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.Web.Infrastructure;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Advertises whether this environment serves mock surfaces, so the web and mobile clients can
/// hide their mock entry points instead of rendering controls that 404.
/// </summary>
/// <remarks>
/// Deliberately <b>not</b> decorated with <see cref="MockOnlyAttribute"/>. This endpoint must
/// answer truthfully in Production — a 404 here would be ambiguous (route missing? server down?
/// mock disabled?) and every client would have to guess. Returning <c>{ enabled: false }</c> is
/// unambiguous and leaks nothing: "mock is off" is not a secret.
///
/// The answer is computed from <see cref="MockOnlyAttribute.IsEnabled"/>, the same predicate the
/// filter itself uses, so this cannot drift from the real gate. The AdminApi mock controller
/// reads the same <c>Mock:Enabled</c> key and the same environment rules, so the single flag
/// covers every mock surface across the solution.
///
/// Routed <c>api/[controller]</c> like the rest of the API. <c>VersionPrefixConvention</c>
/// prepends <c>api/v1/</c> to any controller route starting with <c>api/</c>, so the reachable
/// path is <c>GET /api/v1/mockcapability/status</c>. It is deliberately not excluded the way
/// <c>Health</c> is — clients need this one to gate their UI, and hiding the capability behind a
/// versionless path would make it easy to miss.
/// </remarks>
[ApiController]
[Route("api/[controller]")]
[AllowAnonymous]
[Produces("application/json")]
public sealed class MockCapabilityController : ControllerBase
{
    /// <summary>Current mock capability. Safe to call unauthenticated — the shell gates before login.</summary>
    [HttpGet("status")]
    [ProducesResponseType(typeof(MockCapabilityStatus), StatusCodes.Status200OK)]
    public IActionResult Status()
    {
        var env = HttpContext.RequestServices.GetRequiredService<IHostEnvironment>();
        var config = HttpContext.RequestServices.GetRequiredService<IConfiguration>();
        return Ok(new MockCapabilityStatus(MockOnlyAttribute.IsEnabled(env, config)));
    }
}

/// <param name="Enabled">
/// True when this environment serves mock endpoints. When false, clients must render no mock
/// controls at all — not disabled ones, none.
/// </param>
public sealed record MockCapabilityStatus(bool Enabled);
