using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Provides health check endpoints for monitoring application and infrastructure status.
/// </summary>
[AllowAnonymous]
[ApiController]
[Route("api/[controller]")]
[DisableRateLimiting]
public class HealthController : ControllerBase
{
    [HttpGet]
    public IActionResult Get()
    {
        return Ok(new
        {
            status = "healthy",
            timestamp = DateTime.UtcNow,
            version = "1.0.0"
        });
    }
}
