namespace PayGuard.KYC.Application;

/// <summary>
/// Calculates the user's KYC trust score based on verified identity components.
///
/// Scoring breakdown (buyer, max 40):
///   1. NIN verified + liveness (face match):  20 points
///   2. Phone verified + Email verified:        5 points
///   3. BVN verified + Bank account added:     15 points (BVN=10, Bank=5)
///   Buyer max:                                40 points
///
/// Scoring breakdown (seller, max 100):
///   1. Buyer components (above):              40 points
///   2. KYB documents uploaded &amp; verified:     60 points
///   Seller max:                               100 points
/// </summary>
public static class KycScoreCalculator
{
    // Buyer components
    public const int NinPlusLivenessScore = 20;     // NIN + face match (combined)
    public const int PhonePlusEmailScore = 5;        // Phone + email (combined)
    public const int BvnScore = 10;                  // BVN verification
    public const int BankAccountScore = 5;           // Bank account added
    public const int MaxBuyerScore = NinPlusLivenessScore + PhonePlusEmailScore + BvnScore + BankAccountScore; // 40

    // Seller-only components
    public const int KybScore = 60;                  // KYB document verification
    public const int MaxSellerScore = MaxBuyerScore + KybScore; // 100

    /// <summary>
    /// Calculates the buyer trust score (0-40) based on which KYC components
    /// the user has completed.
    /// </summary>
    public static int CalculateBuyerScore(
        bool ninVerified, bool faceMatched,
        bool phoneVerified, bool emailVerified,
        bool bvnVerified, bool bankAccountAdded)
    {
        var score = 0;
        // NIN + liveness: both must be verified to get the 20 points
        if (ninVerified && faceMatched) score += NinPlusLivenessScore;
        // Phone + email: both must be verified to get the 5 points
        if (phoneVerified && emailVerified) score += PhonePlusEmailScore;
        // BVN: 10 points
        if (bvnVerified) score += BvnScore;
        // Bank account: 5 points
        if (bankAccountAdded) score += BankAccountScore;
        return Math.Clamp(score, 0, MaxBuyerScore);
    }

    /// <summary>
    /// Calculates the seller trust score (0-100) including KYB document verification.
    /// </summary>
    public static int CalculateSellerScore(
        bool ninVerified, bool faceMatched,
        bool phoneVerified, bool emailVerified,
        bool bvnVerified, bool bankAccountAdded,
        bool kybVerified)
    {
        var buyerScore = CalculateBuyerScore(ninVerified, faceMatched, phoneVerified, emailVerified, bvnVerified, bankAccountAdded);
        var score = buyerScore;
        if (kybVerified) score += KybScore;
        return Math.Clamp(score, 0, MaxSellerScore);
    }
}
