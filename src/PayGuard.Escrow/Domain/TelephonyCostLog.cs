using PayGuard.Shared.Abstractions;

namespace PayGuard.Escrow.Domain;

/// <summary>
/// Status of a telephony cost entry.
/// </summary>
public enum CostStatus
{
    /// <summary>Cost is estimated based on call duration and known provider rates.</summary>
    Estimated = 0,
    /// <summary>Cost calculated from actual call duration (rate-based estimate, not provider invoice).</summary>
    Actual = 1,
    /// <summary>Cost confirmed on provider invoice/billing cycle.</summary>
    Billed = 2
}

/// <summary>
/// Append-only log of every telephony (IVR) call cost incurred for delivery verification.
/// Each row tracks the estimated or actual cost of a single IVR call leg (dispatch or delivery),
/// enabling per-transaction cost analysis, provider cost comparison, and budget tracking.
/// </summary>
public class TelephonyCostLog : BaseEntity
{
    /// <summary>The delivery record this cost belongs to.</summary>
    public Guid DeliveryRecordId { get; private set; }

    /// <summary>Provider call SID for correlation with the IVR call log.</summary>
    public string CallSid { get; private set; } = string.Empty;

    /// <summary>Which telephony provider handled this call (e.g., "africastalking", "twilio", "mock").</summary>
    public string Provider { get; private set; } = string.Empty;

    /// <summary>Which leg of the delivery this call was for.</summary>
    public IvrCallLeg Leg { get; private set; }

    /// <summary>Duration of the call in milliseconds.</summary>
    public int CallDurationMs { get; private set; }

    /// <summary>Estimated cost of the call calculated from duration × provider rate.</summary>
    public decimal EstimatedCost { get; private set; }

    /// <summary>Actual cost reported by the provider (null until billing confirmation).</summary>
    public decimal? ActualCost { get; private set; }

    /// <summary>Currency of the cost values (e.g., "NGN", "USD").</summary>
    public string Currency { get; private set; } = "NGN";

    /// <summary>Per-minute rate used for this call in the currency specified.</summary>
    public decimal RatePerMinute { get; private set; }

    /// <summary>Status of the cost entry — Estimated, Actual, or Billed.</summary>
    public CostStatus Status { get; private set; } = CostStatus.Estimated;

    /// <summary>Free-text notes about this cost entry (e.g., "weekend surcharge applied").</summary>
    public string? Notes { get; private set; }

    private TelephonyCostLog() { }

    public TelephonyCostLog(
        Guid deliveryRecordId,
        string callSid,
        string provider,
        IvrCallLeg leg,
        int callDurationMs,
        decimal estimatedCost,
        string currency = "NGN",
        decimal ratePerMinute = 0,
        CostStatus status = CostStatus.Estimated,
        string? notes = null)
    {
        DeliveryRecordId = deliveryRecordId;
        CallSid = callSid;
        Provider = provider;
        Leg = leg;
        CallDurationMs = callDurationMs;
        EstimatedCost = estimatedCost;
        Currency = currency;
        RatePerMinute = ratePerMinute;
        Status = status;
        Notes = notes;
    }

    /// <summary>
    /// Updates the cost entry with the recalculated cost based on actual call duration.
    /// Transitions status from Estimated to Actual (duration-confirmed).
    /// The cost is still rate-based, not provider-billed — use MarkBilled() when
    /// the provider invoice confirms the exact amount.
    /// </summary>
    public void SetDurationCost(decimal recalculatedCost, string? notes = null)
    {
        ActualCost = recalculatedCost;
        Status = CostStatus.Actual;
        if (notes is not null)
            Notes = notes;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Marks the cost as billed (confirmed on provider invoice).
    /// </summary>
    public void MarkBilled(string? notes = null)
    {
        Status = CostStatus.Billed;
        if (notes is not null)
            Notes = notes;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Calculates estimated cost from call duration and per-minute rate.
    /// </summary>
    public static decimal CalculateCost(
        int callDurationMs,
        decimal ratePerMinute,
        int roundingSeconds = 60)
    {
        if (callDurationMs <= 0) return 0m;

        var callDurationSeconds = callDurationMs / 1000;

        // Round up to the nearest rounding interval (default 60s = per-minute rounding)
        var roundedSeconds = ((callDurationSeconds + roundingSeconds - 1) / roundingSeconds) * roundingSeconds;
        var minutes = roundedSeconds / 60m;

        return Math.Round(minutes * ratePerMinute, 2);
    }

    /// <summary>
    /// Returns the best available cost — actual if available, otherwise estimated.
    /// </summary>
    public decimal EffectiveCost => ActualCost ?? EstimatedCost;
}

/// <summary>
/// Known telephony provider rates for cost estimation.
/// These rates are based on standard provider pricing and should be updated
/// periodically. For precise billing, always use ActualCost from provider webhooks/invoices.
/// </summary>
public static class TelephonyProviderRates
{
    /// <summary>
    /// Africa's Talking Voice per-minute rates by destination type (NGN).
    /// Rates: https://africastalking.com/pricing
    /// </summary>
    public static class AfricaTalking
    {
        /// <summary>Calls to Nigerian mobile numbers (~₦20/min).</summary>
        public const decimal NigeriaMobile = 20.00m;

        /// <summary>Calls to other African countries (~₦40/min).</summary>
        public const decimal AfricaMobile = 40.00m;

        /// <summary>Calls to international numbers (~₦60/min).</summary>
        public const decimal International = 60.00m;
    }

    /// <summary>
    /// Twilio Voice per-minute rates (NGN-equivalent).
    /// Rates: https://www.twilio.com/voice/pricing/ng
    /// </summary>
    public static class Twilio
    {
        /// <summary>Calls to Nigerian mobile numbers (~₦25/min).</summary>
        public const decimal NigeriaMobile = 25.00m;

        /// <summary>Calls to toll-free numbers (~₦15/min).</summary>
        public const decimal TollFree = 15.00m;

        /// <summary>Calls to international numbers (~₦70/min).</summary>
        public const decimal International = 70.00m;
    }

    /// <summary>Mock provider — no cost.</summary>
    public const decimal Mock = 0m;

    /// <summary>
    /// Gets the default per-minute rate for a given provider (in NGN).
    /// Returns the rate for Nigerian mobile numbers by default.
    /// </summary>
    public static decimal GetRate(string provider) => provider?.ToLowerInvariant() switch
    {
        "africastalking" => AfricaTalking.NigeriaMobile,
        "twilio" => Twilio.NigeriaMobile,
        "mock" => Mock,
        _ => Mock
    };
}
