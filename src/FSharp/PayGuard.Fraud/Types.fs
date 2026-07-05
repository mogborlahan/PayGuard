/// Fraud detection types for PayGuard excrow risk scoring.
namespace PayGuard.Fraud

/// Risk level classification based on the overall risk score.
type RiskLevel =
    | Low = 0
    | Medium = 1
    | High = 2
    | Critical = 3

/// Result returned by the fraud detection engine.
type FraudResult = {
    Score: int
    Level: string
    Flags: string list
    RecommendedAction: string
}
