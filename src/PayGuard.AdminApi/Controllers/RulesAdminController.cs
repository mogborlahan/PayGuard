using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PayGuard.AdminApi.Authorization;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Shared.Extensions;

namespace PayGuard.AdminApi.Controllers;

/// <summary>
/// Admin endpoints for managing configurable escrow state transition rules.
/// Admins can view all rules and toggle individual overrides on/off.
/// </summary>
[Route("api/[controller]")]
[Authorize(Policy = Permissions.SystemConfigView)]
public class RulesAdminController : AdminBaseController
{
    private readonly EscrowRuleOverrideService _ruleService;
    private readonly ILogger<RulesAdminController> _logger;

    public RulesAdminController(
        EscrowRuleOverrideService ruleService,
        ILogger<RulesAdminController> logger)
    {
        _ruleService = ruleService;
        _logger = logger;
    }

    /// <summary>
    /// GET /api/v1/rules-admin — returns all rule definitions.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<RuleDefinitionResult>), 200)]
    public async Task<IActionResult> GetAll()
    {
        var rules = await _ruleService.GetAllRulesAsync();
        var results = rules.Select(Map).ToList();
        return Ok(results);
    }

    /// <summary>
    /// PUT /api/v1/rules-admin/{id}/toggle — enables or disables a rule.
    /// Requires SystemConfigEdit permission (SuperAdmin+).
    /// </summary>
    [HttpPut("{id:guid}/toggle")]
    [Authorize(Policy = Permissions.SystemConfigEdit)]
    [ProducesResponseType(200)]
    [ProducesResponseType(404)]
    public async Task<IActionResult> ToggleRule(Guid id, [FromBody] ToggleRuleRequest request)
    {
        var adminId = GetUserId();
        var success = await _ruleService.ToggleRuleAsync(id, request.Enabled, adminId);
        if (!success)
            return NotFound(new { error = "Rule not found" });

        _logger.LogInformation("Admin {AdminId} toggled rule {RuleId} to {Enabled}", adminId, id, request.Enabled);
        return Ok(new { id, enabled = request.Enabled });
    }

    private static RuleDefinitionResult Map(Escrow.Domain.RuleDefinition r) => new(
        r.Id, r.Label, r.FromStatusCode, r.TransitionName,
        r.ToStatusCode, r.IsEnabled, r.IsOverride, r.Notes,
        r.UpdatedBy, r.CreatedAt, r.UpdatedAt);
}

/// <summary>
/// Result model for rule definition (sent to admin UI).
/// </summary>
public record RuleDefinitionResult(
    Guid Id,
    string Label,
    int FromStatusCode,
    string TransitionName,
    int ToStatusCode,
    bool IsEnabled,
    bool IsOverride,
    string? Notes,
    Guid UpdatedBy,
    DateTime CreatedAt,
    DateTime UpdatedAt);

/// <summary>
/// Request to toggle a rule's enabled state.
/// </summary>
public record ToggleRuleRequest(bool Enabled);
