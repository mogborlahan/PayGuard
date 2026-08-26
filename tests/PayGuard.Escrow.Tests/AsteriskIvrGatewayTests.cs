using Microsoft.Extensions.Logging.Abstractions;
using PayGuard.Escrow.Services;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// Tests for <see cref="AsteriskIvrGateway"/> — the self-hosted, adapter-switchable
/// IVR provider. Covers the .call-file contract (exact content, atomic same-directory
/// rename, '\n'-only line endings), the announced-code validation, phone → SIP endpoint
/// mapping, and graceful failure when the shared spool is unavailable.
/// </summary>
public class AsteriskIvrGatewayTests
{
    private static string NewSpoolDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pg-asterisk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static AsteriskIvrGateway CreateGateway(
        string spoolDir,
        string defaultEndpoint = "rider-phone",
        IReadOnlyDictionary<string, string>? endpointOverrides = null,
        string fromDisplayNumber = "+2348000000000")
    {
        return new AsteriskIvrGateway(
            NullLogger<AsteriskIvrGateway>.Instance,
            spoolDir,
            defaultEndpoint,
            endpointOverrides,
            fromDisplayNumber);
    }

    private static string[] ReadCallFile(string spoolDir)
    {
        var callFile = Directory.GetFiles(spoolDir, "*.call").SingleOrDefault();
        Assert.NotNull(callFile);
        return File.ReadAllText(callFile!).Split('\n', StringSplitOptions.RemoveEmptyEntries);
    }

    [Fact]
    public async Task PlaceOutboundCallAsync_WritesExactGoldenCallFile()
    {
        var spool = NewSpoolDir();
        var gateway = CreateGateway(spool);

        // Temp files live in the spool's PARENT — snapshot what's already there so the
        // post-assertion only catches files the gateway itself left behind.
        var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(spool))!;
        var preExistingTemps = Directory.GetFiles(parent, "*.tmp").ToHashSet(StringComparer.Ordinal);

        var result = await gateway.PlaceOutboundCallAsync(
            "08012345678",
            "+2348000000000",
            dtmfTimeoutSeconds: 8,
            callbackUrl: "/api/delivery/ivr-webhook",
            announcedPin: "111111");

        Assert.True(result.CallAccepted, result.FailureReason);
        Assert.StartsWith("ASTERISK_", result.CallSid);

        // Golden content — byte-for-byte contract with asterisk-config/extensions.conf
        var lines = ReadCallFile(spool);
        Assert.Equal(new[]
        {
            "Channel: PJSIP/rider-phone",
            "MaxRetries: 1",
            "RetryTime: 30",
            "WaitTime: 25",
            "Context: outbound-voice-otp",
            "Extension: s",
            "Priority: 1",
            "CallerID: +2348000000000",
            $"Set: CALL_SID={result.CallSid}",
            "Set: ANNOUNCED_CODE=111111"
        }, lines);

        // LF-only line endings (CRLF breaks Asterisk's parser on Windows writers)
        var raw = File.ReadAllText(Directory.GetFiles(spool, "*.call").Single()!);
        Assert.DoesNotContain('\r', raw);
        Assert.EndsWith("\n", raw);

        // Atomic write: no leftover temp files in the spool, and none newly created in
        // the parent dir (where the temp actually lives before the rename)
        Assert.Empty(Directory.GetFiles(spool, "*.tmp"));
        var newTemps = Directory.GetFiles(parent, "*.tmp").Where(f => !preExistingTemps.Contains(f));
        Assert.Empty(newTemps);
    }

    [Fact]
    public async Task PlaceOutboundCallAsync_WithoutAnnouncedPin_OmitsSetLine()
    {
        var spool = NewSpoolDir();
        var gateway = CreateGateway(spool);

        // Admin "Test" call path passes no pin — a plain disclosure call is still queued.
        var result = await gateway.PlaceOutboundCallAsync(
            "08012345678", "+2348000000000", 8, "/api/delivery/ivr-webhook", announcedPin: null);

        Assert.True(result.CallAccepted, result.FailureReason);
        Assert.DoesNotContain("Set: ANNOUNCED_CODE", ReadCallFile(spool));
    }

    [Theory]
    [InlineData("12345")]   // too short
    [InlineData("1234567")] // too long
    [InlineData("abcdef")]  // non-numeric
    public async Task PlaceOutboundCallAsync_InvalidAnnouncedCode_ReturnsFailureWithoutWriting(string pin)
    {
        var spool = NewSpoolDir();
        var gateway = CreateGateway(spool);

        var result = await gateway.PlaceOutboundCallAsync(
            "08012345678", "+2348000000000", 8, "/api/delivery/ivr-webhook", announcedPin: pin);

        Assert.False(result.CallAccepted);
        Assert.Contains("6 digits", result.FailureReason);
        Assert.Empty(Directory.GetFiles(spool, "*.call"));
    }

    [Fact]
    public async Task PlaceOutboundCallAsync_MissingSpool_ReturnsGracefulFailure()
    {
        var gateway = CreateGateway(Path.Combine(Path.GetTempPath(), "pg-asterisk-missing-" + Guid.NewGuid().ToString("N")));

        var result = await gateway.PlaceOutboundCallAsync(
            "08012345678", "+2348000000000", 8, "/api/delivery/ivr-webhook", "111111");

        Assert.False(result.CallAccepted);
        Assert.Contains("spool", result.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PlaceOutboundCallAsync_EndpointOverrides_MapPhoneToSipEndpoint()
    {
        var spool = NewSpoolDir();
        var gateway = CreateGateway(
            spool,
            defaultEndpoint: "rider-phone",
            endpointOverrides: new Dictionary<string, string> { ["08099990000"] = "buyer-softphone" });

        await gateway.PlaceOutboundCallAsync("08099990000", "+2348000000000", 8, "/api/delivery/ivr-webhook", "222222");
        Assert.Contains("Channel: PJSIP/buyer-softphone", ReadCallFile(spool));

        // Unmapped phones fall back to the default endpoint
        Directory.Delete(spool, recursive: true);
        Directory.CreateDirectory(spool);
        await gateway.PlaceOutboundCallAsync("08011112222", "+2348000000000", 8, "/api/delivery/ivr-webhook", "333333");
        Assert.Contains("Channel: PJSIP/rider-phone", ReadCallFile(spool));
    }

    [Fact]
    public async Task PlaceOutboundCallAsync_ReturnsDistinctCallSids()
    {
        var spool = NewSpoolDir();
        var gateway = CreateGateway(spool);

        var first = await gateway.PlaceOutboundCallAsync("08012345678", "+2348000000000", 8, "/cb", "111111");
        var second = await gateway.PlaceOutboundCallAsync("08012345678", "+2348000000000", 8, "/cb", "222222");

        Assert.NotEqual(first.CallSid, second.CallSid);
        Assert.Equal(2, Directory.GetFiles(spool, "*.call").Length);
    }

    [Fact]
    public void VerifyDtmfAndResolveInboundCaller_MatchOtherGateways()
    {
        var spool = NewSpoolDir();
        var gateway = CreateGateway(spool);

        Assert.True(gateway.VerifyDtmf(" 111111 ", "111111"));
        Assert.False(gateway.VerifyDtmf("000000", "111111"));

        Assert.Equal("08012345678", gateway.ResolveInboundCaller("08012345678", ["08012345678", "08000000000"]));
        Assert.Null(gateway.ResolveInboundCaller("09999999999", ["08012345678"]));
    }
}
