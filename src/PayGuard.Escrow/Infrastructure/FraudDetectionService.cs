using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Application;
using static PayGuard.Fraud.Detection;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Wraps the F# fraud detection engine (<c>PayGuard.Fraud.Detection.analyzeTransactionForCSharp</c>)
/// and parses its pipe-delimited result string into a structured <see cref="FraudCheckResult"/>.
/// </summary>
public partial class FraudDetectionService : IFraudDetectionService
{
    private readonly ILogger<FraudDetectionService> _logger;

    // Regex to parse: "Score=25|Level=Medium|Flags=..., ...|Action=..."
    [GeneratedRegex(@"^Score=(\d+)\|Level=([^|]+)\|Flags=([^|]*)\|Action=(.+)$")]
    private static partial Regex FraudResultRegex();

    public FraudDetectionService(ILogger<FraudDetectionService> logger)
    {
        _logger = logger;
    }

    public Task<FraudCheckResult> AnalyzeTransactionAsync(
        decimal amount,
        string currency,
        int transactionCount24h,
        decimal averageTransactionAmount,
        CancellationToken cancellationToken = default)
    {
        // The F# module also accepts userAgeDays and isNewUser, but those require
        // data from the Identity module. For now we pass sensible defaults (30 days, not new).
        // These can be enriched when Identity → Escrow integration is added.
        const int defaultUserAgeDays = 30;
        const bool defaultIsNewUser = false;

        var rawResult = analyzeTransactionForCSharp(
            amount,
            currency,
            defaultUserAgeDays,
            transactionCount24h,
            defaultIsNewUser,
            averageTransactionAmount);

        var result = ParseResult(rawResult);

        _logger.LogDebug(
            "Fraud check: Amount={Amount} {Currency}, Tx24h={TxCount}, Avg={AvgAmount} → Score={Score}, Level={Level}, Action={Action}",
            amount, currency, transactionCount24h, averageTransactionAmount,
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
