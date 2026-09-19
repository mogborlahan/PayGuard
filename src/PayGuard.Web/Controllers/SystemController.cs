using Microsoft.AspNetCore.Mvc;
using PayGuard.Admin.Infrastructure;
using PayGuard.Web.Middleware;

namespace PayGuard.Web.Controllers;

/// <summary>
/// Public system-state endpoints for client apps.
///
/// <c>GET /api/v1/system/lockdown</c> reports the *current* lockdown state from configuration.
/// Clients used to infer lockdown purely from a failed operation: a single 503 set a
/// permanent "System Lockdown Active" banner with no way to learn it had been lifted.
/// This endpoint is the authoritative source, and because the lockdown middleware only
/// gates POST/PUT/DELETE it always answers 200 (even while a lockdown is in force).
/// </summary>
[ApiController]
[Route("api/[controller]")]
public class SystemController : ControllerBase
{
    /// <summary>Never an aspect — it is the emergency override credential, not a kill switch.</summary>
    private const string BypassTokenKey = "lockdown.bypass_token";

    private readonly ConfigurationService _configService;
    private readonly ILogger<SystemController> _logger;

    public SystemController(ConfigurationService configService, ILogger<SystemController> logger)
    {
        _configService = configService;
        _logger = logger;
    }

    /// <summary>
    /// Returns the active lockdown aspects and whether a global lockdown is in force.
    /// Aspect names are the ones the lockdown middleware can enforce, so a client can tell
    /// the user which operations are actually restricted.
    /// </summary>
    [HttpGet("lockdown")]
    [ProducesResponseType(typeof(LockdownStatusResponse), 200)]
    public async Task<IActionResult> GetLockdownStatus()
    {
        var result = await _configService.GetConfigurationsByPrefixAsync("lockdown.");

        if (result.IsFailure)
        {
            // Fail open for *reporting* only: this endpoint's failure must never be read as
            // "locked down". Enforcement is unaffected — the middleware reads config directly.
            _logger.LogWarning("Could not read lockdown configuration: {Error}", result.Error);
            return Ok(new LockdownStatusResponse(false, [], false, DateTime.UtcNow));
        }

        var byKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var config in result.Value!)
        {
            if (string.Equals(config.Key, BypassTokenKey, StringComparison.OrdinalIgnoreCase))
                continue;
            byKey[config.Key] = config.Value;
        }

        var global = byKey.TryGetValue(LockdownMiddleware.GlobalLockdownKey, out var globalValue)
            && IsEnabled(globalValue);

        var aspects = LockdownMiddleware.EnforcedAspects
            .Where(aspect => byKey.TryGetValue($"lockdown.{aspect}", out var value) && IsEnabled(value))
            .ToList();

        return Ok(new LockdownStatusResponse(global, aspects, global || aspects.Count > 0, DateTime.UtcNow));
    }

    /// <summary>Lockdown flags are literal "true"/"false" strings in configuration.</summary>
    private static bool IsEnabled(string? value) =>
        string.Equals(value?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Lockdown state as reported to client apps.
/// <paramref name="Global"/> means every gated operation is restricted;
/// <paramref name="Aspects"/> lists the individual restricted areas.
/// </summary>
public record LockdownStatusResponse(
    bool Global,
    IReadOnlyList<string> Aspects,
    bool Active,
    DateTime CheckedAt);
