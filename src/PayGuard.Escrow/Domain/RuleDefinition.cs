namespace PayGuard.Escrow.Domain;

/// <summary>
/// Configurable override for an escrow state transition rule.
/// When <see cref="IsEnabled"/> is true, the named transition is ALLOWED from the
/// source state, bypassing the hardcoded F# engine check for that specific path.
///
/// This enables admins to open or close specific transition paths without
/// modifying the F# compiled workflow. The C# <c>EscrowRuleOverrideService</c>
/// checks for overrides before calling <c>Workflows.applyTransitionByCode</c>.
///
/// Database-backed — stored in <c>escrow.rule_definitions</c> table.
/// </summary>
public class RuleDefinition
{
    /// <summary>Unique identifier.</summary>
    public Guid Id { get; private set; }

    /// <summary>Human-readable label (e.g., "Allow early refund from InProgress").</summary>
    public string Label { get; private set; } = string.Empty;

    /// <summary>
    /// The source state as an integer matching TransactionStatus enum (0-12).
    /// e.g., 0 = Created, 1 = AwaitingFunding, 2 = Funded, 3 = InProgress, etc.
    /// </summary>
    public int FromStatusCode { get; private set; }

    /// <summary>
    /// The transition name (e.g., "fund", "start_delivery", "confirm_delivery",
    /// "release", "refund", "cancel", "dispute", "resolve_seller", "resolve_buyer").
    /// Must match the transition names in Workflows.fs parseTransition.
    /// </summary>
    public string TransitionName { get; private set; } = string.Empty;

    /// <summary>
    /// The target state as an integer matching TransactionStatus enum.
    /// Only used for display/UI purposes — the actual transition is validated
    /// by the F# engine or bypassed entirely when IsOverride is true.
    /// </summary>
    public int ToStatusCode { get; private set; }

    /// <summary>
    /// Whether this rule is active. When enabled, the transition from
    /// FromStatusCode using TransitionName is permitted.
    /// When disabled, the F# engine's default logic applies.
    /// </summary>
    public bool IsEnabled { get; private set; }

    /// <summary>
    /// If true, this rule is an OVERRIDE — it allows a transition that the
    /// F# engine would normally reject. If false, this rule is informational
    /// (documenting what the F# engine already allows).
    /// </summary>
    public bool IsOverride { get; private set; }

    /// <summary>Admin note explaining why this override exists.</summary>
    public string? Notes { get; private set; }

    /// <summary>Who created/modified this rule.</summary>
    public Guid UpdatedBy { get; private set; }

    /// <summary>When this rule was created.</summary>
    public DateTime CreatedAt { get; private set; }

    /// <summary>When this rule was last modified.</summary>
    public DateTime UpdatedAt { get; private set; }

    private RuleDefinition() { }

    public RuleDefinition(
        string label,
        int fromStatusCode,
        string transitionName,
        int toStatusCode,
        bool isEnabled,
        bool isOverride,
        string? notes,
        Guid updatedBy)
    {
        Id = Guid.NewGuid();
        Label = label;
        FromStatusCode = fromStatusCode;
        TransitionName = transitionName;
        ToStatusCode = toStatusCode;
        IsEnabled = isEnabled;
        IsOverride = isOverride;
        Notes = notes;
        UpdatedBy = updatedBy;
        CreatedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>Toggle this rule on/off.</summary>
    public void Toggle(bool enabled, Guid updatedBy)
    {
        IsEnabled = enabled;
        UpdatedBy = updatedBy;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>Update the notes on this rule.</summary>
    public void UpdateNotes(string? notes, Guid updatedBy)
    {
        Notes = notes;
        UpdatedBy = updatedBy;
        UpdatedAt = DateTime.UtcNow;
    }
}
