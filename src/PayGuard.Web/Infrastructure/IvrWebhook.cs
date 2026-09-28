using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PayGuard.Escrow.Domain;

namespace PayGuard.Web.Infrastructure;

/// <summary>
/// Normalized telephony-provider callback, extracted from whichever shape the provider posts.
/// Twilio posts <c>application/x-www-form-urlencoded</c> (Gather <c>action</c> + StatusCallback),
/// Africa's Talking posts form-encoded voice events, and a custom integration may post JSON.
/// </summary>
/// <param name="CallSid">Provider call identifier — the join key back to the delivery record.</param>
/// <param name="RecordingUrl">Provider-hosted recording, when the call was recorded.</param>
/// <param name="DurationMs">Call duration in milliseconds, when reported.</param>
/// <param name="Digits">DTMF digits the caller entered, when this callback carries the Gather result.</param>
/// <param name="Result">
/// Outcome to stamp on the append-only call log. Null when the outcome is still unknown (e.g. the
/// digits leg, where <c>VerifyDtmfAsync</c> is the authority) so the existing result is preserved
/// rather than overwritten with a guess.
/// </param>
/// <param name="DisclosurePlayed">Whether the provider reports the disclosure as played.</param>
/// <param name="CallerNumber">
/// The originating caller's number, normalised to digits only. This is the ANI that
/// <c>Dispatch Architecture.txt</c> §5.3 binds to <c>rider_phone_number</c> on the delivery leg,
/// so it is deliberately null rather than guessed: a callback with no caller number cannot
/// satisfy the binding, and treating "absent" as "matches" would silently disable it.
/// </param>
public sealed record IvrWebhookPayload(
    string CallSid,
    string? RecordingUrl,
    int? DurationMs,
    string? Digits,
    IvrCallResult? Result,
    bool DisclosurePlayed,
    string? CallerNumber);

/// <summary>
/// Parses a telephony webhook body into <see cref="IvrWebhookPayload"/>. Pure and provider-shaped
/// rather than provider-bound: it reads a small set of well-known field names, so adding a
/// provider means adding an alias here, not a new code path.
/// </summary>
public static class IvrWebhookParser
{
    private static readonly string[] CallSidKeys =
        ["CallSid", "callSid", "sessionId", "SessionId", "callSessionId", "call_session_id"];

    private static readonly string[] RecordingKeys =
        ["RecordingUrl", "recordingUrl", "recording_url"];

    private static readonly string[] DurationSecondsKeys =
        ["CallDuration", "callDuration", "DurationInSeconds", "durationInSeconds", "duration"];

    private static readonly string[] DurationMsKeys =
        ["CallDurationMs", "callDurationMs", "DurationMs", "durationMs"];

    private static readonly string[] DigitsKeys =
        ["Digits", "digits", "dtmfDigits", "DtmfDigits", "dtmf"];

    private static readonly string[] StatusKeys =
        ["CallStatus", "callStatus", "status", "callSessionState"];

    private static readonly string[] DisclosureKeys =
        ["DisclosurePlayed", "disclosurePlayed"];

    /// <summary>
    /// Provider field names carrying the originating caller's number.
    /// </summary>
    /// <remarks>
    /// Twilio posts <c>From</c> on every callback (for an inbound call that is the rider, which is
    /// the only case where it matters); Africa's Talking uses <c>callerNumber</c>; an Asterisk ARI
    /// bridge that proxies the channel would post <c>CallerID</c> or the SIP <c>Caller</c> header.
    /// </remarks>
    private static readonly string[] CallerNumberKeys =
        ["From", "from", "CallerNumber", "callerNumber", "CallerID", "callerId", "Caller",
         "caller", "CallerAddress", "caller_address", "ani", "ANI"];

    /// <summary>
    /// Parses the raw callback body. Form-encoded bodies are the provider norm; JSON is accepted
    /// so a custom integration is not forced through a proxy that rewrites form fields.
    /// </summary>
    /// <returns>Null when the body carries no call identifier — the caller acknowledges and drops it.</returns>
    public static IvrWebhookPayload? Parse(string rawBody, string? contentType)
    {
        if (string.IsNullOrWhiteSpace(rawBody))
            return null;

        var fields = IsJson(contentType, rawBody)
            ? ParseJson(rawBody)
            : ParseFormEncoded(rawBody);

        if (fields.Count == 0)
            return null;

        var callSid = FirstNonEmpty(fields, CallSidKeys);
        if (string.IsNullOrEmpty(callSid))
            return null;

        var digits = FirstNonEmpty(fields, DigitsKeys);
        var durationMs = ParseDurationMs(fields);
        var status = FirstNonEmpty(fields, StatusKeys);
        var disclosurePlayed = ParseBool(FirstNonEmpty(fields, DisclosureKeys));

        return new IvrWebhookPayload(
            CallSid: callSid,
            RecordingUrl: FirstNonEmpty(fields, RecordingKeys),
            DurationMs: durationMs,
            Digits: string.IsNullOrWhiteSpace(digits) ? null : digits.Trim(),
            // When digits are present the DTMF verifier decides Match/Mismatch — passing a result
            // here would race it and could overwrite a match with "Dropped".
            Result: string.IsNullOrWhiteSpace(digits) ? MapResult(status, durationMs) : null,
            DisclosurePlayed: disclosurePlayed,
            // The caller's own number, not the number we dialled. Meaningless on the dispatch
            // (outbound) leg and load-bearing on the delivery (inbound) leg — see
            // HandleInboundRiderCallAsync, which resolves it against rider_phone_number.
            CallerNumber: NormalizeCallerNumber(FirstNonEmpty(fields, CallerNumberKeys)));
    }

    /// <summary>
    /// Maps a provider status/call-state string onto the call-log outcome. Returns null for a
    /// status this code does not recognise (queued/in-progress/non-terminal), which leaves the
    /// existing log entry untouched instead of inventing an outcome for a call still running.
    /// </summary>
    private static IvrCallResult? MapResult(string? status, int? durationMs)
    {
        if (string.IsNullOrWhiteSpace(status))
            return null;

        var normalized = status.Trim().ToLowerInvariant();

        return normalized switch
        {
            "no-answer" or "noanswer" or "no_answer" or "unanswered" or "failed" or "busy"
                or "rejected" or "notanswered" => IvrCallResult.NoAnswer,
            "timeout" or "timedout" or "no_input" => IvrCallResult.Timeout,
            "in-progress" or "inprogress" or "ringing" or "initiated" or "queued" or "answered"
                or "early" or "success" or "active" => null,
            // Terminal, but nothing was verified on the call (status-only callback). A call that
            // ended within a second was never answered, so it is NoAnswer rather than Dropped.
            "completed" or "complete" or "ended" or "hangup" or "dropped" or "disconnected" =>
                durationMs is not null and <= 1000 ? IvrCallResult.NoAnswer : IvrCallResult.Dropped,
            _ => null
        };
    }

    private static int? ParseDurationMs(IReadOnlyDictionary<string, string> fields)
    {
        var ms = FirstNonEmpty(fields, DurationMsKeys);
        if (!string.IsNullOrEmpty(ms) && int.TryParse(ms, out var msValue))
            return msValue;

        var seconds = FirstNonEmpty(fields, DurationSecondsKeys);
        if (!string.IsNullOrEmpty(seconds) && int.TryParse(seconds, out var secondsValue))
            return secondsValue * 1000;

        return null;
    }

    private static bool ParseBool(string? value) =>
        bool.TryParse(value, out var parsed) && parsed;

    private static bool IsJson(string? contentType, string rawBody)
    {
        if (contentType?.Contains("json", StringComparison.OrdinalIgnoreCase) == true)
            return true;

        var trimmed = rawBody.TrimStart();
        return trimmed.StartsWith('{');
    }

    private static Dictionary<string, string> ParseFormEncoded(string rawBody)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var pair in rawBody.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            if (separator <= 0)
                continue;

            var key = Uri.UnescapeDataString(pair[..separator].Replace('+', ' '));
            var value = Uri.UnescapeDataString(pair[(separator + 1)..].Replace('+', ' '));
            fields[key] = value;
        }

        return fields;
    }

    private static Dictionary<string, string> ParseJson(string rawBody)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            using var document = JsonDocument.Parse(rawBody);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return fields;

            foreach (var property in document.RootElement.EnumerateObject())
            {
                var value = property.Value.ValueKind switch
                {
                    JsonValueKind.String => property.Value.GetString(),
                    JsonValueKind.Number => property.Value.ToString(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    _ => null
                };

                if (value is not null)
                    fields[property.Name] = value;
            }
        }
        catch (JsonException)
        {
            // A malformed body is reported by the caller as "no call identifier".
        }

        return fields;
    }

    /// <summary>
    /// Reduces a provider caller number to its digits so the ANI comparison is a pure digit match.
    /// </summary>
    /// <remarks>
    /// This is load-bearing for the §5.3 binding, and the reason is that the same number arrives in
    /// at least three shapes: <c>+2348012345678</c> from Twilio, <c>08012345678</c> as a seller
    /// typed it into the dispatch form, and <c>0801 234 5678</c> if a provider pretty-prints it.
    /// Comparing those as strings would reject legitimate riders on formatting alone, so a
    /// mismatch would be misread as tampering.
    /// <para>
    /// What it deliberately does <b>not</b> do is reconcile the national/international split: a
    /// <c>0801…</c> caller number and a <c>+234801…</c> stored number have different digit counts
    /// and are not made equal here. Conflating country codes is a routing decision with fraud
    /// consequences, and guessing it would be how a binding silently starts accepting the wrong
    /// SIM. The stored value and the dialled value must be in the same format; the seller-entered
    /// number is normalised at <c>SubmitDispatch</c> for exactly this reason.
    /// </para>
    /// Returns null when there is nothing to compare, so an absent number is never a match.
    /// </remarks>
    internal static string? NormalizeCallerNumber(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var digits = new string(raw.Where(char.IsDigit).ToArray());
        return digits.Length == 0 ? null : digits;
    }

    private static string? FirstNonEmpty(IReadOnlyDictionary<string, string> fields, string[] keys)
    {
        foreach (var key in keys)
        {
            if (fields.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
                return value;
        }

        return null;
    }
}

/// <summary>
/// Verifies telephony-provider webhook signatures.
///
/// Twilio signs the full request URL followed by the POST parameters sorted by name, HMAC-SHA1,
/// base64 — per https://www.twilio.com/docs/usage/webhooks/webhooks-security. Its scheme is
/// implemented here because the generic <c>IWebhookSignatureVerifier</c> (HMAC-SHA256 over the raw
/// body) cannot express it: Twilio signs a reconstructed URL+params string, not the body.
/// </summary>
public static class IvrWebhookSignature
{
    /// <summary>
    /// Header a provider (or an integration fronting a provider that cannot sign) uses to present
    /// an HMAC-SHA256 over the raw request body, keyed by <c>Ivr:WebhookSecret</c>.
    /// </summary>
    public const string GenericSignatureHeader = "X-Payguard-Signature";

    /// <summary>Twilio's native signature header.</summary>
    public const string TwilioSignatureHeader = "X-Twilio-Signature";

    /// <summary>
    /// Verifies Twilio's <c>X-Twilio-Signature</c>. <paramref name="requestUrl"/> must be the
    /// externally visible URL Twilio signed (scheme + host + path), which is why the callback URL
    /// handed to the provider is configurable.
    /// </summary>
    public static bool VerifyTwilio(
        string authToken,
        string requestUrl,
        IReadOnlyDictionary<string, string> parameters,
        string signature)
    {
        if (string.IsNullOrEmpty(authToken) || string.IsNullOrEmpty(signature) || parameters.Count == 0)
            return false;

        var builder = new StringBuilder(requestUrl);
        foreach (var (key, value) in parameters.OrderBy(p => p.Key, StringComparer.Ordinal))
            builder.Append(key).Append(value);

        var keyBytes = Encoding.UTF8.GetBytes(authToken);
        var payloadBytes = Encoding.UTF8.GetBytes(builder.ToString());
        var computed = Convert.ToBase64String(HMACSHA1.HashData(keyBytes, payloadBytes));

        return FixedTimeEquals(computed, signature.Trim());
    }

    /// <summary>Constant-time comparison so a signature cannot be recovered by timing.</summary>
    public static bool FixedTimeEquals(string expected, string provided)
    {
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var providedBytes = Encoding.UTF8.GetBytes(provided);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, providedBytes);
    }

    /// <summary>
    /// Parses a form-encoded body into the parameter set Twilio signs (its validation treats POST
    /// fields as the signed parameters).
    /// </summary>
    public static IReadOnlyDictionary<string, string> ParseFormParameters(string rawBody)
    {
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var pair in rawBody.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            if (separator <= 0)
                continue;

            parameters[pair[..separator]] = Uri.UnescapeDataString(pair[(separator + 1)..].Replace('+', ' '));
        }

        return parameters;
    }
}
