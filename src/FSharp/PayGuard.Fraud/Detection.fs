module PayGuard.Fraud.Detection

open System

/// Calculate a risk score (0-100) and classify the risk level.
let private classifyScore (score: int) : string =
    if score >= 75 then "Critical"
    elif score >= 50 then "High"
    elif score >= 25 then "Medium"
    else "Low"

/// Determine the recommended action based on the risk level.
let private recommendAction (score: int) (level: string) : string =
    match level with
    | "Critical" -> "Block"
    | "High" -> "ManualReview"
    | "Medium" -> "RequireAdditionalVerification"
    | _ -> "Allow"

/// Check transaction amount against high-value thresholds.
let private checkAmountThreshold (amount: decimal) (currency: string) =
    let threshold =
        match currency.ToUpperInvariant() with
        | "NGN" -> 5_000_000m
        | "USD" -> 10_000m
        | "EUR" -> 8_000m
        | "GBP" -> 7_000m
        | _ -> 1_000_000m

    if amount > threshold then Some $"Amount {amount} {currency} exceeds {threshold} threshold"
    elif amount > threshold / 2m then Some $"Amount {amount} {currency} is near {threshold} threshold"
    else None

/// Check if the user account is very new (high risk).
let private checkNewUser (isNewUser: bool) (userAgeDays: int) =
    if isNewUser then Some "New user account"
    elif userAgeDays < 7 then Some $"Account only {userAgeDays} days old"
    else None

/// Check for unusually high transaction velocity.
let private checkTransactionVelocity (count24h: int) =
    if count24h > 20 then Some $"{count24h} transactions in 24 hours"
    elif count24h > 10 then Some $"{count24h} transactions in 24 hours (elevated)"
    else None

/// Check for unusual amount compared to user's average.
let private checkAmountDeviation (amount: decimal) (averageAmount: decimal) =
    if averageAmount = 0m then None
    else
        let ratio = amount / averageAmount
        if ratio > 10m then Some $"Amount is {ratio:N0}x the user average"
        elif ratio > 5m then Some $"Amount is {ratio:N0}x the user average"
        else None

/// Analyze a transaction for fraud indicators.
/// Returns a FraudResult with score, level, flags, and recommended action.
let analyzeTransaction
    (amount: decimal)
    (currency: string)
    (userAgeDays: int)
    (transactionCount24h: int)
    (isNewUser: bool)
    (averageTransactionAmount: decimal)
    : FraudResult =

    let flags = ResizeArray<string>()

    let check f =
        match f with
        | Some msg -> flags.Add(msg)
        | None -> ()

    check (checkAmountThreshold amount currency)
    check (checkNewUser isNewUser userAgeDays)
    check (checkTransactionVelocity transactionCount24h)
    check (checkAmountDeviation amount averageTransactionAmount)

    let score =
        let mutable s = 0
        if amount > 1_000_000m then s <- s + 30
        elif amount > 500_000m then s <- s + 20
        elif amount > 100_000m then s <- s + 10
        if isNewUser || userAgeDays < 7 then s <- s + 25
        if transactionCount24h > 20 then s <- s + 25
        elif transactionCount24h > 10 then s <- s + 15
        if averageTransactionAmount > 0m && amount / averageTransactionAmount > 5m then s <- s + 20
        min s 100

    let level = classifyScore score

    {
        Score = score
        Level = level
        Flags = Seq.toList flags
        RecommendedAction = recommendAction score level
    }

/// C#-friendly wrapper that takes/returns primitive types only.
/// Returns a JSON-like string: "Score=25|Level=Medium|Flags=...|Action=..."
let analyzeTransactionForCSharp
    (amount: decimal)
    (currency: string)
    (userAgeDays: int)
    (transactionCount24h: int)
    (isNewUser: bool)
    (averageTransactionAmount: decimal)
    : string =

    let result = analyzeTransaction amount currency userAgeDays transactionCount24h isNewUser averageTransactionAmount
    let flagsStr = String.Join(", ", result.Flags)
    $"Score={result.Score}|Level={result.Level}|Flags={flagsStr}|Action={result.RecommendedAction}"
