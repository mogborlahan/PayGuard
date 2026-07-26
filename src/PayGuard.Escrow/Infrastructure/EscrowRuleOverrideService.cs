using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Domain;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Checks for configurable rule overrides before the C# escrow service calls
/// into the F# compiled workflow engine. If an enabled override rule exists
/// for the given (statusCode, transitionName) pair, the transition is allowed
/// regardless of what the F# engine says.
///
/// This gives admins a UI to open or close specific transition paths without
/// modifying the F# source code and recompiling.
/// </summary>
public class EscrowRuleOverrideService
{
    private readonly EscrowDbContext _db;
    private readonly ILogger<EscrowRuleOverrideService> _logger;

    public EscrowRuleOverrideService(
        EscrowDbContext db,
        ILogger<EscrowRuleOverrideService> logger)
    {
        _db = db;
        _logger = logger;
    }

    /// <summary>
    /// Returns true if an enabled override rule exists that permits the given
    /// transition from the given status code. When true, the caller should
    /// bypass the F# engine's rejection for this specific transition.
    /// </summary>
    public async Task<bool> HasEnabledOverrideAsync(int fromStatusCode, string transitionName)
    {
        try
        {
            var rule = await _db.RuleDefinitions
                .Where(r => r.FromStatusCode == fromStatusCode
                         && r.TransitionName == transitionName
                         && r.IsEnabled
                         && r.IsOverride)
                .FirstOrDefaultAsync();

            if (rule is not null)
            {
                _logger.LogInformation(
                    "Rule override applied: from status {From} via transition '{Transition}' — allowed by rule {RuleId}",
                    fromStatusCode, transitionName, rule.Id);
                return true;
            }

            return false;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to check rule override for status {From}/{Transition}", fromStatusCode, transitionName);
            return false; // Fail open: allow F# engine to decide
        }
    }

    /// <summary>
    /// Returns all rule definitions (for admin UI display).
    /// </summary>
    public async Task<IReadOnlyList<RuleDefinition>> GetAllRulesAsync()
    {
        return await _db.RuleDefinitions
            .OrderBy(r => r.FromStatusCode)
            .ThenBy(r => r.TransitionName)
            .ToListAsync();
    }

    /// <summary>
    /// Toggles a rule's IsEnabled flag.
    /// </summary>
    public async Task<bool> ToggleRuleAsync(Guid ruleId, bool enabled, Guid updatedBy)
    {
        var rule = await _db.RuleDefinitions.FindAsync(ruleId);
        if (rule is null) return false;

        rule.Toggle(enabled, updatedBy);
        await _db.SaveChangesAsync();
        _logger.LogInformation("Rule {RuleId} toggled to {Enabled} by admin {AdminId}", ruleId, enabled, updatedBy);
        return true;
    }
}
