using PayGuard.Shared.Enums;

namespace PayGuard.Identity.Domain;

/// <summary>
/// Current materialized trust score state for a user (one row per user).
/// The source of truth for what the API returns — never computed on read.
/// Updated only by event-driven triggers or the nightly WINDOW_ROLLOFF job.
/// </summary>
public class TrustScoreSnapshot
{
    public Guid UserId { get; set; }
    public ApplicationUser User { get; set; } = null!;

    /// <summary>The real computed standing score (0-100, clamped). This is the full mathematical value.</summary>
    public int StandingScore { get; set; }

    /// <summary>The raw standing tier based on StandingScore (pre-tier-drop-cap).</summary>
    public StandingTier StandingTier { get; set; }

    /// <summary>The displayed standing tier (post-tier-drop-cap). What the user and counterparties see.</summary>
    public StandingTier DisplayedStandingTier { get; set; }

    /// <summary>Experience level based on lifetime completed transactions — monotonic, never decreases.</summary>
    public ExperienceLevel ExperienceLevel { get; set; }

    /// <summary>Lifetime count of completed transactions. Monotonic — never decremented.</summary>
    public int TotalCompletedTransactions { get; set; }

    /// <summary>User's account age in days at last computation.</summary>
    public int AccountAgeDays { get; set; }

    /// <summary>Directional trend: IMPROVING, STABLE, or DECLINING.</summary>
    public TrustTrend Trend { get; set; }

    /// <summary>When this snapshot was last computed.</summary>
    public DateTime LastComputedAt { get; set; } = DateTime.UtcNow;

    /// <summary>The scoring config version used for the last computation.</summary>
    public Guid ScoringConfigVersionId { get; set; }
}
