using Microsoft.Extensions.Logging;

namespace PayGuard.Escrow.Services;

/// <summary>
/// Abstraction over a telephony provider's IVR (Interactive Voice Response) capabilities.
/// Supports placing outbound calls with DTMF capture, receiving inbound calls with ANI verification,
/// and verifying DTMF input against expected PIN values.
/// </summary>
public interface IIvrGateway
{
    /// <summary>
    /// Places an outbound call to the given phone number.
    /// When answered, plays the disclosure message and captures DTMF input.
    /// Returns a call reference (SID) for tracking the call lifecycle.
    /// </summary>
    /// <param name="toPhoneNumber">E.164/national destination number to call.</param>
    /// <param name="fromDisplayNumber">Caller ID displayed to the callee.</param>
    /// <param name="dtmfTimeoutSeconds">Seconds the provider waits for DTMF input.</param>
    /// <param name="callbackUrl">Provider webhook URL for call status/DTMF/recordings.</param>
    /// <param name="announcedPin">
    /// Optional 6-digit code read back aloud during the call (announce-only flow): the
    /// recipient hears the code and the seller/buyer enters it in the app — it is never
    /// typed into the phone keypad. Pass the dispatch half for the seller handoff call
    /// and the delivery half for the rider-arrival call. May be null for plain calls.
    /// </param>
    Task<IvrOutboundCallResult> PlaceOutboundCallAsync(
        string toPhoneNumber,
        string fromDisplayNumber,
        int dtmfTimeoutSeconds,
        string callbackUrl,
        string? announcedPin = null);

    /// <summary>
    /// Verifies DTMF digits entered during a call against the expected PIN.
    /// This is called from the webhook/callback endpoint when the IVR provider
    /// sends us the captured DTMF digits.
    /// </summary>
    bool VerifyDtmf(string dtmfEntered, string expectedPin);

    /// <summary>
    /// For inbound calls: checks if the caller's ANI (phone number) matches an
    /// expected rider phone number for an in-progress delivery.
    /// Returns the matched phone number if found, null otherwise.
    /// </summary>
    string? ResolveInboundCaller(string callerNumber, IReadOnlyList<string> expectedNumbers);
}

/// <summary>
/// Result of placing an outbound IVR call.
/// </summary>
public record IvrOutboundCallResult(
    string CallSid,
    bool CallAccepted,
    string? FailureReason = null);

/// <summary>
/// Mock implementation of IIvrGateway for development and testing.
/// Instead of placing real phone calls, it stores expected PINs in memory.
/// Use the dedicated /api/delivery/{transactionId}/mock-enter-dtmf endpoint
/// to simulate DTMF entry and verify the mock flow end-to-end.
/// </summary>
public class MockIvrGateway : IIvrGateway
{
    private readonly ILogger<MockIvrGateway> _logger;

    // Thread-safe storage for pending verifications: CallSid -> (ExpectedPin, CreatedAt)
    private static readonly Dictionary<string, MockCallState> PendingCalls = new();
    private static readonly object Lock = new();

    public MockIvrGateway(ILogger<MockIvrGateway> logger)
    {
        _logger = logger;
    }

    public Task<IvrOutboundCallResult> PlaceOutboundCallAsync(
        string toPhoneNumber,
        string fromDisplayNumber,
        int dtmfTimeoutSeconds,
        string callbackUrl,
        string? announcedPin = null)
    {
        var callSid = $"MOCK_CALL_{Guid.NewGuid():N}";

        lock (Lock)
        {
            PendingCalls[callSid] = new MockCallState
            {
                CallSid = callSid,
                ToPhoneNumber = toPhoneNumber,
                FromDisplayNumber = fromDisplayNumber,
                DtmfTimeoutSeconds = dtmfTimeoutSeconds,
                CallbackUrl = callbackUrl,
                ExpectedPin = null, // Set later when triggered
                CreatedAt = DateTime.UtcNow,
                IsInbound = false
            };
        }

        _logger.LogInformation(
            "[MOCK IVR] Outbound call placed to {Phone}: CallSid={CallSid}, timeout={Timeout}s, callback={Callback}, announced={Pin}",
            toPhoneNumber, callSid, dtmfTimeoutSeconds, callbackUrl, announcedPin ?? "<none>");

        return Task.FromResult(new IvrOutboundCallResult(callSid, CallAccepted: true));
    }

    public bool VerifyDtmf(string dtmfEntered, string expectedPin)
    {
        return string.Equals(dtmfEntered?.Trim(), expectedPin?.Trim(), StringComparison.Ordinal);
    }

    public string? ResolveInboundCaller(string callerNumber, IReadOnlyList<string> expectedNumbers)
    {
        var normalized = callerNumber?.Trim() ?? "";
        return expectedNumbers.FirstOrDefault(n =>
            string.Equals(n?.Trim(), normalized, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Sets the expected PIN for a pending call. Called when the delivery service
    /// triggers a dispatch/delivery confirmation.
    /// </summary>
    public static void SetExpectedPin(string callSid, string expectedPin)
    {
        lock (Lock)
        {
            if (PendingCalls.TryGetValue(callSid, out var state))
            {
                state.ExpectedPin = expectedPin;
            }
        }
    }

    /// <summary>
    /// Processes mock DTMF entry for a pending call.
    /// Returns (success, newStatus) where success indicates PIN match and
    /// newStatus indicates whether we're confirmed or locked out.
    /// </summary>
    public static MockDtmfResult ProcessDtmf(string callSid, string dtmfDigits)
    {
        lock (Lock)
        {
            if (!PendingCalls.TryGetValue(callSid, out var state))
                return new MockDtmfResult(false, false, "Call not found. Has it expired?");

            if (state.ExpectedPin is null)
                return new MockDtmfResult(false, false, "PIN not yet set for this call.");

            var match = string.Equals(dtmfDigits?.Trim(), state.ExpectedPin, StringComparison.Ordinal);
            state.AttemptCount++;

            var isLocked = state.AttemptCount >= 3;

            return new MockDtmfResult(
                match,
                isLocked,
                match
                    ? "PIN verified successfully."
                    : isLocked
                        ? $"Maximum attempts exceeded ({state.AttemptCount}). Call locked."
                        : $"Invalid PIN. Attempt {state.AttemptCount}/3.");
        }
    }

    /// <summary>
    /// Creates a mock inbound call (rider -> system) for testing.
    /// </summary>
    public static string CreateInboundCall(string fromNumber, string toNumber)
    {
        var callSid = $"MOCK_INBOUND_{Guid.NewGuid():N}";

        lock (Lock)
        {
            PendingCalls[callSid] = new MockCallState
            {
                CallSid = callSid,
                ToPhoneNumber = toNumber,
                FromDisplayNumber = fromNumber,
                IsInbound = true,
                CreatedAt = DateTime.UtcNow
            };
        }

        return callSid;
    }

    /// <summary>
    /// Returns the pending call state for diagnostics.
    /// </summary>
    public static MockCallState? GetCallState(string callSid)
    {
        lock (Lock)
        {
            return PendingCalls.TryGetValue(callSid, out var state) ? state : null;
        }
    }

    /// <summary>
    /// Cleans up stale mock calls (older than 30 minutes).
    /// </summary>
    public static void CleanupStaleCalls()
    {
        lock (Lock)
        {
            var cutoff = DateTime.UtcNow.AddMinutes(-30);
            var stale = PendingCalls.Where(kv => kv.Value.CreatedAt < cutoff).Select(kv => kv.Key).ToList();
            foreach (var key in stale)
                PendingCalls.Remove(key);
        }
    }
}

/// <summary>
/// State of a mock call — stored in memory for the MockIvrGateway.
/// </summary>
public class MockCallState
{
    public string CallSid { get; set; } = string.Empty;
    public string ToPhoneNumber { get; set; } = string.Empty;
    public string FromDisplayNumber { get; set; } = string.Empty;
    public int DtmfTimeoutSeconds { get; set; } = 8;
    public string? CallbackUrl { get; set; }
    public string? ExpectedPin { get; set; }
    public int AttemptCount { get; set; }
    public bool IsInbound { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Result of a mock DTMF verification attempt.
/// </summary>
public record MockDtmfResult(bool IsMatch, bool IsLocked, string Message);
