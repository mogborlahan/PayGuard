/// Fraud detection types for PayGuard excrow risk scoring.
namespace PayGuard.Fraud

/// Result returned by the fraud detection engine.
type FraudResult = {
    Score: int
    Level: string
    Flags: string list
    RecommendedAction: string
}
