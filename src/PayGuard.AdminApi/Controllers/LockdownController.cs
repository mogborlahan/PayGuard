using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using PayGuard.Admin.Application;
using PayGuard.Admin.Infrastructure;
using PayGuard.AdminApi.Authorization;

namespace PayGuard.AdminApi.Controllers;

/// <summary>
/// System Lockdown Controller — allows SuperAdmins to freeze specific
/// platform capabilities during fraud/security incidents without taking
/// the entire system offline.
///
/// Lockdown aspects (each independently toggleable):
///   - registration    : Blocks new user account creation
///   - transactions    : Blocks new escrow transaction initiation
///   - withdrawals     : Reserved for future withdrawal blocking
///   - releases        : Blocks fund release/disbursement (except admin override)
///   - disputes        : Blocks new dispute filing
///   - global          : Master switch — enables all lockdowns at once
///
/// Each aspect is stored as a system configuration key (lockdown.{aspect})
/// and checked by LockdownMiddleware on relevant endpoints.
/// </summary>
[ApiController]
[Route("api/v1/admin/lockdown")]
[Authorize(Policy = "AdminOnly")]
[EnableRateLimiting("Global")]
public class LockdownController : AdminBaseController
{
    private readonly ConfigurationService _configService;
    private readonly AdminService _adminService;
    private readonly ILogger<LockdownController> _logger;

    public LockdownController(
        ConfigurationService configService,
        AdminService adminService,
        ILogger<LockdownController> logger)
    {
        _configService = configService;
        _adminService = adminService;
        _logger = logger;
    }

    /// <summary>
    /// Returns the current state of all lockdown aspects.
    /// </summary>
    [HttpGet("status")]
    [Authorize(Policy = Permissions.DashboardView)]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetStatus()
    {
        var aspects = new[] { "global", "registration", "transactions", "withdrawals", "releases", "disputes" };
        var results = new Dictionary<string, object>();

        foreach (var aspect in aspects)
        {
            var config = await _configService.GetConfigurationAsync($"lockdown.{aspect}");
            var isActive = config is { IsSuccess: true } && config.Value?.Value == "true";
            results[aspect] = new
            {
                enabled = isActive,
                configVersion = config?.Value?.Version ?? 1,
                updatedAt = config?.Value?.UpdatedAt
            };
        }

        var activeCount = results.Values.Count(r => ((dynamic)r).enabled == true);
        var globalActive = results.TryGetValue("global", out var g) && ((dynamic)g).enabled == true;

        return Ok(new
        {
            globalActive,
            activeAspects = activeCount,
            aspects = results,
            message = globalActive
                ? "⚠️ GLOBAL LOCKDOWN ACTIVE — All restricted operations are frozen."
                : activeCount > 0
                    ? $"⚠️ {activeCount} aspect(s) locked down."
                    : "✅ All systems normal. No lockdowns active."
        });
    }

    /// <summary>
    /// Toggles a specific lockdown aspect on or off.
    /// </summary>
    [HttpPost("toggle")]
    [Authorize(Policy = Permissions.SystemConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ToggleLockdown([FromBody] ToggleLockdownRequest request)
    {
        var validAspects = new[] { "global", "registration", "transactions", "withdrawals", "releases", "disputes" };
        if (!validAspects.Contains(request.Aspect))
            return BadRequest(new ErrorResponse($"Invalid lockdown aspect '{request.Aspect}'. Valid: {string.Join(", ", validAspects)}", 400));

        var key = $"lockdown.{request.Aspect}";
        var adminId = GetUserId();
        var newValue = request.Enable ? "true" : "false";

        var currentCfg = await _configService.GetConfigurationAsync(key);
        var expectedVersion = currentCfg is { IsSuccess: true } ? currentCfg.Value!.Version : 1;

        // Retry once on version conflict (concurrent updates)
        var setResult = await _configService.SetConfigurationAsync(new SetConfigurationCommand(
            key, newValue, request.Reason ?? $"Lockdown '{request.Aspect}' {(request.Enable ? "enabled" : "disabled")} by admin", adminId)
        {
            ExpectedVersion = expectedVersion,
            Tier = 2,
            IsSecret = false
        });

        if (setResult.IsFailure && setResult.Error?.Contains("version conflict") == true)
        {
            // Retry with fresh version
            var refreshedCfg = await _configService.GetConfigurationAsync(key);
            var refreshedVersion = refreshedCfg is { IsSuccess: true } ? refreshedCfg.Value!.Version : 1;
            setResult = await _configService.SetConfigurationAsync(new SetConfigurationCommand(
                key, newValue, request.Reason ?? $"Lockdown '{request.Aspect}' {(request.Enable ? "enabled" : "disabled")} by admin (retry)", adminId)
            {
                ExpectedVersion = refreshedVersion,
                Tier = 2,
                IsSecret = false
            });
        }

        if (setResult.IsFailure)
        {
            _logger.LogWarning("Lockdown toggle failed for '{Aspect}': {Error}", request.Aspect, setResult.Error);
            return BadRequest(new ErrorResponse(setResult.Error!, 400));
        }

        _logger.LogWarning("Lockdown '{Aspect}' set to {Value} by admin {AdminId}. Reason: {Reason}",
            request.Aspect, newValue, adminId, request.Reason ?? "No reason provided");

        await LogAdminActionAsync(adminId, "ToggleLockdown", "System", key,
            $"Lockdown '{request.Aspect}' = {newValue}. Reason: {request.Reason}");

        return Ok(new
        {
            aspect = request.Aspect,
            enabled = request.Enable,
            message = $"Lockdown '{request.Aspect}' {(request.Enable ? "activated" : "deactivated")}."
        });
    }

    /// <summary>
    /// Toggles the global lockdown — enables/disables all aspects at once.
    /// </summary>
    [HttpPost("global")]
    [Authorize(Policy = Permissions.SystemConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ToggleGlobalLockdown([FromBody] ToggleGlobalLockdownRequest request)
    {
        var adminId = GetUserId();
        var aspects = new[] { "registration", "transactions", "withdrawals", "releases", "disputes" };
        var results = new List<string>();

        foreach (var aspect in aspects)
        {
            var key = $"lockdown.{aspect}";
            var currentCfg = await _configService.GetConfigurationAsync(key);
            var expectedVersion = currentCfg is { IsSuccess: true } ? currentCfg.Value!.Version : 1;

            var setResult = await _configService.SetConfigurationAsync(new SetConfigurationCommand(
                key, request.Enable ? "true" : "false",
                $"Global lockdown {(request.Enable ? "activated" : "deactivated")} by admin", adminId)
            {
                ExpectedVersion = expectedVersion,
                Tier = 2,
                IsSecret = false
            });

            if (setResult.IsSuccess)
                results.Add(aspect);
        }

        // Also set the global flag itself
        var globalKey = "lockdown.global";
        var globalCfg = await _configService.GetConfigurationAsync(globalKey);
        var globalVersion = globalCfg is { IsSuccess: true } ? globalCfg.Value!.Version : 1;
        await _configService.SetConfigurationAsync(new SetConfigurationCommand(
            globalKey, request.Enable ? "true" : "false",
            $"Global lockdown {(request.Enable ? "activated" : "deactivated")} by admin", adminId)
        { ExpectedVersion = globalVersion, Tier = 2, IsSecret = false });

        var severity = request.Enable ? "CRITICAL" : "INFO";
        var actionLabel = request.Enable ? "ACTIVATED" : "DEACTIVATED";
        _logger.LogWarning("[{Severity}] Global lockdown {ActionLabel} by admin {AdminId}",
            severity, actionLabel, adminId);

        await LogAdminActionAsync(adminId, "GlobalLockdown", "System", "lockdown.global",
            $"Global lockdown {actionLabel}. Affected: {string.Join(", ", results)}");

        return Ok(new
        {
            globalEnabled = request.Enable,
            affectedAspects = results,
            message = request.Enable
                ? "🚨 GLOBAL LOCKDOWN ACTIVATED — All restricted operations are frozen."
                : "✅ Global lockdown deactivated — normal operations resumed."
        });
    }

    private async Task LogAdminActionAsync(Guid adminId, string action, string entityType, string entityId, string? details)
    {
        try { await _adminService.LogAdminActionAsync(new LogAdminActionCommand(adminId, action, entityType, entityId, details)); }
        catch { /* non-critical, don't fail the request */ }
    }
}

// ── Request DTOs ─────────────────────────────────────────────────────

public record ToggleLockdownRequest(string Aspect, bool Enable, string? Reason = null);
public record ToggleGlobalLockdownRequest(bool Enable, string? Reason = null);
