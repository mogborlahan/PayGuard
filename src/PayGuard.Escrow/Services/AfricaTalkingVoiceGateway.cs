using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Domain;

namespace PayGuard.Escrow.Services;

/// <summary>
/// Africa's Talking Voice implementation of <see cref="IIvrGateway"/>.
/// Uses Africa's Talking Voice API to place outbound calls with DTMF capture.
/// 
/// API docs: https://developers.africastalking.com/docs/voice/overview
/// Configuration: AfricaTalking:ApiKey, AfricaTalking:Username, AfricaTalking:VoicePhoneNumber
/// </summary>
public class AfricaTalkingVoiceGateway : IIvrGateway
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<AfricaTalkingVoiceGateway> _logger;
    private readonly string _username;
    private readonly string _voicePhoneNumber;
    private readonly bool _useMockMode;

    public AfricaTalkingVoiceGateway(
        HttpClient httpClient,
        ILogger<AfricaTalkingVoiceGateway> logger,
        string username,
        string apiKey,
        string voicePhoneNumber)
    {
        _httpClient = httpClient;
        _logger = logger;
        _username = username;
        _voicePhoneNumber = voicePhoneNumber;
        _useMockMode = string.IsNullOrEmpty(apiKey) || apiKey.Contains("test", StringComparison.OrdinalIgnoreCase);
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
            _logger.LogInformation("[AT MOCK] Voice call to {Phone}: timeout={Timeout}s, callback={Callback}, announced={Pin}",
                toPhoneNumber, dtmfTimeoutSeconds, callbackUrl, announcedPin ?? "<none>");
            return new IvrOutboundCallResult($"AT-MOCK-{Guid.NewGuid():N}", true);
        }

        try
        {
            var payload = new Dictionary<string, string>
            {
                ["username"] = _username,
                ["to"] = toPhoneNumber,
                ["from"] = _voicePhoneNumber,
                ["callerId"] = fromDisplayNumber,
                ["clientRequestId"] = Guid.NewGuid().ToString("N"),
                ["callBackUrl"] = callbackUrl
            };

            var response = await _httpClient.PostAsJsonAsync("/version1/voice/call", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<AtVoiceResponse>(json, JsonOptions);

            if (result?.Status != "Success" || result.Entries is null || result.Entries.Count == 0)
                return new IvrOutboundCallResult(string.Empty, false, $"AT Voice returned: {result?.ErrorMessage ?? "Unknown"}");

            var entry = result.Entries[0];
            return new IvrOutboundCallResult(
                entry.PhoneNumber ?? entry.SessionId ?? string.Empty,
                entry.IsActive == 1,
                entry.IsActive != 1 ? "Call not answered or rejected" : null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Africa's Talking voice call failed to {Phone}", toPhoneNumber);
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

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private record AtVoiceResponse(
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("errorMessage")] string? ErrorMessage,
        [property: JsonPropertyName("entries")] List<AtVoiceEntry>? Entries);

    private record AtVoiceEntry(
        [property: JsonPropertyName("phoneNumber")] string? PhoneNumber,
        [property: JsonPropertyName("sessionId")] string? SessionId,
        [property: JsonPropertyName("isActive")] int IsActive);
}
