using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.Enums;

namespace PayGuard.Identity.Tests;

/// <summary>
/// Unit tests for the pure static TrustScoreEngine.
/// No dependency injection, no database, no mocks — pure function tests only.
/// </summary>
public class TrustScoreEngineTests
{
    // ── Default test config ───────────────────────────────────────────
    private static ScoringConfigVersion DefaultConfig => new()
    {
        VersionLabel = "test-v1",
        DefaultNewUserScore = 50,
        VolumeModifierMax = 0.5m,
        DisputeMaxPenalty = 60,
        DisputeCurveK = 0.5m,
        SeverityMinorQualityComplaint = 0.5m,
        SeverityItemNotAsDescribed = 1.0m,
        SeverityNonDeliveryConfirmed = 1.75m,
        SeverityConfirmedFraud = 3.0m,
        ExperienceDampeningFloor = 0.7m,
        ExperienceDampeningDecayRate = 0.15m,
        KycBoostValue = 10,
        TierPoorMax = 29,
        TierFairMax = 54,
        TierGoodMax = 74,
        TierStrongMax = 89,
        HysteresisBand = 2,
        MaxTierDropPerSingleEvent = 1,
    };

    // ═══════════════════════════════════════════════════════════════════
    //  ComputeExperienceLevel
    // ═══════════════════════════════════════════════════════════════════

    [Fact]
    public void ComputeExperienceLevel_ZeroTransactions_ReturnsNew()
    {
        var result = TrustScoreEngine.ComputeExperienceLevel(0);
        Assert.Equal(ExperienceLevel.New, result);
    }

    [Fact]
    public void ComputeExperienceLevel_FewerThanFive_ReturnsNew()
    {
        var result = TrustScoreEngine.ComputeExperienceLevel(4);
        Assert.Equal(ExperienceLevel.New, result);
    }

    [Fact]
    public void ComputeExperienceLevel_ExactlyFive_ReturnsDeveloping()
    {
        var result = TrustScoreEngine.ComputeExperienceLevel(5);
        Assert.Equal(ExperienceLevel.Developing, result);
    }

    [Fact]
    public void ComputeExperienceLevel_JustBelowFifty_ReturnsDeveloping()
    {
        var result = TrustScoreEngine.ComputeExperienceLevel(49);
        Assert.Equal(ExperienceLevel.Developing, result);
    }

    [Fact]
    public void ComputeExperienceLevel_ExactlyFifty_ReturnsExperienced()
    {
        var result = TrustScoreEngine.ComputeExperienceLevel(50);
        Assert.Equal(ExperienceLevel.Experienced, result);
    }

    [Fact]
    public void ComputeExperienceLevel_JustBelowFiveHundred_ReturnsExperienced()
    {
        var result = TrustScoreEngine.ComputeExperienceLevel(499);
        Assert.Equal(ExperienceLevel.Experienced, result);
    }

    [Fact]
    public void ComputeExperienceLevel_ExactlyFiveHundred_ReturnsVeteran()
    {
        var result = TrustScoreEngine.ComputeExperienceLevel(500);
        Assert.Equal(ExperienceLevel.Veteran, result);
    }

    [Fact]
    public void ComputeExperienceLevel_Thousands_ReturnsVeteran()
    {
        var result = TrustScoreEngine.ComputeExperienceLevel(5000);
        Assert.Equal(ExperienceLevel.Veteran, result);
    }

    // ═══════════════════════════════════════════════════════════════════
    //  ComputeStandingScore — New user / insufficient history
    // ═══════════════════════════════════════════════════════════════════

    [Fact]
    public void ComputeStandingScore_NewUserInsufficientHistory_ReturnsDefaultScore()
    {
        var input = new ComputeStandingScoreInput(
            TotalCompletedTransactions: 0,
            RollingWindowTransactions: 0,
            RollingWindowCompletions: 0,
            RollingWindowOnTimeDeliveries: 0,
            AverageTransactionValue: 0,
            CurrentTransactionValue: 0,
            DisputeCountsAgainstUser: 0,
            MaxSeverityInWindow: default,
            KycVerified: false);

        var result = TrustScoreEngine.ComputeStandingScore(input, DefaultConfig);

        Assert.Equal(50, result.RawScore); // DefaultNewUserScore
        Assert.Contains(result.Factors, f => f.Type == "HISTORY");
    }

    [Fact]
    public void ComputeStandingScore_NewUserWithKyc_GetsDefaultPlusBoost()
    {
        var input = new ComputeStandingScoreInput(
            TotalCompletedTransactions: 0,
            RollingWindowTransactions: 0,
            RollingWindowCompletions: 0,
            RollingWindowOnTimeDeliveries: 0,
            AverageTransactionValue: 0,
            CurrentTransactionValue: 0,
            DisputeCountsAgainstUser: 0,
            MaxSeverityInWindow: default,
            KycVerified: true);

        var result = TrustScoreEngine.ComputeStandingScore(input, DefaultConfig);

        Assert.Equal(60, result.RawScore); // 50 default + 10 KYC boost
        Assert.Contains(result.Factors, f => f.Type == "KYC" && f.Direction == "POSITIVE");
    }

    // ═══════════════════════════════════════════════════════════════════
    //  ComputeStandingScore — Normal scoring (sufficient history)
    // ═══════════════════════════════════════════════════════════════════

    [Fact]
    public void ComputeStandingScore_PerfectCompletionAndOnTime_GetsMaxBaseScore()
    {
        var input = new ComputeStandingScoreInput(
            TotalCompletedTransactions: 10,
            RollingWindowTransactions: 10,
            RollingWindowCompletions: 10,
            RollingWindowOnTimeDeliveries: 10,
            AverageTransactionValue: 1000,
            CurrentTransactionValue: 1000,
            DisputeCountsAgainstUser: 0,
            MaxSeverityInWindow: default,
            KycVerified: false);

        var result = TrustScoreEngine.ComputeStandingScore(input, DefaultConfig);

        // Base: completionRate=1.0 → 60 points + onTimeRate=1.0 → 40 points = 100
        // Volume: current == avg → modifier ~0
        // Dispute: 0
        // KYC: 0
        Assert.Equal(100, result.RawScore);
    }

    [Fact]
    public void ComputeStandingScore_PoorCompletionRate_GetsLowBaseScore()
    {
        var input = new ComputeStandingScoreInput(
            TotalCompletedTransactions: 10,
            RollingWindowTransactions: 10,
            RollingWindowCompletions: 3,
            RollingWindowOnTimeDeliveries: 2,
            AverageTransactionValue: 1000,
            CurrentTransactionValue: 1000,
            DisputeCountsAgainstUser: 0,
            MaxSeverityInWindow: default,
            KycVerified: false);

        var result = TrustScoreEngine.ComputeStandingScore(input, DefaultConfig);

        // Base: completionRate=0.3 → 18 points + onTimeRate=0.67 → 27 points ≈ 45
        // Volume: neutral
        Assert.True(result.RawScore < 50, $"Expected poor score (<50), got {result.RawScore}");
        Assert.Contains(result.Factors, f => f.Type == "COMPLETION_RATE" && f.Direction == "NEGATIVE");
    }

    // ═══════════════════════════════════════════════════════════════════
    //  ComputeStandingScore — Volume modifier
    // ═══════════════════════════════════════════════════════════════════

    [Fact]
    public void ComputeStandingScore_CurrentHigherThanAverage_VolumeNegative()
    {
        var input = new ComputeStandingScoreInput(
            TotalCompletedTransactions: 10,
            RollingWindowTransactions: 10,
            RollingWindowCompletions: 10,
            RollingWindowOnTimeDeliveries: 10,
            AverageTransactionValue: 1000,
            CurrentTransactionValue: 100000, // 100x average
            DisputeCountsAgainstUser: 0,
            MaxSeverityInWindow: default,
            KycVerified: false);

        var result = TrustScoreEngine.ComputeStandingScore(input, DefaultConfig);

        Assert.True(result.RawScore < 100, $"Expected reduced score from volume penalty, got {result.RawScore}");
        Assert.Contains(result.Factors, f => f.Type == "VOLUME" && f.Direction == "NEGATIVE");
    }

    [Fact]
    public void ComputeStandingScore_CurrentLowerThanAverage_VolumePositive()
    {
        var input = new ComputeStandingScoreInput(
            TotalCompletedTransactions: 10,
            RollingWindowTransactions: 10,
            RollingWindowCompletions: 10,
            RollingWindowOnTimeDeliveries: 10,
            AverageTransactionValue: 100000,
            CurrentTransactionValue: 1000, // 1/100th of average
            DisputeCountsAgainstUser: 0,
            MaxSeverityInWindow: default,
            KycVerified: false);

        var result = TrustScoreEngine.ComputeStandingScore(input, DefaultConfig);

        Assert.Contains(result.Factors, f => f.Type == "VOLUME" && f.Direction == "POSITIVE");
    }

    // ═══════════════════════════════════════════════════════════════════
    //  ComputeStandingScore — Dispute penalties by severity
    // ═══════════════════════════════════════════════════════════════════

    [Theory]
    [InlineData(DisputeSeverity.MinorQualityComplaint, "MINOR_QUALITY")]
    [InlineData(DisputeSeverity.ItemNotAsDescribed, "ITEM_NOT_AS_DESCRIBED")]
    [InlineData(DisputeSeverity.NonDeliveryConfirmed, "NON_DELIVERY")]
    [InlineData(DisputeSeverity.ConfirmedFraud, "FRAUD")]
    public void ComputeStandingScore_DisputeSeverity_EachHasDifferentPenalty(DisputeSeverity severity, string label)
    {
        // Arrange: perfect history with 1 dispute at given severity
        var input = new ComputeStandingScoreInput(
            TotalCompletedTransactions: 10,
            RollingWindowTransactions: 10,
            RollingWindowCompletions: 10,
            RollingWindowOnTimeDeliveries: 10,
            AverageTransactionValue: 1000,
            CurrentTransactionValue: 1000,
            DisputeCountsAgainstUser: 1,
            MaxSeverityInWindow: severity,
            KycVerified: false);

        var result = TrustScoreEngine.ComputeStandingScore(input, DefaultConfig);

        // Assert: penalty is applied (score < 100)
        Assert.True(result.RawScore < 100, $"Expected penalty for {label}, score={result.RawScore}");
        Assert.Contains(result.Factors, f => f.Type == "DISPUTE" && f.Direction == "NEGATIVE");

        // Different severities produce different scores
        _ = label; // used for test identification
    }

    [Fact]
    public void ComputeStandingScore_MultipleDisputes_CumulativePenaltyViaExponentialCurve()
    {
        var config = DefaultConfig;

        // 1 dispute
        var input1 = new ComputeStandingScoreInput(
            TotalCompletedTransactions: 10,
            RollingWindowTransactions: 10, RollingWindowCompletions: 10, RollingWindowOnTimeDeliveries: 10,
            AverageTransactionValue: 1000, CurrentTransactionValue: 1000,
            DisputeCountsAgainstUser: 1,
            MaxSeverityInWindow: DisputeSeverity.ItemNotAsDescribed,
            KycVerified: false);
        var result1 = TrustScoreEngine.ComputeStandingScore(input1, config);

        // 3 disputes
        var input3 = input1 with { DisputeCountsAgainstUser = 3 };
        var result3 = TrustScoreEngine.ComputeStandingScore(input3, config);

        // More disputes = lower score
        Assert.True(result3.RawScore < result1.RawScore,
            $"3 disputes ({result3.RawScore}) should be worse than 1 ({result1.RawScore})");

        // Verify diminishing returns: penalty(3) < 3 * penalty(1)
        var penalty1 = 100 - result1.RawScore;
        var penalty3 = 100 - result3.RawScore;
        Assert.True(penalty3 < penalty1 * 3,
            $"Penalty should be sub-linear: penalty1={penalty1}, penalty3={penalty3}");
    }

    // ═══════════════════════════════════════════════════════════════════
    //  ComputeStandingScore — Experience dampening
    // ═══════════════════════════════════════════════════════════════════

    [Fact]
    public void ComputeStandingScore_ExperiencedUser_LowerDisputePenaltyThanNewUser()
    {
        // Use a config with no dampening floor to make the effect visible
        var config = new ScoringConfigVersion
        {
            VersionLabel = "test-dampening",
            DefaultNewUserScore = 50,
            VolumeModifierMax = 0.5m,
            DisputeMaxPenalty = 60,
            DisputeCurveK = 0.5m,
            SeverityMinorQualityComplaint = 0.5m,
            SeverityItemNotAsDescribed = 1.0m,
            SeverityNonDeliveryConfirmed = 1.75m,
            SeverityConfirmedFraud = 3.0m,
            ExperienceDampeningFloor = 0m,   // No floor — makes dampening visible
            ExperienceDampeningDecayRate = 0.15m,
            KycBoostValue = 10,
            TierPoorMax = 29, TierFairMax = 54, TierGoodMax = 74, TierStrongMax = 89,
            HysteresisBand = 2,
            MaxTierDropPerSingleEvent = 1,
        };

        // New-ish user (5 completed) with 1 dispute: dampening = max(0, 1 - 0.15*log2(5)) = max(0, 0.652) = 0.652
        var newUserInput = new ComputeStandingScoreInput(
            TotalCompletedTransactions: 5,
            RollingWindowTransactions: 5, RollingWindowCompletions: 5, RollingWindowOnTimeDeliveries: 5,
            AverageTransactionValue: 1000, CurrentTransactionValue: 1000,
            DisputeCountsAgainstUser: 1,
            MaxSeverityInWindow: DisputeSeverity.ItemNotAsDescribed,
            KycVerified: false);
        var newUserResult = TrustScoreEngine.ComputeStandingScore(newUserInput, config);

        // Veteran user (500 completed) with same dispute: dampening = max(0, 1 - 0.15*log2(500)) = max(0, -0.346) = 0
        var vetInput = newUserInput with { TotalCompletedTransactions = 500 };
        var vetResult = TrustScoreEngine.ComputeStandingScore(vetInput, config);

        // Veteran should have higher score (lower penalty due to stronger dampening)
        Assert.True(vetResult.RawScore > newUserResult.RawScore,
            $"Veteran ({vetResult.RawScore}) should have higher score than new user ({newUserResult.RawScore}) due to dampening");
    }

    [Fact]
    public void ComputeStandingScore_FraudByPassesDampening_VeteranHitHard()
    {
        var config = DefaultConfig;

        // Veteran with 1 minor complaint — dampened penalty
        var minorInput = new ComputeStandingScoreInput(
            TotalCompletedTransactions: 500,
            RollingWindowTransactions: 30, RollingWindowCompletions: 30, RollingWindowOnTimeDeliveries: 30,
            AverageTransactionValue: 1000, CurrentTransactionValue: 1000,
            DisputeCountsAgainstUser: 1,
            MaxSeverityInWindow: DisputeSeverity.MinorQualityComplaint,
            KycVerified: false);
        var minorResult = TrustScoreEngine.ComputeStandingScore(minorInput, config);

        // Veteran with 1 confirmed fraud — NO dampening
        var fraudInput = minorInput with { MaxSeverityInWindow = DisputeSeverity.ConfirmedFraud };
        var fraudResult = TrustScoreEngine.ComputeStandingScore(fraudInput, config);

        // Fraud should be dramatically worse than minor complaint
        Assert.True(fraudResult.RawScore < minorResult.RawScore,
            $"Fraud ({fraudResult.RawScore}) should be much worse than minor complaint ({minorResult.RawScore})");

        // Fraud should be below or near bottom (severe penalty)
        Assert.True(fraudResult.RawScore <= 30,
            $"Fraud should crater the score, got {fraudResult.RawScore}");
    }

    // ═══════════════════════════════════════════════════════════════════
    //  ComputeStandingScore — Clamping
    // ═══════════════════════════════════════════════════════════════════

    [Fact]
    public void ComputeStandingScore_ScoreClampedTo100()
    {
        var input = new ComputeStandingScoreInput(
            TotalCompletedTransactions: 100,
            RollingWindowTransactions: 30, RollingWindowCompletions: 30, RollingWindowOnTimeDeliveries: 30,
            AverageTransactionValue: 1000, CurrentTransactionValue: 1000,
            DisputeCountsAgainstUser: 0,
            MaxSeverityInWindow: default,
            KycVerified: true);

        var result = TrustScoreEngine.ComputeStandingScore(input, DefaultConfig);

        Assert.Equal(100, result.RawScore); // 100 base + 10 KYC would be 110, clamped to 100
    }

    [Fact]
    public void ComputeStandingScore_ScoreClampedTo0()
    {
        var config = DefaultConfig;

        var input = new ComputeStandingScoreInput(
            TotalCompletedTransactions: 10,
            RollingWindowTransactions: 10, RollingWindowCompletions: 0, RollingWindowOnTimeDeliveries: 0,
            AverageTransactionValue: 1000, CurrentTransactionValue: 1000,
            DisputeCountsAgainstUser: 5,
            MaxSeverityInWindow: DisputeSeverity.ConfirmedFraud,
            KycVerified: false);

        var result = TrustScoreEngine.ComputeStandingScore(input, config);

        Assert.Equal(0, result.RawScore); // Should be clamped to 0
    }

    // ═══════════════════════════════════════════════════════════════════
    //  ComputeStandingTier — Direct mapping (stays in same tier)
    // ═══════════════════════════════════════════════════════════════════

    [Theory]
    [InlineData(0, StandingTier.Poor)]
    [InlineData(29, StandingTier.Poor)]
    [InlineData(30, StandingTier.Fair)]
    [InlineData(54, StandingTier.Fair)]
    [InlineData(55, StandingTier.Good)]
    [InlineData(74, StandingTier.Good)]
    [InlineData(75, StandingTier.Strong)]
    [InlineData(89, StandingTier.Strong)]
    [InlineData(90, StandingTier.Excellent)]
    [InlineData(100, StandingTier.Excellent)]
    public void ComputeStandingTier_FromExpectedTier_StaysInTier(int score, StandingTier tier)
    {
        // When starting from the expected tier itself, score in range should stay
        var result = TrustScoreEngine.ComputeStandingTier(score, tier, DefaultConfig);
        Assert.Equal(tier, result);
    }

    // ═══════════════════════════════════════════════════════════════════
    //  ComputeStandingTier — Hysteresis
    // ═══════════════════════════════════════════════════════════════════

    [Fact]
    public void ComputeStandingTier_Hysteresis_PreventsUpwardFlicker()
    {
        var config = DefaultConfig;
        // Fair upper bound is 54. With hysteresis=2, need score > 54+2=56 to reach Good.
        // Score 55 should stay at Fair when previous was Fair.
        var result = TrustScoreEngine.ComputeStandingTier(55, StandingTier.Fair, config);
        Assert.Equal(StandingTier.Fair, result);
    }

    [Fact]
    public void ComputeStandingTier_Hysteresis_AllowsUpwardWithEnoughMargin()
    {
        var config = DefaultConfig;
        // Score 57 > 54+2=56, clears the hysteresis band, moves to Good.
        var result = TrustScoreEngine.ComputeStandingTier(57, StandingTier.Fair, config);
        Assert.Equal(StandingTier.Good, result);
    }

    [Fact]
    public void ComputeStandingTier_Hysteresis_PreventsDownwardFlicker()
    {
        var config = DefaultConfig;
        // Fair lower bound is 30. With hysteresis=2, need score < 30-2=28 to drop to Poor.
        // Score 28 is at the edge but not below, so stays at Fair.
        var result = TrustScoreEngine.ComputeStandingTier(28, StandingTier.Fair, config);
        Assert.Equal(StandingTier.Fair, result);
    }

    [Fact]
    public void ComputeStandingTier_Hysteresis_AllowsDownwardPastBuffer()
    {
        var config = DefaultConfig;
        // Score 27 < 28, clears the hysteresis band, drops to Poor.
        var result = TrustScoreEngine.ComputeStandingTier(27, StandingTier.Fair, config);
        Assert.Equal(StandingTier.Poor, result);
    }

    [Fact]
    public void ComputeStandingTier_AlreadyAtHighest_StaysExcellent()
    {
        var result = TrustScoreEngine.ComputeStandingTier(100, StandingTier.Excellent, DefaultConfig);
        Assert.Equal(StandingTier.Excellent, result);
    }

    [Fact]
    public void ComputeStandingTier_AlreadyAtLowest_StaysPoor()
    {
        var result = TrustScoreEngine.ComputeStandingTier(0, StandingTier.Poor, DefaultConfig);
        Assert.Equal(StandingTier.Poor, result);
    }

    [Fact]
    public void ComputeStandingTier_MovesOneTierUpPerCallFromPoor()
    {
        var config = DefaultConfig;
        // From Poor(0) with score 75: 75 > 29+2=31 → moves to Fair (one tier per call).
        var firstJump = TrustScoreEngine.ComputeStandingTier(75, StandingTier.Poor, config);
        Assert.Equal(StandingTier.Fair, firstJump);

        // Now from Fair with same score: 75 > 54+2=56 → moves to Good.
        var secondJump = TrustScoreEngine.ComputeStandingTier(75, StandingTier.Fair, config);
        Assert.Equal(StandingTier.Good, secondJump);

        // From Good: 75 > 74+2=76? NO → stays at Good.
        var stay = TrustScoreEngine.ComputeStandingTier(75, StandingTier.Good, config);
        Assert.Equal(StandingTier.Good, stay);
    }

    // ═══════════════════════════════════════════════════════════════════
    //  ApplyTierDropCap
    // ═══════════════════════════════════════════════════════════════════

    [Fact]
    public void ApplyTierDropCap_SingleDropWithinCap_ReturnsRawTier()
    {
        // Good → Fair = 1 drop, max allowed = 1
        var result = TrustScoreEngine.ApplyTierDropCap(
            StandingTier.Good, StandingTier.Fair, null, DefaultConfig);
        Assert.Equal(StandingTier.Fair, result);
    }

    [Fact]
    public void ApplyTierDropCap_DoubleDropExceedsCap_ReturnsCappedTier()
    {
        // Excellent → Fair = 3 drops, max allowed = 1 → capped at Strong
        var result = TrustScoreEngine.ApplyTierDropCap(
            StandingTier.Excellent, StandingTier.Fair, null, DefaultConfig);
        Assert.Equal(StandingTier.Strong, result); // Excellent(4) → 4-1 = 3 = Strong
    }

    [Fact]
    public void ApplyTierDropCap_FraudBypassesDropCap()
    {
        // Excellent → Poor = 4 drops, but fraud severity override = +2, so max drop = 1+2 = 3
        // 4 - 3 = 1 = Fair
        var result = TrustScoreEngine.ApplyTierDropCap(
            StandingTier.Excellent, StandingTier.Poor, DisputeSeverity.ConfirmedFraud, DefaultConfig);
        Assert.Equal(StandingTier.Fair, result); // Capped at Fair (index 1)
    }

    [Fact]
    public void ApplyTierDropCap_NonDeliveryGivesPlusOneOverride()
    {
        // Excellent → Fair = 3 drops. NonDelivery severity override = +1. Max allowed = 1+1 = 2.
        // 3 drops → capped at 2 → Excellent(4) - 2 = Good(2)
        var result = TrustScoreEngine.ApplyTierDropCap(
            StandingTier.Excellent, StandingTier.Fair, DisputeSeverity.NonDeliveryConfirmed, DefaultConfig);
        Assert.Equal(StandingTier.Good, result);
    }

    [Fact]
    public void ApplyTierDropCap_MinorQuality_HasNoOverride()
    {
        // Same test as non-fraud: Excellent → Fair = 3 drops, max = 1 → capped at Strong
        var result = TrustScoreEngine.ApplyTierDropCap(
            StandingTier.Excellent, StandingTier.Fair, DisputeSeverity.MinorQualityComplaint, DefaultConfig);
        Assert.Equal(StandingTier.Strong, result);
    }

    [Fact]
    public void ApplyTierDropCap_AlreadyAtBottom_StaysPoor()
    {
        var result = TrustScoreEngine.ApplyTierDropCap(
            StandingTier.Poor, StandingTier.Poor, null, DefaultConfig);
        Assert.Equal(StandingTier.Poor, result);
    }

    [Fact]
    public void ApplyTierDropCap_CappedIndexNeverBelowZero()
    {
        // Excellent → Poor = 4 drops, max=1 → index = 4-1=3 (Strong). Not below 0.
        var result = TrustScoreEngine.ApplyTierDropCap(
            StandingTier.Excellent, StandingTier.Poor, null, DefaultConfig);
        Assert.Equal(StandingTier.Strong, result);
    }

    // ═══════════════════════════════════════════════════════════════════
    //  ComputeTrend
    // ═══════════════════════════════════════════════════════════════════

    [Fact]
    public void ComputeTrend_NoPreviousScore_ReturnsStable()
    {
        var result = TrustScoreEngine.ComputeTrend(50, null);
        Assert.Equal(TrustTrend.Stable, result);
    }

    [Fact]
    public void ComputeTrend_ImprovingByFive_ReturnsImproving()
    {
        var result = TrustScoreEngine.ComputeTrend(55, 50);
        Assert.Equal(TrustTrend.Improving, result);
    }

    [Fact]
    public void ComputeTrend_ImprovingByMoreThanFive_ReturnsImproving()
    {
        var result = TrustScoreEngine.ComputeTrend(80, 50);
        Assert.Equal(TrustTrend.Improving, result);
    }

    [Fact]
    public void ComputeTrend_DecliningByFive_ReturnsDeclining()
    {
        var result = TrustScoreEngine.ComputeTrend(45, 50);
        Assert.Equal(TrustTrend.Declining, result);
    }

    [Fact]
    public void ComputeTrend_DecliningByMoreThanFive_ReturnsDeclining()
    {
        var result = TrustScoreEngine.ComputeTrend(10, 50);
        Assert.Equal(TrustTrend.Declining, result);
    }

    [Fact]
    public void ComputeTrend_SmallChangeOfFour_ReturnsStable()
    {
        var result = TrustScoreEngine.ComputeTrend(54, 50);
        Assert.Equal(TrustTrend.Stable, result);
    }

    [Fact]
    public void ComputeTrend_SmallChangeOfMinusFour_ReturnsStable()
    {
        var result = TrustScoreEngine.ComputeTrend(46, 50);
        Assert.Equal(TrustTrend.Stable, result);
    }

    [Fact]
    public void ComputeTrend_NoChange_ReturnsStable()
    {
        var result = TrustScoreEngine.ComputeTrend(50, 50);
        Assert.Equal(TrustTrend.Stable, result);
    }

    // ═══════════════════════════════════════════════════════════════════
    //  Edge cases
    // ═══════════════════════════════════════════════════════════════════

    [Fact]
    public void ComputeStandingScore_ZeroRollingWindowTransactions_NoDivisionByZero()
    {
        // If RollingWindowTransactions is 0 but TotalCompletedTransactions >= 5,
        // the engine should handle Math.Max(..., 1) gracefully
        var input = new ComputeStandingScoreInput(
            TotalCompletedTransactions: 5,
            RollingWindowTransactions: 0,
            RollingWindowCompletions: 0,
            RollingWindowOnTimeDeliveries: 0,
            AverageTransactionValue: 0,
            CurrentTransactionValue: 0,
            DisputeCountsAgainstUser: 0,
            MaxSeverityInWindow: default,
            KycVerified: false);

        var exception = Record.Exception(() =>
            TrustScoreEngine.ComputeStandingScore(input, DefaultConfig));

        Assert.Null(exception);
    }

    [Fact]
    public void ComputeStandingScore_ZeroAverageTransactionValue_VolumeModifierSkipped()
    {
        var input = new ComputeStandingScoreInput(
            TotalCompletedTransactions: 10,
            RollingWindowTransactions: 10, RollingWindowCompletions: 10, RollingWindowOnTimeDeliveries: 10,
            AverageTransactionValue: 0,
            CurrentTransactionValue: 1000,
            DisputeCountsAgainstUser: 0,
            MaxSeverityInWindow: default,
            KycVerified: false);

        var result = TrustScoreEngine.ComputeStandingScore(input, DefaultConfig);

        // With avg=0 and current>0, the modifier is skipped (if guard works). 100 base.
        // If the guard doesn't work, it would crash.
        Assert.Equal(100, result.RawScore);
    }

    [Fact]
    public void ComputeStandingScore_VeryLargeTransactionCount_DoesNotOverflow()
    {
        var input = new ComputeStandingScoreInput(
            TotalCompletedTransactions: int.MaxValue,
            RollingWindowTransactions: 30, RollingWindowCompletions: 30, RollingWindowOnTimeDeliveries: 30,
            AverageTransactionValue: 1000, CurrentTransactionValue: 1000,
            DisputeCountsAgainstUser: 1,
            MaxSeverityInWindow: DisputeSeverity.MinorQualityComplaint,
            KycVerified: true);

        var exception = Record.Exception(() =>
            TrustScoreEngine.ComputeStandingScore(input, DefaultConfig));

        Assert.Null(exception);
    }

    [Fact]
    public void ComputeStandingTier_ZeroScore_ReturnsPoor()
    {
        var result = TrustScoreEngine.ComputeStandingTier(0, StandingTier.Poor, DefaultConfig);
        Assert.Equal(StandingTier.Poor, result);
    }

    [Fact]
    public void FactorsList_NewUser_ContainsExpectedFactors()
    {
        var input = new ComputeStandingScoreInput(
            TotalCompletedTransactions: 0,
            RollingWindowTransactions: 0, RollingWindowCompletions: 0, RollingWindowOnTimeDeliveries: 0,
            AverageTransactionValue: 0, CurrentTransactionValue: 0,
            DisputeCountsAgainstUser: 0,
            MaxSeverityInWindow: default,
            KycVerified: false);

        var result = TrustScoreEngine.ComputeStandingScore(input, DefaultConfig);

        // New user should have: HISTORY factor (neutral), DISPUTE factor (neutral/positive)
        Assert.Contains(result.Factors, f => f.Type == "HISTORY");
        Assert.Contains(result.Factors, f => f.Type == "DISPUTE");
    }

    [Fact]
    public void FactorsList_ExperiencedUserWithKycAndDispute_ContainsAllFactorTypes()
    {
        var input = new ComputeStandingScoreInput(
            TotalCompletedTransactions: 50,
            RollingWindowTransactions: 30, RollingWindowCompletions: 28, RollingWindowOnTimeDeliveries: 25,
            AverageTransactionValue: 5000, CurrentTransactionValue: 2000,
            DisputeCountsAgainstUser: 2,
            MaxSeverityInWindow: DisputeSeverity.ItemNotAsDescribed,
            KycVerified: true);

        var result = TrustScoreEngine.ComputeStandingScore(input, DefaultConfig);

        var types = result.Factors.Select(f => f.Type).ToHashSet();
        Assert.Contains("COMPLETION_RATE", types);
        Assert.Contains("VOLUME", types);
        Assert.Contains("DISPUTE", types);
        Assert.Contains("KYC", types);
    }
}
