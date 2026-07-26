using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Application;
using static PayGuard.Fraud.Detection;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Wraps the F# fraud detection engine (<c>PayGuard.Fraud.Detection.analyzeTransactionForCSharp</c>)
/// and parses its pipe-delimited result string into a structured <see cref="FraudCheckResult"/>.
/// </summary>
public partial class FraudDetectionService
{
    private readonly ILogger<FraudDetectionService> _logger;

    // Regex to parse: "Score=25|Level=Medium|Flags=..., ...|Action=..."
    [GeneratedRegex(@"^Score=(\d+)\|Level=([^|]+)\|Flags=([^|]*)\|Action=(.+)$")]
    private static partial Regex FraudResultRegex();

    public FraudDetectionService(ILogger<FraudDetectionService> logger)
    {
        _logger = logger;
    }

    public virtual Task<FraudCheckResult> AnalyzeTransactionAsync(
        decimal amount,
        string currency,
        int transactionCount24h,
        decimal averageTransactionAmount,
        CancellationToken cancellationToken = default)
    {
        // 🐴 ponytail: This overload hardcodes user age/new-user defaults for backward compatibility
        // with existing callers. New code should use the overload with explicit
        // userAgeDays and isNewUser parameters. The values (30 days, not new) are
        // placeholders — the Identity module integration to pass real values is
        // tracked as a P2 improvement.
        return AnalyzeTransactionAsync(amount, currency, transactionCount24h,
            averageTransactionAmount, 30, false, cancellationToken);
    }

    /// <summary>
    /// Analyzes a transaction for fraud indicators with explicit user age and new-user flags.
    /// Both <paramref name="userAgeDays"/> and <paramref name="isNewUser"/> should come from
    /// the Identity module's registration data. The intent of providing both is that
    /// <paramref name="isNewUser"/> captures accounts created within the current session/grace
    /// period, while <paramref name="userAgeDays"/> captures the actual account age for scoring.
    /// </summary>
    public virtual Task<FraudCheckResult> AnalyzeTransactionAsync(
        decimal amount,
        string currency,
        int transactionCount24h,
        decimal averageTransactionAmount,
        int userAgeDays,
        bool isNewUser,
        CancellationToken cancellationToken = default)
    {
        var rawResult = analyzeTransactionForCSharp(
            amount,
            currency,
            userAgeDays,
            transactionCount24h,
            isNewUser,
            averageTransactionAmount);

        var result = ParseResult(rawResult);

        _logger.LogDebug(
            "Fraud check: Amount={Amount} {Currency}, Tx24h={TxCount}, Avg={AvgAmount}, " +
            "UserAge={UserAgeDays}d, IsNew={IsNewUser} -> Score={Score}, Level={Level}, Action={Action}",
            amount, currency, transactionCount24h, averageTransactionAmount,
            userAgeDays, isNewUser,
            result.Score, result.Level, result.RecommendedAction);

        return Task.FromResult(result);
    }

    /// <summary>
    /// Parses the pipe-delimited string from F# into a <see cref="FraudCheckResult"/>.
    /// Expected format: "Score=25|Level=Medium|Flags=f1, f2|Action=Allow"
    /// </summary>
    public static FraudCheckResult ParseResult(string raw)
    {
        var match = FraudResultRegex().Match(raw);
        if (!match.Success)
        {
            // Fallback: return a safe default if parsing fails
            return new FraudCheckResult(0, "Low", [], "Allow");
        }

        var score = int.Parse(match.Groups[1].Value);
        var level = match.Groups[2].Value;
        var flagsRaw = match.Groups[3].Value;
        var action = match.Groups[4].Value;

        var flags = string.IsNullOrWhiteSpace(flagsRaw)
            ? []
            : flagsRaw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .ToList().AsReadOnly();

        return new FraudCheckResult(score, level, flags, action);
    }
}
