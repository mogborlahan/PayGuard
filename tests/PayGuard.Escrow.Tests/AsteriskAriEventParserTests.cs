using PayGuard.Escrow.Services;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// Tests for <see cref="AsteriskAriEventParser"/> — the minimal ARI event parser that lets the
/// IVR webhook monitor correlate hangups back to PayGuard call SIDs. Correlation uses the
/// StasisStart app argument (channel id → CALL_SID) paired with the later ChannelDestroyed —
/// deliberately NOT channelvars, which this Asterisk build does not emit.
/// </summary>
public class AsteriskAriEventParserTests
{
    private const string StasisStartJson =
        """
        {
          "type": "StasisStart",
          "timestamp": "2026-08-06T14:42:20.100+0000",
          "args": [ "ASTERISK_12345678" ],
          "channel": {
            "id": "abc-123",
            "name": "PJSIP/rider-phone-00000001",
            "creationtime": "2026-08-06T14:42:20.100+0000"
          }
        }
        """;

    private const string DestroyedJson =
        """
        {
          "type": "ChannelDestroyed",
          "timestamp": "2026-08-06T14:42:20.500+0000",
          "cause": 16,
          "cause_txt": "Normal Clearing",
          "channel": {
            "id": "abc-123",
            "name": "PJSIP/rider-phone-00000001",
            "creationtime": "2026-08-06T14:42:20.100+0000"
          }
        }
        """;

    // ── StasisStart (the correlation key: channel id → call SID) ──

    [Fact]
    public void TryParseStasisStart_ExtractsChannelId_AndFirstAppArg()
    {
        var start = AsteriskAriEventParser.TryParseStasisStart(StasisStartJson);

        Assert.NotNull(start);
        Assert.Equal("abc-123", start!.ChannelId);
        Assert.Equal("ASTERISK_12345678", start.CallSid);
    }

    [Fact]
    public void TryParseStasisStart_WithoutArgs_ReturnsNullCallSid()
    {
        var json = StasisStartJson.Replace("\"args\": [ \"ASTERISK_12345678\" ],", "\"args\": [],");

        var start = AsteriskAriEventParser.TryParseStasisStart(json);

        Assert.NotNull(start);
        Assert.Equal("abc-123", start!.ChannelId);
        Assert.Null(start.CallSid);
    }

    [Theory]
    [InlineData("\"type\": \"ChannelDestroyed\"")]
    [InlineData("\"type\": \"ChannelVarset\"")]
    [InlineData("\"type\": \"StasisEnd\"")]
    public void TryParseStasisStart_IgnoresOtherEvents(string typeLine)
    {
        var json = StasisStartJson.Replace("\"type\": \"StasisStart\"", typeLine);
        Assert.Null(AsteriskAriEventParser.TryParseStasisStart(json));
    }

    // ── ChannelDestroyed (channel id + duration) ──

    [Fact]
    public void TryParseChannelDestroyed_ExtractsChannelId_AndDuration()
    {
        var evt = AsteriskAriEventParser.TryParseChannelDestroyed(DestroyedJson);

        Assert.NotNull(evt);
        Assert.Equal("abc-123", evt!.ChannelId);
        Assert.Equal(400, AsteriskAriEventParser.ComputeDurationMs(evt));
    }

    [Fact]
    public void TryParseChannelDestroyed_WithoutChannelId_StillParses()
    {
        var json = DestroyedJson.Replace("\"id\": \"abc-123\",", "");
        var evt = AsteriskAriEventParser.TryParseChannelDestroyed(json);

        Assert.NotNull(evt);
        Assert.Null(evt!.ChannelId);
    }

    [Theory]
    [InlineData("\"type\": \"ChannelHangupRequest\"")]
    [InlineData("\"type\": \"StasisEnd\"")]
    [InlineData("\"type\": \"StasisStart\"")]
    [InlineData("\"type\": \"ChannelVarset\"")]
    public void TryParseChannelDestroyed_IgnoresOtherEvents(string typeLine)
    {
        var json = DestroyedJson.Replace("\"type\": \"ChannelDestroyed\"", typeLine);
        Assert.Null(AsteriskAriEventParser.TryParseChannelDestroyed(json));
    }

    [Fact]
    public void TryParse_MalformedJson_ReturnsNull()
    {
        Assert.Null(AsteriskAriEventParser.TryParseChannelDestroyed("{ not json"));
        Assert.Null(AsteriskAriEventParser.TryParseChannelDestroyed(""));
        Assert.Null(AsteriskAriEventParser.TryParseStasisStart("{ not json"));
        Assert.Null(AsteriskAriEventParser.TryParseStasisStart(""));
    }

    [Fact]
    public void ComputeDurationMs_NullWhenTimestampsMissing()
    {
        Assert.Null(AsteriskAriEventParser.ComputeDurationMs(
            new AriChannelDestroyed("ch", EventTimestamp: null, ChannelCreationTime: null)));
        Assert.Null(AsteriskAriEventParser.ComputeDurationMs(
            new AriChannelDestroyed("ch",
                EventTimestamp: DateTimeOffset.Parse("2026-08-06T14:42:20.500+0000"),
                ChannelCreationTime: null)));
    }

    [Fact]
    public void ComputeDurationMs_NullWhenNegative()
    {
        // Creation after destruction — defensive guard.
        var evt = new AriChannelDestroyed("ch",
            EventTimestamp: DateTimeOffset.Parse("2026-08-06T14:42:20.100+0000"),
            ChannelCreationTime: DateTimeOffset.Parse("2026-08-06T14:42:20.500+0000"));
        Assert.Null(AsteriskAriEventParser.ComputeDurationMs(evt));
    }
}
