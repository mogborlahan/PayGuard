namespace PayGuard.Escrow.Application;

/// <summary>
/// Result of a fraud check, parsed from the F# fraud detection engine.
/// </summary>
public record FraudCheckResult(
    int Score,
    string Level,
    IReadOnlyList<string> Flags,
    string RecommendedAction)
{
    /// <summary>
    /// Returns true if the recommended action should block the transaction
    /// (Critical → Block, High → ManualReview requires intervention).
    /// </summary>
    public bool IsBlocking => RecommendedAction is "Block" or "ManualReview";
}

/// <summary>
/// Service that evaluates transaction risk using the F# fraud detection engine.
/// </summary>
public interface IFraudDetectionService
{
    /// <summary>
    /// Analyzes a transaction for fraud indicators and returns a risk assessment.
    /// </summary>
    Task<FraudCheckResult> AnalyzeTransactionAsync(
        decimal amount,
        string currency,
        int transactionCount24h,
        decimal averageTransactionAmount,
        CancellationToken cancellationToken = default);
}
