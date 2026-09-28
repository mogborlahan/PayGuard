using System.Security.Cryptography;
using System.Text;
using PayGuard.Escrow.Domain;
using PayGuard.Web.Infrastructure;

namespace PayGuard.Web.Tests;

/// <summary>
/// The telephony webhook had never been served, so its parsing and signature rules had never been
/// exercised at all. These pin the two provider shapes (Twilio's Gather/StatusCallback POST and
/// Africa's Talking's voice event) and the fail-closed signature contract.
/// </summary>
public class IvrWebhookParsingTests
{
    // ── Provider field aliases ───────────────────────────────────────────────

    [Fact]
    public void Parse_TwilioGatherCallback_ReadsSidDigitsAndDuration()
    {
        var body = "CallSid=CA1234567890&Digits=123456&CallStatus=completed&CallDuration=12" +
                   "&From=%2B2348000000000&To=%2B2348012345678&RecordingUrl=https%3A%2F%2Fapi.twilio.com%2Frec";

        var payload = IvrWebhookParser.Parse(body, "application/x-www-form-urlencoded");

        Assert.NotNull(payload);
        Assert.Equal("CA1234567890", payload!.CallSid);
        Assert.Equal("123456", payload.Digits);
        Assert.Equal(12_000, payload.DurationMs);
        Assert.Equal("https://api.twilio.com/rec", payload.RecordingUrl);
        // With digits present the verifier decides Match/Mismatch — the parser must not guess.
        Assert.Null(payload.Result);
    }

    [Fact]
    public void Parse_AfricaTalkingVoiceEvent_ReadsSessionIdAndDurationSeconds()
    {
        var body = "sessionId=ATUid_abc&status=Success&durationInSeconds=5&dtmfDigits=111111" +
                   "&recordingUrl=https%3A%2F%2Fvoice.africastalking.com%2Frec.mp3&isActive=0";

        var payload = IvrWebhookParser.Parse(body, "application/x-www-form-urlencoded");

        Assert.NotNull(payload);
        Assert.Equal("ATUid_abc", payload!.CallSid);
        Assert.Equal("111111", payload.Digits);
        Assert.Equal(5_000, payload.DurationMs);
        Assert.Equal("https://voice.africastalking.com/rec.mp3", payload.RecordingUrl);
    }

    [Fact]
    public void Parse_JsonBody_IsAccepted()
    {
        var body = """{"callSid":"CA-json","callDurationMs":4200,"callStatus":"no-answer"}""";

        var payload = IvrWebhookParser.Parse(body, "application/json");

        Assert.NotNull(payload);
        Assert.Equal("CA-json", payload!.CallSid);
        Assert.Equal(4200, payload.DurationMs);
        Assert.Equal(IvrCallResult.NoAnswer, payload.Result);
    }

    // ── Outcome mapping ──────────────────────────────────────────────────────

    [Theory]
    [InlineData("no-answer", IvrCallResult.NoAnswer)]
    [InlineData("busy", IvrCallResult.NoAnswer)]
    [InlineData("failed", IvrCallResult.NoAnswer)]
    [InlineData("timeout", IvrCallResult.Timeout)]
    [InlineData("completed", IvrCallResult.Dropped)]
    public void Parse_TerminalStatus_MapsToCallLogOutcome(string status, IvrCallResult expected)
    {
        var body = $"CallSid=CA1&CallStatus={status}&CallDuration=30";

        var payload = IvrWebhookParser.Parse(body, null);

        Assert.NotNull(payload);
        Assert.Equal(expected, payload!.Result);
    }

    [Theory]
    [InlineData("in-progress")]
    [InlineData("ringing")]
    [InlineData("queued")]
    [InlineData("something-new")]
    public void Parse_NonTerminalOrUnknownStatus_LeavesResultUnset(string status)
    {
        // A still-running (or unrecognised) call must not have an outcome invented for it — the
        // existing call-log result is preserved instead.
        var body = $"CallSid=CA1&CallStatus={status}";

        var payload = IvrWebhookParser.Parse(body, null);

        Assert.NotNull(payload);
        Assert.Null(payload!.Result);
    }

    [Fact]
    public void Parse_CompletedCallTooShortToHaveBeenAnswered_IsNoAnswerNotDropped()
    {
        var payload = IvrWebhookParser.Parse("CallSid=CA1&CallStatus=completed&CallDuration=0", null);

        Assert.NotNull(payload);
        Assert.Equal(IvrCallResult.NoAnswer, payload!.Result);
    }

    // ── Bodies without an identity ───────────────────────────────────────────

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("CallStatus=completed&CallDuration=12")]
    [InlineData("not-a-form-body")]
    public void Parse_BodyWithoutCallIdentifier_ReturnsNull(string body)
    {
        Assert.Null(IvrWebhookParser.Parse(body, null));
    }

    // ── Caller number (the ANI the delivery leg binds on) ────────────────────

    [Theory]
    // Twilio / Africa's Talking / Asterisk ARI bridge / carrier-neutral ANI
    [InlineData("From")]
    [InlineData("CallerNumber")]
    [InlineData("CallerID")]
    [InlineData("ANI")]
    public void Parse_ReadsTheCallerNumberFromEachProviderFieldName(string key)
    {
        // The ANI is the whole possession proof on the inbound delivery leg, so a provider naming it
        // differently must not silently produce a null (which would read as "no match" and lock
        // every real rider out).
        var payload = IvrWebhookParser.Parse($"{key}=08012345678&CallSid=CA1", null);

        Assert.NotNull(payload);
        Assert.Equal("08012345678", payload!.CallerNumber);
    }

    [Theory]
    [InlineData("+2348012345678", "2348012345678")]
    [InlineData("0801 234 5678", "08012345678")]
    [InlineData("0801-234-5678", "08012345678")]
    [InlineData("(0801) 2345678", "08012345678")]
    public void Parse_NormalizesTheCallerNumberToDigitsOnly(string supplied, string expected)
    {
        // The same number arrives in several shapes. Compared as strings, a legitimate rider would
        // be rejected on formatting alone and the mismatch would read as tampering.
        var payload = IvrWebhookParser.Parse(
            $"CallSid=CA1&From={Uri.EscapeDataString(supplied)}", null);

        Assert.NotNull(payload);
        Assert.Equal(expected, payload!.CallerNumber);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("blocked")]
    [InlineData("anonymous")]
    public void Parse_CallerNumberWithNothingUsable_IsNullRatherThanEmpty(string supplied)
    {
        // Null, never empty string: "no number" must be distinguishable from "a number we failed to
        // match", and neither may be treated as a match.
        var payload = IvrWebhookParser.Parse(
            $"CallSid=CA1&From={Uri.EscapeDataString(supplied)}", null);

        Assert.NotNull(payload);
        Assert.Null(payload!.CallerNumber);
    }

    [Fact]
    public void Parse_JsonBodyCarriesTheCallerNumber()
    {
        var payload = IvrWebhookParser.Parse(
            """{"CallSid":"CA1","callerNumber":"08012345678","callStatus":"ringing"}""",
            "application/json");

        Assert.NotNull(payload);
        Assert.Equal("08012345678", payload!.CallerNumber);
    }

    [Fact]
    public void Parse_WithoutACallerNumberField_IsNull()
    {
        var payload = IvrWebhookParser.Parse("CallSid=CA1&CallStatus=completed&CallDuration=12", null);

        Assert.NotNull(payload);
        Assert.Null(payload!.CallerNumber);
    }

    // ── Twilio signature scheme ─────────────────────────────────────────────

    private const string TwilioToken = "twilio_auth_token_for_tests";
    private const string CallbackUrl = "https://api.payguard.app/api/delivery/ivr-webhook";

    private static string TwilioSign(string url, string body)
    {
        var parameters = IvrWebhookSignature.ParseFormParameters(body);
        var builder = new StringBuilder(url);
        foreach (var (key, value) in parameters.OrderBy(p => p.Key, StringComparer.Ordinal))
            builder.Append(key).Append(value);

        var hash = HMACSHA1.HashData(
            Encoding.UTF8.GetBytes(TwilioToken), Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToBase64String(hash);
    }

    [Fact]
    public void VerifyTwilio_ValidSignature_IsAccepted()
    {
        const string body = "CallSid=CA1&Digits=123456&CallStatus=completed";
        var signature = TwilioSign(CallbackUrl, body);

        Assert.True(IvrWebhookSignature.VerifyTwilio(
            TwilioToken, CallbackUrl, IvrWebhookSignature.ParseFormParameters(body), signature));
    }

    [Fact]
    public void VerifyTwilio_TamperedParameter_IsRejected()
    {
        const string body = "CallSid=CA1&Digits=123456&CallStatus=completed";
        var signature = TwilioSign(CallbackUrl, body);
        var tampered = IvrWebhookSignature.ParseFormParameters("CallSid=CA1&Digits=999999&CallStatus=completed");

        Assert.False(IvrWebhookSignature.VerifyTwilio(TwilioToken, CallbackUrl, tampered, signature));
    }

    [Fact]
    public void VerifyTwilio_DifferentUrl_IsRejected()
    {
        const string body = "CallSid=CA1&Digits=123456";
        var signature = TwilioSign(CallbackUrl, body);

        Assert.False(IvrWebhookSignature.VerifyTwilio(
            TwilioToken, "https://evil.example.com/api/delivery/ivr-webhook",
            IvrWebhookSignature.ParseFormParameters(body), signature));
    }

    [Fact]
    public void VerifyTwilio_NothingConfigured_IsRejected()
    {
        Assert.False(IvrWebhookSignature.VerifyTwilio(
            authToken: "", CallbackUrl,
            IvrWebhookSignature.ParseFormParameters("CallSid=CA1"), signature: "anything"));
    }
}
