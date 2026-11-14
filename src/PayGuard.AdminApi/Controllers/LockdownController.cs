using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using PayGuard.Admin.Application;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.AdminApi.Authorization;
using PayGuard.Shared.DTOs;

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
///
/// RETIRED ASPECTS (permanently disabled, cannot be toggled):
///   - global          : Was the master switch
///   - releases        : Was fund release/disbursement blocking
///   - disputes        : Was new dispute filing blocking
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
    private static readonly string[] RetiredAspects = ["global", "releases", "disputes"];

    private readonly ConfigurationService _configService;
    private readonly AdminService _adminService;
    private readonly AdminDbContext _dbContext;
    private readonly ILogger<LockdownController> _logger;

    public LockdownController(
        ConfigurationService configService,
        AdminService adminService,
        AdminDbContext dbContext,
        ILogger<LockdownController> logger)
    {
        _configService = configService;
        _adminService = adminService;
        _dbContext = dbContext;
        _logger = logger;
    }

    /// <summary>
    /// Returns the current state of all lockdown aspects.
    /// Retired aspects (global, releases, disputes) always show as disabled.
    /// </summary>
    [HttpGet("status")]
    [Authorize(Policy = Permissions.DashboardView)]
    [ProducesResponseType(200)]
    public async Task<IActionResult> GetStatus()
    {
        // Force-disable any retired aspects that may still be active in the DB
        await DisableRetiredAspectsAsync();

        var aspects = new[] { "registration", "transactions", "withdrawals" };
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

        // Always report retired aspects as disabled
        foreach (var retired in RetiredAspects)
            results[retired] = new { enabled = false, configVersion = 0, updatedAt = (DateTime?)null };

        var activeCount = results.Values.Count(r => ((dynamic)r).enabled == true);
        var globalActive = false;

        return Ok(new
        {
            globalActive,
            activeAspects = activeCount,
            aspects = results,
            message = activeCount > 0
                ? $"⚠️ {activeCount} aspect(s) locked down."
                : "✅ All systems normal. No lockdowns active."
        });
    }

    /// <summary>
    /// Forces retired lockdown aspects to "false" in the database using raw SQL,
    /// bypassing the config service version checks that were causing database errors.
    /// </summary>
    private async Task DisableRetiredAspectsAsync()
    {
        foreach (var aspect in RetiredAspects)
        {
            var key = $"lockdown.{aspect}";
            try
            {
                await _dbContext.Database.ExecuteSqlRawAsync(
                    "UPDATE admin.system_configurations SET \"Value\" = 'false', \"Version\" = \"Version\" + 1 WHERE \"Key\" = {0} AND \"Value\" != 'false'",
                    key);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to force-disable retired lockdown {Key} (non-critical)", key);
            }
        }
    }

    /// <summary>
    /// Toggles a specific lockdown aspect on or off.
    /// Retired aspects (global, releases, disputes) cannot be toggled.
    /// </summary>
    [HttpPost("toggle")]
    [Authorize(Policy = Permissions.SystemConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(typeof(ErrorResponse), 400)]
    public async Task<IActionResult> ToggleLockdown([FromBody] ToggleLockdownRequest request)
    {
        if (RetiredAspects.Contains(request.Aspect))
            return BadRequest(new ErrorResponse($"Lockdown aspect '{request.Aspect}' has been retired and cannot be toggled.", 400));

        var validAspects = new[] { "registration", "transactions", "withdrawals" };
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

        // lockdown.* is a Tier 2 (Sensitive) key, so SetConfigurationAsync does NOT
        // apply the change — it queues it for a second SuperAdmin's approval. Reporting
        // the requested value as if it were live told the operator a kill switch was off
        // while it was still active (and hid a stuck pending approval behind a 200 OK),
        // so a pending change is surfaced explicitly with the UNCHANGED current state.
        var change = setResult.Value!;
        if (IsPendingApproval(change))
        {
            var currentlyEnabled = currentCfg is {IsSuccess: true} && currentCfg.Value!.Value == "true";

            _logger.LogWarning(
                "Lockdown '{Aspect}' change is PENDING approval (request {ApprovalId}) — '{Aspect}' remains {State}. Requested by admin {AdminId}.",
                request.Aspect, change.ApprovalId, request.Aspect,
                currentlyEnabled ? "enabled" : "disabled", adminId);

            // Action/entity stay 'ToggleLockdown'/'lockdown.{aspect}' — the audit contract
            // keys off them — while the details record that it is only pending.
            await LogAdminActionAsync(adminId, "ToggleLockdown", "System", key,
                $"Lockdown '{request.Aspect}' = {newValue} PENDING APPROVAL " +
                $"(tier 2 — requires a second SuperAdmin). Reason: {request.Reason}");

            return Ok(new
            {
                aspect = request.Aspect,
                enabled = currentlyEnabled, // unchanged until a second SuperAdmin approves
                pendingApproval = true,
                approvalId = change.ApprovalId,
                message = $"Lockdown '{request.Aspect}' change is pending approval — a second " +
                          "SuperAdmin must approve it before it takes effect."
            });
        }

        _logger.LogWarning("Lockdown '{Aspect}' set to {Value} by admin {AdminId}. Reason: {Reason}",
            request.Aspect, newValue, adminId, request.Reason ?? "No reason provided");

        await LogAdminActionAsync(adminId, "ToggleLockdown", "System", key,
            $"Lockdown '{request.Aspect}' = {newValue}. Reason: {request.Reason}");

        return Ok(new
        {
            aspect = request.Aspect,
            enabled = request.Enable,
            pendingApproval = false,
            message = $"Lockdown '{request.Aspect}' {(request.Enable ? "activated" : "deactivated")}."
        });
    }

    /// <summary>
    /// True when a change was queued for maker-checker approval instead of being
    /// applied (Tier 2/3). Callers must not report such a change as live.
    /// </summary>
    private static bool IsPendingApproval(ConfigurationChangeResult change)
        => string.Equals(change.Status, "pending_approval", StringComparison.OrdinalIgnoreCase);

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
        var aspects = new[] { "registration", "transactions", "withdrawals" };
        var appliedAspects = new List<string>();
        var pendingAspects = new List<string>();
        var targetValue = request.Enable ? "true" : "false";

        foreach (var aspect in aspects)
        {
            var key = $"lockdown.{aspect}";
            var currentCfg = await _configService.GetConfigurationAsync(key);
            var expectedVersion = currentCfg is { IsSuccess: true } ? currentCfg.Value!.Version : 1;

            var setResult = await _configService.SetConfigurationAsync(new SetConfigurationCommand(
                key, targetValue,
                $"Global lockdown {(request.Enable ? "activated" : "deactivated")} by admin", adminId)
            {
                ExpectedVersion = expectedVersion,
                Tier = 2,
                IsSecret = false
            });

            if (!setResult.IsSuccess) continue;

            // Every lockdown.* key is Tier 2, so a "successful" call normally means the
            // change is queued — counting that as affected would announce a global
            // lockdown as active/cleared when nothing was applied. See ToggleLockdown.
            if (IsPendingApproval(setResult.Value!))
                pendingAspects.Add(aspect);
            else
                appliedAspects.Add(aspect);
        }

        // Also set the global flag itself
        var globalKey = "lockdown.global";
        var globalCfg = await _configService.GetConfigurationAsync(globalKey);
        var globalVersion = globalCfg is { IsSuccess: true } ? globalCfg.Value!.Version : 1;
        var globalSetResult = await _configService.SetConfigurationAsync(new SetConfigurationCommand(
            globalKey, targetValue,
            $"Global lockdown {(request.Enable ? "activated" : "deactivated")} by admin", adminId)
        { ExpectedVersion = globalVersion, Tier = 2, IsSecret = false });

        var globalPending = globalSetResult.IsSuccess && IsPendingApproval(globalSetResult.Value!);
        var pending = globalPending || pendingAspects.Count > 0;
        var currentGlobalEnabled = globalCfg is {IsSuccess: true} && globalCfg.Value!.Value == "true";

        if (pending)
        {
            _logger.LogWarning(
                "Global lockdown {ActionLabel} by admin {AdminId} is PENDING approval (applied: [{Applied}]; pending: [{Pending}]).",
                request.Enable ? "activation" : "deactivation", adminId,
                string.Join(", ", appliedAspects), string.Join(", ", pendingAspects));

            await LogAdminActionAsync(adminId, "GlobalLockdown", "System", globalKey,
                $"Global lockdown {(request.Enable ? "activation" : "deactivation")} PENDING APPROVAL (tier 2). " +
                $"Applied: [{string.Join(", ", appliedAspects)}]; pending: [{string.Join(", ", pendingAspects)}]");

            return Ok(new
            {
                globalEnabled = currentGlobalEnabled, // unchanged until a second SuperAdmin approves
                affectedAspects = appliedAspects,
                pendingAspects,
                pendingApproval = true,
                message = "Global lockdown change is pending approval — a second SuperAdmin must " +
                          "approve it before it takes effect."
            });
        }

        var severity = request.Enable ? "CRITICAL" : "INFO";
        var actionLabel = request.Enable ? "ACTIVATED" : "DEACTIVATED";
        _logger.LogWarning("[{Severity}] Global lockdown {ActionLabel} by admin {AdminId}",
            severity, actionLabel, adminId);

        await LogAdminActionAsync(adminId, "GlobalLockdown", "System", "lockdown.global",
            $"Global lockdown {actionLabel}. Affected: {string.Join(", ", appliedAspects)}");

        return Ok(new
        {
            globalEnabled = request.Enable,
            affectedAspects = appliedAspects,
            pendingAspects,
            pendingApproval = false,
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
