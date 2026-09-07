using PayGuard.Shared.Abstractions;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Implements the points-based bond/stake formula from spec §14.
///
///   baseBondPct(dealAmount):
///     &lt; $100          → 10%
///     $100 – $1,000    → 7%
///     $1,000 – $10,000 → 5%
///     &gt; $10,000       → 3%
///
///   riskMultiplier = clamp(2.5 - (R/500) + firstTimePenalty + rapidDisputePenalty, 0.5, 3.0)
///     firstTimePenalty    = 0.3 if completedDeals &lt; 3, else 0
///     rapidDisputePenalty = min(0.2 * disputesRaisedLast30Days, 1.0)
///
///   bondAmount = clamp(dealAmount * baseBondPct * riskMultiplier, minBondFlat, maxBondCap)
///
/// All monetary arithmetic uses integer minor units (kobo/cents) to avoid floating-point drift.
/// </summary>
public sealed class BondCalculator : IBondCalculator
{
    /// <summary>Minimum bond amount in minor units ($2 ≈ 200 kobo).</summary>
    private const long MinBondFlatMinor = 200;

    /// <summary>Maximum bond as a fraction of the deal amount (25%).</summary>
    private const decimal MaxBondCapPct = 0.25m;

    /// <summary>Discount factor per 500 reputation points (spec: 2.5 - R/500).</summary>
    private const decimal ReputationDiscountPer500 = 1m / 500m;

    /// <summary>Base risk multiplier centre point.</summary>
    private const decimal BaseRiskMultiplier = 2.5m;

    /// <summary>Penalty added for users with fewer than 3 completed deals.</summary>
    private const decimal FirstTimePenalty = 0.3m;

    /// <summary>Penalty per dispute raised in the last 30 days (capped at 1.0).</summary>
    private const decimal PerDisputePenalty = 0.2m;

    /// <summary>Risk multiplier floor.</summary>
    private const decimal RiskMultiplierMin = 0.5m;

    /// <summary>Risk multiplier ceiling.</summary>
    private const decimal RiskMultiplierMax = 3.0m;

    public long CalculateBondAmount(
        long dealAmountMinor,
        int reputationScore,
        int completedDeals,
        int disputesRaisedLast30Days)
    {
        if (dealAmountMinor <= 0)
            return 0;

        var baseBondPct = GetBaseBondPct(dealAmountMinor);

        var riskMultiplier = ComputeRiskMultiplier(reputationScore, completedDeals, disputesRaisedLast30Days);

        // Raw bond = dealAmount * baseBondPct * riskMultiplier
        // Use decimal for intermediate precision, then truncate to long.
        var rawBond = (decimal)dealAmountMinor * baseBondPct * riskMultiplier;

        // Clamp to [minBondFlat, 25% of deal]
        var maxBond = (long)(dealAmountMinor * MaxBondCapPct);
        var clamped = (long)Math.Round(rawBond, MidpointRounding.AwayFromZero);
        clamped = Math.Max(clamped, MinBondFlatMinor);
        clamped = Math.Min(clamped, Math.Max(maxBond, MinBondFlatMinor));

        return clamped;
    }

    /// <summary>
    /// Returns the base bond percentage for the given deal amount (spec §14 table).
    /// </summary>
    public static decimal GetBaseBondPct(long dealAmountMinor)
    {
        // Thresholds in minor units (kobo): $100 = 10_000, $1_000 = 100_000, $10_000 = 1_000_000
        return dealAmountMinor switch
        {
            < 10_000 => 0.10m,         // < $100   → 10%
            < 100_000 => 0.07m,        // $100–$1k → 7%
            < 1_000_000 => 0.05m,      // $1k–$10k → 5%
            _ => 0.03m                   // > $10k   → 3%
        };
    }

    /// <summary>
    /// Computes the risk multiplier from reputation, experience, and dispute velocity.
    /// </summary>
    public static decimal ComputeRiskMultiplier(
        int reputationScore,
        int completedDeals,
        int disputesRaisedLast30Days)
    {
        var r = Math.Clamp(reputationScore, 0, 500);

        var reputationComponent = (decimal)r * ReputationDiscountPer500; // R/500

        var firstTimePenalty = completedDeals < 3 ? FirstTimePenalty : 0m;

        var rapidDisputePenalty = Math.Min(PerDisputePenalty * disputesRaisedLast30Days, 1.0m);

        var multiplier = BaseRiskMultiplier - reputationComponent + firstTimePenalty + rapidDisputePenalty;

        return Math.Clamp(multiplier, RiskMultiplierMin, RiskMultiplierMax);
    }
}
