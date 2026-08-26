using Microsoft.Extensions.Logging.Abstractions;
using PayGuard.Escrow.Services;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// Tests for <see cref="AsteriskWebRtcGateway"/> — the WebRTC variant of the self-hosted
/// Asterisk IVR provider. Shares the atomic call-file mechanics of the base class but dials
/// the WSS/WebRTC endpoint by default so riders verify in-browser (no softphone install).
/// </summary>
public class AsteriskWebRtcGatewayTests
{
    private static string NewSpoolDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pg-webrtc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void ProviderName_IsWebrtc()
    {
        Assert.Equal("webrtc", AsteriskWebRtcGateway.ProviderName);
    }

    [Fact]
    public async Task PlaceOutboundCallAsync_DialsWebRtcEndpointByDefault()
    {
        var spool = NewSpoolDir();
        var gateway = new AsteriskWebRtcGateway(NullLogger<AsteriskWebRtcGateway>.Instance, spool);

        var result = await gateway.PlaceOutboundCallAsync(
            "08012345678", "+2348000000000", 8, "/api/delivery/ivr-webhook", "111111");

        Assert.True(result.CallAccepted, result.FailureReason);
        var content = File.ReadAllText(Directory.GetFiles(spool, "*.call").Single());
        Assert.Contains("Channel: PJSIP/webrtc-rider", content);
        // Inherits the ARI correlation + announce lines
        Assert.Contains($"Set: CALL_SID={result.CallSid}", content);
        Assert.Contains("Set: ANNOUNCED_CODE=111111", content);
    }

    [Fact]
    public async Task PlaceOutboundCallAsync_SupportsEndpointOverride()
    {
        var spool = NewSpoolDir();
        var gateway = new AsteriskWebRtcGateway(
            NullLogger<AsteriskWebRtcGateway>.Instance, spool, webRtcEndpoint: "partner-webrtc");

        await gateway.PlaceOutboundCallAsync("08099990000", "+2348000000000", 8, "/cb", "222222");

        Assert.Contains("Channel: PJSIP/partner-webrtc",
            File.ReadAllText(Directory.GetFiles(spool, "*.call").Single()));
    }
}
