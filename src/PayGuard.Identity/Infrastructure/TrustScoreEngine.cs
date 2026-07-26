using PayGuard.Identity.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.Identity.Infrastructure;

/// <summary>
/// Pure static scoring engine implementing the v2 trust score specification.
/// All functions are deterministic, testable independently of storage.
/// Completely decoupled from the display layer — returns raw computed values.
/// </summary>
public static class TrustScoreEngine
{
    /// <summary>
    /// Computes the experience level from lifetime completed transaction count.
    /// Monotonic — this value never decreases by construction.
    /// </summary>
    public static ExperienceLevel ComputeExperienceLevel(int totalCompletedTransactions)
    {
        return totalCompletedTransactions switch
        {
            < 5 => ExperienceLevel.New,
            < 50 => ExperienceLevel.Developing,
            < 500 => ExperienceLevel.Experienced,
            _ => ExperienceLevel.Veteran
        };
    }

    /// <summary>
    /// Computes the full standing score pipeline: base → volume modifier → dispute adjustment → KYC boost.
    /// Returns the raw standing score (0-100 clamped) and a list of human-readable factor descriptions.
    /// </summary>
    public static StandingScoreResult ComputeStandingScore(
        ComputeStandingScoreInput input,
        ScoringConfigVersion config)
    {
        var factors = new List<StandingFactor>();

        // 1. Base score — from rolling window transaction performance
        int baseScore;
        if (input.TotalCompletedTransactions < 5)
        {
            baseScore = config.DefaultNewUserScore;
            factors.Add(new StandingFactor("HISTORY", "NEUTRAL",
                "Insufficient transaction history to compute a precise score"));
        }
        else
        {
            // Weighted function of completion rate and on-time delivery rate
            var completionRate = input.RollingWindowCompletions > 0
                ? (decimal)input.RollingWindowCompletions / Math.Max(input.RollingWindowTransactions, 1)
                : 0m;
            var onTimeRate = input.RollingWindowOnTimeDeliveries > 0
                ? (decimal)input.RollingWindowOnTimeDeliveries / Math.Max(input.RollingWindowCompletions, 1)
                : 0m;

            baseScore = (int)(completionRate * 60 + onTimeRate * 40);
            baseScore = Math.Clamp(baseScore, 0, 100);

            if (completionRate >= 0.9m)
                factors.Add(new StandingFactor("COMPLETION_RATE", "POSITIVE",
                    $"{input.RollingWindowCompletions}/{input.RollingWindowTransactions} transactions completed"));
            else if (completionRate < 0.5m)
                factors.Add(new StandingFactor("COMPLETION_RATE", "NEGATIVE",
                    $"Low completion rate: {input.RollingWindowCompletions}/{input.RollingWindowTransactions}"));
        }

        // 2. Volume modifier — continuous log-scaled function with signed adjustment.
        // log2(current/avg + 1): if current > avg, log2 result > 1 (positive, larger transaction risk).
        // If current < avg, log2 result < 1 but still > 0. Normalize so the modifier is:
        //   - Positive when current < avg (safer, small transaction)
        //   - Negative when current > avg (riskier, large transaction)
        var volumeModifier = 0m;
        if (input.AverageTransactionValue > 0 && input.CurrentTransactionValue > 0)
        {
            var ratio = (double)(input.CurrentTransactionValue / input.AverageTransactionValue);
            var logRatio = Math.Log(ratio + 1, 2); // log base 2
            // Normalize around 1: when current == avg, ratio=1, log2(2)=1, adjusted = 0
            var normalized = logRatio - 1.0;
            var clamped = Math.Clamp(normalized, -(double)config.VolumeModifierMax, (double)config.VolumeModifierMax);
            volumeModifier = (decimal)(-clamped * 10.0); // Invert: larger current → negative

            if (volumeModifier < 0)
                factors.Add(new StandingFactor("VOLUME", "NEGATIVE",
                    $"Transaction value exceeds average ({input.AverageTransactionValue:C})"));
            else if (volumeModifier > 0)
                factors.Add(new StandingFactor("VOLUME", "POSITIVE",
                    $"Transaction value below average ({input.AverageTransactionValue:C})"));
        }

        // 3. Dispute adjustment — fault-aware, severity-aware, experience-dampened
        var disputePenalty = 0m;
        var againstDisputes = input.DisputeCountsAgainstUser;

        if (againstDisputes > 0)
        {
            // Base penalty: exponential saturation curve
            var n = (double)againstDisputes;
            var k = (double)config.DisputeCurveK;
            var maxPenalty = (double)config.DisputeMaxPenalty;
            var basePenalty = maxPenalty * (1.0 - Math.Exp(-k * n));

            // Severity multiplier — use the MAX severity among the disputes in window
            var severityMult = GetSeverityMultiplier(input.MaxSeverityInWindow, config);

            // Experience dampening — never zeroes out, fraud bypasses it
            var dampening = 1.0;
            var isFraud = input.MaxSeverityInWindow == DisputeSeverity.ConfirmedFraud;
            if (!isFraud)
            {
                dampening = (double)Math.Max(
                    config.ExperienceDampeningFloor,
                    1.0m - config.ExperienceDampeningDecayRate * (decimal)Math.Log(Math.Max(input.TotalCompletedTransactions, 1), 2));
            }

            disputePenalty = (decimal)(basePenalty * severityMult * dampening);

            factors.Add(new StandingFactor("DISPUTE", "NEGATIVE",
                $"{againstDisputes} dispute(s) resolved against you"));
        }
        else
        {
            factors.Add(new StandingFactor("DISPUTE", "NEUTRAL", "No disputes against you"));
        }

        // 4. KYC boost — flat additive
        var kycBoost = input.KycVerified ? config.KycBoostValue : 0;
        if (kycBoost > 0)
            factors.Add(new StandingFactor("KYC", "POSITIVE", "Identity verified"));

        // 5. Combine and clamp
        var rawScore = baseScore + volumeModifier - disputePenalty + kycBoost;
        rawScore = Math.Clamp(rawScore, 0, 100);

        return new StandingScoreResult(
            (int)rawScore,
            factors.AsReadOnly());
    }

    /// <summary>
    /// Maps a standing score to a tier with hysteresis applied.
    /// Moving up requires clearing the boundary + hysteresis band.
    /// Moving down requires falling below boundary - hysteresis band.
    /// </summary>
    public static StandingTier ComputeStandingTier(
        int rawScore,
        StandingTier previousTier,
        ScoringConfigVersion config)
    {
        var hysteresis = config.HysteresisBand;

        // Build threshold map: tier -> upper boundary
        var upperBounds = new Dictionary<StandingTier, int>
        {
            [StandingTier.Poor] = config.TierPoorMax,
            [StandingTier.Fair] = config.TierFairMax,
            [StandingTier.Good] = config.TierGoodMax,
            [StandingTier.Strong] = config.TierStrongMax,
            [StandingTier.Excellent] = 100
        };

        // For upward movement: need score > upperBound + hysteresis
        // For downward movement: need score < lowerBound - hysteresis
        // Using consistent thresholds for all transitions.
        var prevIndex = (int)previousTier;

        // Check upward first: need score > current tier's upper bound + hysteresis
        if (prevIndex < (int)StandingTier.Excellent)
        {
            var currentBound = upperBounds[(StandingTier)prevIndex];
            if (rawScore > currentBound + hysteresis)
            {
                return (StandingTier)(prevIndex + 1);
            }
        }

        // Check downward
        if (prevIndex > (int)StandingTier.Poor)
        {
            var currentLowest = (prevIndex > 0 ? upperBounds[(StandingTier)(prevIndex - 1)] + 1 : 0);
            if (rawScore < currentLowest - hysteresis)
            {
                return (StandingTier)(prevIndex - 1);
            }
        }

        // Stay at current tier
        return previousTier;
    }

    /// <summary>
    /// Applies the tier-drop cap for display purposes.
    /// The real standing tier reflects full math immediately; only the displayed tier is paced.
    /// </summary>
    public static StandingTier ApplyTierDropCap(
        StandingTier previousDisplayedTier,
        StandingTier rawNewTier,
        DisputeSeverity? eventSeverity,
        ScoringConfigVersion config)
    {
        var maxDrop = config.MaxTierDropPerSingleEvent;

        // Severity override: fraud allows bypassing the cap
        var severityOverride = eventSeverity switch
        {
            DisputeSeverity.NonDeliveryConfirmed => 1,
            DisputeSeverity.ConfirmedFraud => 2,
            _ => 0
        };

        var allowedDrop = maxDrop + severityOverride;
        var prevIndex = (int)previousDisplayedTier;
        var newIndex = (int)rawNewTier;
        var actualDrop = prevIndex - newIndex;

        if (actualDrop > allowedDrop)
        {
            var cappedIndex = prevIndex - allowedDrop;
            return (StandingTier)Math.Max(cappedIndex, 0);
        }

        return rawNewTier;
    }

    /// <summary>
    /// Returns the severity multiplier for a given severity level from the config.
    /// </summary>
    private static double GetSeverityMultiplier(DisputeSeverity severity, ScoringConfigVersion config)
    {
        return severity switch
        {
            DisputeSeverity.MinorQualityComplaint => (double)config.SeverityMinorQualityComplaint,
            DisputeSeverity.ItemNotAsDescribed => (double)config.SeverityItemNotAsDescribed,
            DisputeSeverity.NonDeliveryConfirmed => (double)config.SeverityNonDeliveryConfirmed,
            DisputeSeverity.ConfirmedFraud => (double)config.SeverityConfirmedFraud,
            _ => 1.0
        };
    }

    /// <summary>
    /// Determines the trend direction by comparing current and previous snapshot scores.
    /// </summary>
    public static TrustTrend ComputeTrend(int currentScore, int? previousScore)
    {
        if (!previousScore.HasValue)
            return TrustTrend.Stable;

        var diff = currentScore - previousScore.Value;
        if (diff >= 5) return TrustTrend.Improving;
        if (diff <= -5) return TrustTrend.Declining;
        return TrustTrend.Stable;
    }
}

// ── Input / Result types ──────────────────────────────────────────────────

/// <summary>
/// Input parameters for the standing score computation pipeline.
/// </summary>
public record ComputeStandingScoreInput(
    int TotalCompletedTransactions,
    int RollingWindowTransactions,
    int RollingWindowCompletions,
    int RollingWindowOnTimeDeliveries,
    decimal AverageTransactionValue,
    decimal CurrentTransactionValue,
    int DisputeCountsAgainstUser,
    DisputeSeverity MaxSeverityInWindow,
    bool KycVerified);

/// <summary>
/// Result of the standing score computation.
/// </summary>
public record StandingScoreResult(
    int RawScore,
    IReadOnlyList<StandingFactor> Factors);

/// <summary>
/// A single factor contributing to the standing score, with direction and label.
/// </summary>
public record StandingFactor(
    string Type,
    string Direction,   // "POSITIVE", "NEGATIVE", "NEUTRAL"
    string Label);
