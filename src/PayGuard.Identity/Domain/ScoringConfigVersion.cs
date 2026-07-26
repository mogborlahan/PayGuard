namespace PayGuard.Identity.Domain;

/// <summary>
/// Versioned scoring configuration. Never edited in place — changes require a new version
/// with two-person approval (created_by + approved_by).
/// Every ledger entry references the version that was active at creation time.
/// </summary>
public class ScoringConfigVersion
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Human-readable label, e.g. "v1.0-initial" or "v2.0-adjusted-curves".</summary>
    public string VersionLabel { get; set; } = string.Empty;

    // ── Base score params ────────────────────────────────────────
    /// <summary>Default score assigned to new users with insufficient history (&lt;5 transactions).</summary>
    public int DefaultNewUserScore { get; set; } = 50;

    /// <summary>Number of transactions to consider in the rolling window.</summary>
    public int RollingWindowTransactionCount { get; set; } = 30;

    /// <summary>Number of days for the rolling window.</summary>
    public int RollingWindowDays { get; set; } = 90;

    // ── Volume modifier ──────────────────────────────────────────
    /// <summary>Maximum volume modifier as a multiplier (e.g., 0.5 = ±50% adjustment).</summary>
    public decimal VolumeModifierMax { get; set; } = 0.5m;

    // ── Dispute penalty curve ────────────────────────────────────
    /// <summary>Maximum absolute penalty from disputes (points deducted).</summary>
    public int DisputeMaxPenalty { get; set; } = 60;

    /// <summary>Curve steepness factor (k). Higher = curve saturates faster with more disputes.</summary>
    public decimal DisputeCurveK { get; set; } = 0.5m;

    // ── Severity multipliers ─────────────────────────────────────
    public decimal SeverityMinorQualityComplaint { get; set; } = 0.5m;
    public decimal SeverityItemNotAsDescribed { get; set; } = 1.0m;
    public decimal SeverityNonDeliveryConfirmed { get; set; } = 1.75m;
    public decimal SeverityConfirmedFraud { get; set; } = 3.0m;

    // ── Experience dampening ─────────────────────────────────────
    /// <summary>Floor for dampening multiplier (never goes below this).</summary>
    public decimal ExperienceDampeningFloor { get; set; } = 0.7m;
    /// <summary>Decay rate for dampening as transactions increase.</summary>
    public decimal ExperienceDampeningDecayRate { get; set; } = 0.15m;

    // ── KYC boost ────────────────────────────────────────────────
    /// <summary>Flat additive boost for KYC verification.</summary>
    public int KycBoostValue { get; set; } = 10;

    // ── Standing tier thresholds (lower bound inclusive) ─────────
    public int TierPoorMax { get; set; } = 29;
    public int TierFairMax { get; set; } = 54;
    public int TierGoodMax { get; set; } = 74;
    public int TierStrongMax { get; set; } = 89;
    // Excellent = 90-100

    /// <summary>Hysteresis band: points of dead zone at each boundary.</summary>
    public int HysteresisBand { get; set; } = 2;

    // ── Tier-drop cap ────────────────────────────────────────────
    /// <summary>Maximum number of tier levels a single event can drop the displayed tier.</summary>
    public int MaxTierDropPerSingleEvent { get; set; } = 1;

    // ── Experience level thresholds ──────────────────────────────
    public int ExperienceNewMax { get; set; } = 4;
    public int ExperienceDevelopingMax { get; set; } = 49;
    public int ExperienceExperiencedMax { get; set; } = 499;
    // Veteran = 500+

    /// <summary>When this version became (or will become) effective.</summary>
    public DateTime EffectiveFrom { get; set; }

    /// <summary>Null = currently active version.</summary>
    public DateTime? EffectiveTo { get; set; }

    public Guid CreatedBy { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
