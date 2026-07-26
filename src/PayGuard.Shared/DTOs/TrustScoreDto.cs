using PayGuard.Shared.Enums;

namespace PayGuard.Shared.DTOs;

/// <summary>
/// Self-view trust score response. Full detail including factors, recent changes, and appeals.
/// </summary>
public record TrustScoreSelfViewResponse(
    string ExperienceLevel,
    string ExperienceLabel,
    string StandingTier,
    string StandingLabel,
    string Trend,
    int TotalCompletedTransactions,
    IReadOnlyList<TrustScoreFactor> Factors,
    IReadOnlyList<TrustScoreChange> RecentChanges,
    bool AppealAvailable);

/// <summary>
/// A directional factor that contributed to the current standing.
/// </summary>
public record TrustScoreFactor(
    string Type,         // e.g., "KYC", "DISPUTE", "VOLUME", "COMPLETION_RATE"
    string Direction,    // "POSITIVE" or "NEGATIVE"
    string Label);       // Human-readable, e.g., "Identity verified"

/// <summary>
/// A single change entry in the recent changes feed.
/// </summary>
public record TrustScoreChange(
    DateTime Date,
    string Label,        // e.g., "Dispute resolved against you on Transaction #4471"
    string Direction,    // "UP" or "DOWN"
    bool Appealable,
    string EventId);     // Ledger event ID for appeal routing

/// <summary>
/// Counterparty-view trust badge. Deliberately minimal — no raw score, no factor breakdown.
/// </summary>
public record TrustScoreBadgeResponse(
    string ExperienceLevel,
    string StandingTier,
    bool Verified,
    int CompletedTransactions);
