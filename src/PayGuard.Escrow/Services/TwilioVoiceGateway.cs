using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Domain;

namespace PayGuard.Escrow.Services;

/// <summary>
/// Twilio Voice implementation of <see cref="IIvrGateway"/>.
/// Uses Twilio's Programmable Voice API to place outbound calls with DTMF capture.
/// 
/// API docs: https://www.twilio.com/docs/voice/api
/// Configuration: Twilio:AccountSid, Twilio:AuthToken, Twilio:FromPhoneNumber
/// </summary>
public class TwilioVoiceGateway : IIvrGateway
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<TwilioVoiceGateway> _logger;
    private readonly string _accountSid;
    private readonly string _authToken;
    private readonly string _fromPhoneNumber;
    private readonly bool _useMockMode;

    public TwilioVoiceGateway(
        HttpClient httpClient,
        ILogger<TwilioVoiceGateway> logger,
        string accountSid,
        string authToken,
        string fromPhoneNumber)
    {
        _httpClient = httpClient;
        _logger = logger;
        _accountSid = accountSid;
        _authToken = authToken;
        _fromPhoneNumber = fromPhoneNumber;
        _useMockMode = string.IsNullOrEmpty(authToken) || authToken.Contains("test", StringComparison.OrdinalIgnoreCase);
    }

    public async Task<IvrOutboundCallResult> PlaceOutboundCallAsync(
        string toPhoneNumber,
        string fromDisplayNumber,
        int dtmfTimeoutSeconds,
        string callbackUrl,
        string? announcedPin = null)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[TWILIO MOCK] Voice call to {Phone}: timeout={Timeout}s, callback={Callback}, announced={Pin}",
                toPhoneNumber, dtmfTimeoutSeconds, callbackUrl, announcedPin ?? "<none>");
            return new IvrOutboundCallResult($"TWILIO-MOCK-{Guid.NewGuid():N}", true);
        }

        try
        {
            // Announce-only flow: when a code is supplied, read it back digit-by-digit so the
            // rider hears it and the seller/buyer enters it in the app. Digits are spaced so
            // Twilio's TTS reads each digit individually (never "one hundred eleven...").
            // Note: the pin rides in the TwiML request body, so it appears in Twilio API
            // request logs — inherent to announce-only (the code is audible anyway).
            var announcement = string.IsNullOrEmpty(announcedPin)
                ? string.Empty
                : $"Your verification code is: {string.Join(' ', announcedPin.ToCharArray())}. " +
                  $"I repeat, your code is: {string.Join(' ', announcedPin.ToCharArray())}. ";

            var twimlResponse = $@"<?xml version=""1.0"" encoding=""UTF-8""?>
<Response>
    <Gather input=""dtmf"" timeout=""{dtmfTimeoutSeconds}"" numDigits=""6"" 
            action=""{callbackUrl}"" method=""POST"">
        <Say voice=""alice"" language=""en-US"">
            This is PayGuard calling to verify your identity. 
            {announcement}Please enter your 6-digit code on the keypad now.
        </Say>
    </Gather>
    <Say>We did not receive any input. Goodbye.</Say>
</Response>";

            var authBytes = Encoding.UTF8.GetBytes($"{_accountSid}:{_authToken}");
            var authHeader = Convert.ToBase64String(authBytes);

            var payload = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("To", toPhoneNumber),
                new KeyValuePair<string, string>("From", _fromPhoneNumber),
                new KeyValuePair<string, string>("Twiml", twimlResponse),
                new KeyValuePair<string, string>("StatusCallback", callbackUrl),
                new KeyValuePair<string, string>("StatusCallbackEvent", "completed"),
                new KeyValuePair<string, string>("StatusCallbackMethod", "POST"),
                new KeyValuePair<string, string>("Timeout", dtmfTimeoutSeconds.ToString())
            });

            var request = new HttpRequestMessage(HttpMethod.Post,
                $"https://api.twilio.com/2010-04-01/Accounts/{_accountSid}/Calls.json")
            {
                Content = payload,
                Headers = { { "Authorization", $"Basic {authHeader}" } }
            };

            var response = await _httpClient.SendAsync(request);
            var responseBody = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                return new IvrOutboundCallResult(string.Empty, false, $"Twilio returned {response.StatusCode}: {responseBody}");

            var callSid = ExtractCallSid(responseBody);
            return new IvrOutboundCallResult(callSid ?? string.Empty, !string.IsNullOrEmpty(callSid));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Twilio voice call failed to {Phone}", toPhoneNumber);
            return new IvrOutboundCallResult(string.Empty, false, ex.Message);
        }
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

    private static string? ExtractCallSid(string xmlResponse)
    {
        // Twilio returns XML response — extract Sid element value
        var sidStart = xmlResponse.IndexOf("<Sid>", StringComparison.Ordinal);
        if (sidStart < 0) return null;
        sidStart += 5;
        var sidEnd = xmlResponse.IndexOf("</Sid>", sidStart, StringComparison.Ordinal);
        if (sidEnd < 0) return null;
        return xmlResponse[sidStart..sidEnd];
    }
}
