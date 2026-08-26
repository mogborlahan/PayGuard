using Microsoft.Extensions.Logging;

namespace PayGuard.Escrow.Services;

/// <summary>
/// WebRTC variant of the self-hosted Asterisk IVR provider (provider name "webrtc").
///
/// The mechanism is identical to <see cref="AsteriskIvrGateway"/> — atomic <c>.call</c> files
/// into the shared spool — but the default dial target is the Asterisk <b>WebRTC endpoint</b>
/// (<c>webrtc-rider</c>, WSS transport) instead of a SIP softphone. The callee registers in a
/// browser/app via WebSocket (no softphone installation), so riders/partners who already use the
/// app can answer the announce-only verification call in-browser.
///
/// It is registered as its own adapter provider ("webrtc") alongside "asterisk" and the cloud
/// providers, so it is independently switchable from Admin → Adapters → IVR. Configuration keys
/// are the same as <see cref="AsteriskIvrGateway"/> (<c>Asterisk:SpoolDirectory</c> etc.), plus
/// <c>Asterisk:WebRtcEndpoint</c> to override the default <c>webrtc-rider</c> endpoint.
/// </summary>
public class AsteriskWebRtcGateway : AsteriskIvrGateway
{
    /// <summary>Adapter-selector provider name (must be matched BEFORE the base class in mappers).</summary>
    public new const string ProviderName = "webrtc";

    public AsteriskWebRtcGateway(
        ILogger<AsteriskWebRtcGateway> logger,
        string spoolDirectory,
        IReadOnlyDictionary<string, string>? endpointOverrides = null,
        string fromDisplayNumber = "+2348000000000",
        int maxRetries = 1,
        int retryTimeSeconds = 30,
        int waitTimeSeconds = 25,
        string? webRtcEndpoint = null)
        : base(
            logger,
            spoolDirectory,
            defaultEndpoint: webRtcEndpoint ?? "webrtc-rider",
            endpointOverrides,
            fromDisplayNumber,
            maxRetries,
            retryTimeSeconds,
            waitTimeSeconds)
    {
    }
}
