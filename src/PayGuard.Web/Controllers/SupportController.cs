using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Public endpoint exposing the configurable support contact details
/// (<c>Support:Email</c> / <c>Support:Url</c> from appsettings/env).
/// Used by the web and mobile clients to render Contact/Support cards
/// without hardcoding contact values in the frontend.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[AllowAnonymous]
public class SupportController : ControllerBase
{
    private readonly IConfiguration _configuration;

    public SupportController(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    /// <summary>
    /// Returns the configured support email and support center URL.
    /// Falls back to the default payguard.com values when not configured.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(200)]
    public IActionResult Get()
    {
        // Only return an absolute, well-formed URL — never a malformed or
        // potentially unsafe value (e.g. javascript:) from misconfigured config.
        var url = _configuration["Support:Url"] ?? "https://payguard.io/support";
        var safeUrl = Uri.TryCreate(url, UriKind.Absolute, out var parsed) ? parsed.ToString() : null;

        return Ok(new
        {
            email = _configuration["Support:Email"] ?? "support@payguard.com",
            url = safeUrl
        });
    }
}
