using System.Text;
using Microsoft.Extensions.Logging;

namespace PayGuard.Escrow.Services;

/// <summary>
/// Self-hosted Asterisk implementation of <see cref="IIvrGateway"/> (provider name "asterisk").
///
/// Places outbound calls by writing atomic <c>.call</c> files into the Asterisk outgoing spool
/// (<c>/var/spool/asterisk/outgoing</c>). The companion <c>payguard-asterisk</c> docker-compose
/// service runs the PBX, and the spool directory is shared between the two containers via a
/// named volume (<c>asterisk_spool</c>).
///
/// The dialplan (<c>asterisk-config/extensions.conf</c>) answers the call and reads the announced
/// code back digit-by-digit. This matches PayGuard's announce-only flow: the call announces a
/// 6-digit half of the split 12-digit code to the rider, and the seller/buyer then enters it in
/// the app for verification — it is never typed into the phone keypad.
///
/// Configuration (<c>Asterisk:*</c>):
/// <list type="bullet">
/// <item><c>SpoolDirectory</c> — path to the Asterisk outgoing spool (default <c>/var/spool/asterisk/outgoing</c>).</item>
/// <item><c>DefaultEndpoint</c> — SIP endpoint used when no explicit phone→endpoint mapping exists (default <c>rider-phone</c>).</item>
/// <item><c>EndpointOverrides</c> — optional section mapping a phone number → SIP endpoint.</item>
/// <item><c>FromDisplayNumber</c> — caller ID presented to the callee (default <c>+2348000000000</c>).</item>
/// <item><c>MaxRetries</c>, <c>RetryTimeSeconds</c>, <c>WaitTimeSeconds</c> — <c>.call</c> dialing parameters.</item>
/// </list>
/// The gateway is registered with the IVR adapter selector, so it is switchable at runtime from
/// Admin → Adapters → IVR without any code change, and it is dormant (not the active provider)
/// until an admin activates it.
/// </summary>
public class AsteriskIvrGateway : IIvrGateway
{
    /// <summary>Adapter-selector provider name (must match the mapper arms in Web/AdminApi Program.cs).</summary>
    public const string ProviderName = "asterisk";

    private const string DialplanContext = "outbound-voice-otp";

    private readonly ILogger<AsteriskIvrGateway> _logger;
    private readonly string _spoolDirectory;
    private readonly string _defaultEndpoint;
    private readonly IReadOnlyDictionary<string, string> _endpointOverrides;
    private readonly string _fromDisplayNumber;
    private readonly int _maxRetries;
    private readonly int _retryTimeSeconds;
    private readonly int _waitTimeSeconds;

    public AsteriskIvrGateway(
        ILogger<AsteriskIvrGateway> logger,
        string spoolDirectory,
        string defaultEndpoint,
        IReadOnlyDictionary<string, string>? endpointOverrides = null,
        string fromDisplayNumber = "+2348000000000",
        int maxRetries = 1,
        int retryTimeSeconds = 30,
        int waitTimeSeconds = 25)
    {
        _logger = logger;
        _spoolDirectory = spoolDirectory;
        _defaultEndpoint = defaultEndpoint;
        _endpointOverrides = endpointOverrides ?? new Dictionary<string, string>();
        _fromDisplayNumber = fromDisplayNumber;
        _maxRetries = Math.Max(0, maxRetries);
        _retryTimeSeconds = Math.Max(1, retryTimeSeconds);
        _waitTimeSeconds = Math.Max(1, waitTimeSeconds);
    }

    public Task<IvrOutboundCallResult> PlaceOutboundCallAsync(
        string toPhoneNumber,
        string fromDisplayNumber,
        int dtmfTimeoutSeconds,
        string callbackUrl,
        string? announcedPin = null)
    {
        // Announce-only flow expects a 6-digit half of the split 12-digit code.
        if (!string.IsNullOrEmpty(announcedPin) && !IsSixDigitCode(announcedPin))
        {
            _logger.LogWarning("[ASTERISK] Rejected call with invalid announced code '{Pin}'", announcedPin);
            return Task.FromResult(new IvrOutboundCallResult(
                string.Empty, false, "Announced code must be exactly 6 digits."));
        }

        if (string.IsNullOrWhiteSpace(toPhoneNumber))
        {
            return Task.FromResult(new IvrOutboundCallResult(
                string.Empty, false, "Destination phone number is required."));
        }

        if (string.IsNullOrWhiteSpace(_spoolDirectory) || !Directory.Exists(_spoolDirectory))
        {
            // Graceful degradation: without the shared spool the call cannot be queued, but the
            // delivery flow must not crash — the caller surfaces this as a failed call attempt.
            _logger.LogWarning(
                "[ASTERISK] Spool directory '{Spool}' is not available — is the payguard-asterisk container running " +
                "with the shared volume mounted?", _spoolDirectory);
            return Task.FromResult(new IvrOutboundCallResult(
                string.Empty, false,
                "Asterisk spool is not available. Start the payguard-asterisk service and verify the shared spool volume."));
        }

        var endpoint = ResolveEndpoint(toPhoneNumber);
        var trackingId = Guid.NewGuid().ToString("N")[..8];
        var callSid = $"ASTERISK_{trackingId}";

        var lines = new List<string>
        {
            $"Channel: PJSIP/{endpoint}",
            $"MaxRetries: {_maxRetries}",
            $"RetryTime: {_retryTimeSeconds}",
            $"WaitTime: {_waitTimeSeconds}",
            $"Context: {DialplanContext}",
            "Extension: s",
            "Priority: 1",
            $"CallerID: {_fromDisplayNumber}",
            // Carried as a channel variable so the Asterisk ARI monitor can correlate the
            // hangup back to this PayGuard call and replay it into the IVR webhook pipeline.
            $"Set: CALL_SID={callSid}"
        };
        if (!string.IsNullOrEmpty(announcedPin))
            lines.Add($"Set: ANNOUNCED_CODE={announcedPin}");

        // Atomic write: write the temp file in the spool's PARENT directory (same filesystem,
        // so the rename below is an atomic rename), then move it INTO the watched directory.
        // Two reasons this shape matters:
        //   1. A cross-filesystem move (e.g. /tmp → spool) is NOT atomic — Asterisk could see a
        //      partially written file.
        //   2. This Asterisk build's spool scanner picks up files from inside the spool even
        //      while they are being written (dotfiles included), so the temp must never sit in
        //      the scanned directory at all.
        // Line endings are written as '\n' explicitly — Environment.NewLine is CRLF on Windows
        // and Asterisk's call-file parser has historically mis-parsed CRLF files.
        var spoolPath = Path.TrimEndingDirectorySeparator(_spoolDirectory);
        var parentDir = Path.GetDirectoryName(spoolPath) ?? spoolPath;
        var tempFile = Path.Combine(parentDir, $".{trackingId}.tmp");
        var finalFile = Path.Combine(spoolPath, $"{trackingId}.call");
        try
        {
            File.WriteAllText(tempFile, string.Join('\n', lines) + "\n", Encoding.UTF8);
            File.Move(tempFile, finalFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryCleanup(tempFile);
            _logger.LogError(ex, "[ASTERISK] Failed to queue call file in {Spool}", _spoolDirectory);
            return Task.FromResult(new IvrOutboundCallResult(
                string.Empty, false, $"Failed to queue the Asterisk call: {ex.Message}"));
        }

        _logger.LogInformation(
            "[ASTERISK] Call queued to endpoint '{Endpoint}' (phone {Phone}): CallSid={CallSid}, announced={Pin}",
            endpoint, toPhoneNumber, callSid, announcedPin ?? "<none>");

        return Task.FromResult(new IvrOutboundCallResult(callSid, true));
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
    /// Resolves a rider phone number to a PJSIP endpoint. Uses <c>EndpointOverrides</c> when an
    /// explicit mapping exists, otherwise the <c>DefaultEndpoint</c> (lab setup: all test riders
    /// map to the single registered softphone).
    /// </summary>
    private string ResolveEndpoint(string phoneNumber)
    {
        if (_endpointOverrides.TryGetValue(phoneNumber, out var endpoint) && !string.IsNullOrWhiteSpace(endpoint))
            return endpoint;
        return _defaultEndpoint;
    }

    private static bool IsSixDigitCode(string pin) =>
        pin.Length == 6 && pin.All(c => c is >= '0' and <= '9');

    private static void TryCleanup(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // Best-effort cleanup of a partial temp file — never mask the original error.
        }
    }
}
