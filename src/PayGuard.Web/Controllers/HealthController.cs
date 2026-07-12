using Microsoft.AspNetCore.Mvc;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Provides lightweight health check endpoints for monitoring and load balancers.
/// <c>/api/health</c> returns a simple "Healthy" response without dependencies.
/// <c>/api/health/ready</c> (middleware-based, mapped in Program.cs) performs full
/// dependency checks (PostgreSQL, Redis).
///
/// Note: This controller is excluded from the <c>api/v1/</c> route prefix convention
/// so the route is <c>/api/health</c>, not <c>/api/v1/health</c>. The readiness check
/// is handled by <c>app.MapHealthChecks("/api/health/ready")</c> in Program.cs.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[ApiExplorerSettings(IgnoreApi = true)]
public class HealthController : ControllerBase
{
    /// <summary>
    /// Lightweight health check that always returns 200 OK.
    /// Suitable for load balancer health probes that don't need
    /// dependency verification.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(200)]
    public IActionResult Get()
    {
        return Ok(new { status = "Healthy", timestamp = DateTime.UtcNow });
    }
}
