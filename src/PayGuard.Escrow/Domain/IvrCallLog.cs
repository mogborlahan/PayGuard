using PayGuard.Shared.Abstractions;

namespace PayGuard.Escrow.Domain;

/// <summary>
/// Leg of the IVR call — dispatch (outbound to rider) or delivery (inbound from rider).
/// </summary>
public enum IvrCallLeg
{
    Dispatch = 0,
    Delivery = 1
}

/// <summary>
/// Direction of the IVR call.
/// </summary>
public enum IvrCallDirection
{
    Outbound = 0,
    Inbound = 1
}

/// <summary>
/// Outcome of an IVR call.
/// </summary>
public enum IvrCallResult
{
    Match = 0,
    Mismatch = 1,
    NoAnswer = 2,
    Dropped = 3,
    Timeout = 4
}

/// <summary>
/// Append-only log of every IVR call placed or received for delivery verification.
/// This table is never updated — only inserted — so it holds up as evidence for dispute resolution.
/// </summary>
public class IvrCallLog : BaseEntity
{
    /// <summary>The delivery record this call belongs to.</summary>
    public Guid DeliveryRecordId { get; private set; }

    /// <summary>Which leg of the delivery this call is for.</summary>
    public IvrCallLeg Leg { get; private set; }

    /// <summary>Whether the call was outbound (system → rider) or inbound (rider → system).</summary>
    public IvrCallDirection Direction { get; private set; }

    /// <summary>Phone number the call was FROM.</summary>
    public string FromNumber { get; private set; } = string.Empty;

    /// <summary>Phone number the call was TO.</summary>
    public string ToNumber { get; private set; } = string.Empty;

    /// <summary>The DTMF digits entered by the caller (stored hashed after verification).</summary>
    public string? DtmfEnteredHash { get; private set; }

    /// <summary>Outcome of the call.</summary>
    public IvrCallResult Result { get; private set; }

    /// <summary>Duration of the call in milliseconds.</summary>
    public int CallDurationMs { get; private set; }

    /// <summary>Provider's call SID/reference for traceability.</summary>
    public string? ProviderCallSid { get; private set; }

    /// <summary>URL to the call recording (if available).</summary>
    public string? RecordingUrl { get; private set; }

    /// <summary>Whether the warning disclosure was played before DTMF capture.</summary>
    public bool DisclosurePlayed { get; private set; }

    /// <summary>Free-text notes (e.g., "retry after dropped call").</summary>
    public string? Notes { get; private set; }

    private IvrCallLog() { }

    public IvrCallLog(
        Guid deliveryRecordId,
        IvrCallLeg leg,
        IvrCallDirection direction,
        string fromNumber,
        string toNumber,
        IvrCallResult result,
        string? providerCallSid = null,
        int callDurationMs = 0,
        bool disclosurePlayed = false,
        string? notes = null)
    {
        DeliveryRecordId = deliveryRecordId;
        Leg = leg;
        Direction = direction;
        FromNumber = fromNumber;
        ToNumber = toNumber;
        Result = result;
        ProviderCallSid = providerCallSid ?? string.Empty;
        CallDurationMs = callDurationMs;
        DisclosurePlayed = disclosurePlayed;
        Notes = notes;
    }

    /// <summary>
    /// Records the DTMF digits entered (stored as hash) after verification.
    /// </summary>
    public void RecordDtmf(string dtmfEntered)
    {
        DtmfEnteredHash = HashDtmf(dtmfEntered);
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Updates the call result (e.g., from InProgress to Match/Mismatch).
    /// </summary>
    public void UpdateResult(IvrCallResult result, int? callDurationMs = null, string? recordingUrl = null)
    {
        Result = result;
        if (callDurationMs.HasValue)
            CallDurationMs = callDurationMs.Value;
        if (recordingUrl is not null)
            RecordingUrl = recordingUrl;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Clears the recording URL (called by cleanup service when the recording
    /// is deleted from MinIO after the retention period expires).
    /// </summary>
    public void ClearRecordingUrl()
    {
        RecordingUrl = null;
        UpdatedAt = DateTime.UtcNow;
    }

    private static string HashDtmf(string dtmf)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(dtmf);
        using var sha = System.Security.Cryptography.SHA256.Create();
        var hash = sha.ComputeHash(bytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}

/// <summary>
/// System-wide rate limit counter for IVR calls, preventing distributed brute-force attacks.
/// Tracks calls and mismatches per minute/hour across the entire platform.
/// </summary>
public class IvrRateLimitCounter : BaseEntity
{
    /// <summary>Start of the rate-limiting window.</summary>
    public DateTime WindowStart { get; private set; }

    /// <summary>Window type: PerMinute or PerHour.</summary>
    public IvrRateLimitWindow WindowType { get; private set; }

    /// <summary>Total calls in this window.</summary>
    public int CallCount { get; private set; }

    /// <summary>Total DTMF mismatches in this window.</summary>
    public int MismatchCount { get; private set; }

    private IvrRateLimitCounter() { }

    public IvrRateLimitCounter(DateTime windowStart, IvrRateLimitWindow windowType)
    {
        WindowStart = windowStart;
        WindowType = windowType;
    }

    public void IncrementCall()
    {
        CallCount++;
        UpdatedAt = DateTime.UtcNow;
    }

    public void IncrementMismatch()
    {
        MismatchCount++;
        UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// Returns true if the mismatch rate exceeds the safety threshold (>10% mismatches or >5 mismatches per minute).
    /// </summary>
    public bool IsMismatchRateExcessive()
    {
        if (WindowType == IvrRateLimitWindow.PerMinute)
            return MismatchCount >= 5;

        // PerHour: flag if >10% mismatch rate with at least 20 calls
        return CallCount >= 20 && (decimal)MismatchCount / CallCount > 0.1m;
    }
}

public enum IvrRateLimitWindow
{
    PerMinute = 0,
    PerHour = 1
}
