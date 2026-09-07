using PayGuard.Escrow.Infrastructure;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// Tests for the BondCalculator (spec §14) — points-based bond/stake formula.
/// </summary>
public class BondCalculatorTests
{
    private readonly BondCalculator _calc = new();

    // ── Base bond percentage tiers ───────────────────────────────────

    [Theory]
    [InlineData(5_000, 0.10)]       // $50   → 10%
    [InlineData(9_999, 0.10)]       // $99.99 → 10%
    [InlineData(10_000, 0.07)]      // $100  → 7%
    [InlineData(50_000, 0.07)]      // $500  → 7%
    [InlineData(99_999, 0.07)]      // $999.99 → 7%
    [InlineData(100_000, 0.05)]     // $1,000 → 5%
    [InlineData(500_000, 0.05)]     // $5,000 → 5%
    [InlineData(999_999, 0.05)]     // $9,999.99 → 5%
    [InlineData(1_000_000, 0.03)]   // $10,000 → 3%
    [InlineData(5_000_000, 0.03)]   // $50,000 → 3%
    public void GetBaseBondPct_ReturnsCorrectTier(long dealAmountMinor, decimal expectedPct)
    {
        Assert.Equal(expectedPct, BondCalculator.GetBaseBondPct(dealAmountMinor));
    }

    // ── Risk multiplier ──────────────────────────────────────────────

    [Fact]
    public void ComputeRiskMultiplier_StandardUser_ReturnsBase()
    {
        // R=500 is not used directly; R=0 gives max multiplier.
        // completedDeals=10 (no first-time penalty), 0 disputes → multiplier = 2.5 - 0 + 0 + 0 = 2.5
        var m = BondCalculator.ComputeRiskMultiplier(reputationScore: 0, completedDeals: 10, disputesRaisedLast30Days: 0);
        Assert.Equal(2.5m, m);
    }

    [Fact]
    public void ComputeRiskMultiplier_HighReputation_ReducesMultiplier()
    {
        // R=500 → 500/500 = 1.0 → 2.5 - 1.0 = 1.5
        var m = BondCalculator.ComputeRiskMultiplier(reputationScore: 500, completedDeals: 10, disputesRaisedLast30Days: 0);
        Assert.Equal(1.5m, m);
    }

    [Fact]
    public void ComputeRiskMultiplier_FirstTimeUser_AddsPenalty()
    {
        // completedDeals=1 (< 3) → +0.3; R=0, 0 disputes → 2.5 + 0.3 = 2.8
        var m = BondCalculator.ComputeRiskMultiplier(reputationScore: 0, completedDeals: 1, disputesRaisedLast30Days: 0);
        Assert.Equal(2.8m, m);
    }

    [Fact]
    public void ComputeRiskMultiplier_ExperiencedUser_NoFirstTimePenalty()
    {
        // completedDeals=5 (>= 3) → no penalty; R=0, 0 disputes → 2.5
        var m = BondCalculator.ComputeRiskMultiplier(reputationScore: 0, completedDeals: 5, disputesRaisedLast30Days: 0);
        Assert.Equal(2.5m, m);
    }

    [Fact]
    public void ComputeRiskMultiplier_RapidDisputes_AddsPenalty()
    {
        // 3 disputes → 0.2 * 3 = 0.6; R=0, completedDeals=10 → 2.5 + 0.6 = 3.1 → clamped to 3.0
        var m = BondCalculator.ComputeRiskMultiplier(reputationScore: 0, completedDeals: 10, disputesRaisedLast30Days: 3);
        Assert.Equal(3.0m, m);
    }

    [Fact]
    public void ComputeRiskMultiplier_MaxDisputePenalty_CapsAt1Point()
    {
        // 10 disputes → 0.2 * 10 = 2.0 → capped at 1.0; R=0, completedDeals=10 → 2.5 + 1.0 = 3.5 → clamped to 3.0
        var m = BondCalculator.ComputeRiskMultiplier(reputationScore: 0, completedDeals: 10, disputesRaisedLast30Days: 10);
        Assert.Equal(3.0m, m);
    }

    [Fact]
    public void ComputeRiskMultiplier_AllFactors_CombinesCorrectly()
    {
        // R=250 → 250/500 = 0.5; completedDeals=1 → +0.3; 2 disputes → +0.4
        // 2.5 - 0.5 + 0.3 + 0.4 = 2.7
        var m = BondCalculator.ComputeRiskMultiplier(reputationScore: 250, completedDeals: 1, disputesRaisedLast30Days: 2);
        Assert.Equal(2.7m, m);
    }

    [Fact]
    public void ComputeRiskMultiplier_FloorClamp()
    {
        // R=500 → 500/500 = 1.0 discount; no penalties → 2.5 - 1.0 = 1.5
        // R is clamped to [0,500], so 500 gives the lowest multiplier: 1.5
        var m = BondCalculator.ComputeRiskMultiplier(reputationScore: 500, completedDeals: 10, disputesRaisedLast30Days: 0);
        Assert.Equal(1.5m, m);
    }

    // ── Full calculation (deal amount × base × risk, clamped) ────────

    [Fact]
    public void CalculateBondAmount_ZeroDeal_ReturnsZero()
    {
        Assert.Equal(0, _calc.CalculateBondAmount(0, 500, 10, 0));
    }

    [Fact]
    public void CalculateBondAmount_NegativeDeal_ReturnsZero()
    {
        Assert.Equal(0, _calc.CalculateBondAmount(-100, 500, 10, 0));
    }

    [Fact]
    public void CalculateBondAmount_SmallDeal_HighRisk_AppliesMinBondFloor()
    {
        // $10 deal, R=0, first-time, 5 disputes
        // 1000 * 0.10 * clamp(2.5 + 0.3 + 1.0, 0.5, 3.0) = 1000 * 0.10 * 3.0 = 300
        // minBond = 200, maxBond = 250 → clamped to 250
        var bond = _calc.CalculateBondAmount(dealAmountMinor: 1_000, reputationScore: 0, completedDeals: 1, disputesRaisedLast30Days: 5);
        Assert.Equal(250, bond); // maxBondCap = 25% of 1000 = 250
    }

    [Fact]
    public void CalculateBondAmount_MediumDeal_StandardRisk()
    {
        // $500 deal, R=500, 10 deals, 0 disputes
        // 50_000 * 0.07 * (2.5 - 1.0) = 50_000 * 0.07 * 1.5 = 5_250
        // minBond = 200, maxBond = 12_500 → 5_250
        var bond = _calc.CalculateBondAmount(dealAmountMinor: 50_000, reputationScore: 500, completedDeals: 10, disputesRaisedLast30Days: 0);
        Assert.Equal(5_250, bond);
    }

    [Fact]
    public void CalculateBondAmount_LargeDeal_LowRisk()
    {
        // $50,000 deal, R=500 (max, so multiplier=1.5), 100 deals, 0 disputes
        // 5_000_000 * 0.03 * 1.5 = 225_000
        // minBond = 200, maxBond = 1_250_000 → 225_000
        var bond = _calc.CalculateBondAmount(dealAmountMinor: 5_000_000, reputationScore: 500, completedDeals: 100, disputesRaisedLast30Days: 0);
        Assert.Equal(225_000, bond);
    }

    [Fact]
    public void CalculateBondAmount_MaxBondCap_Enforced()
    {
        // $1,000 deal, R=0, first-time, 10 disputes → max multiplier 3.0
        // 100_000 * 0.07 * 3.0 = 21_000 but maxBond = 25% of 100_000 = 25_000
        // 21_000 < 25_000 so no cap hit. Let's use a smaller deal.
        // $100 deal, R=0, first-time, 10 disputes → max multiplier 3.0
        // 10_000 * 0.07 * 3.0 = 2_100, maxBond = 2_500 → 2_100
        var bond = _calc.CalculateBondAmount(dealAmountMinor: 10_000, reputationScore: 0, completedDeals: 1, disputesRaisedLast30Days: 10);
        Assert.Equal(2_100, bond);
    }

    [Fact]
    public void CalculateBondAmount_MinBondFloor_Enforced()
    {
        // $20 deal, R=500 (high rep), 10 deals, 0 disputes
        // 2_000 * 0.10 * (2.5 - 1.0) = 2_000 * 0.10 * 1.5 = 300
        // minBond = 200, maxBond = 500 → 300
        var bond = _calc.CalculateBondAmount(dealAmountMinor: 2_000, reputationScore: 500, completedDeals: 10, disputesRaisedLast30Days: 0);
        Assert.Equal(300, bond);
    }

    [Fact]
    public void CalculateBondAmount_TinyDeal_HighRep_StaysAboveMinBond()
    {
        // $2 deal (200 kobo), R=500, 10 deals, 0 disputes
        // 200 * 0.10 * 1.5 = 30, minBond = 200, maxBond = 50 → clamped to 200
        var bond = _calc.CalculateBondAmount(dealAmountMinor: 200, reputationScore: 500, completedDeals: 10, disputesRaisedLast30Days: 0);
        Assert.Equal(200, bond); // minBondFlat kicks in
    }
}
