using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Identity.Infrastructure;

/// <summary>
/// Twilio SMS implementation of <see cref="ISmsService"/>.
/// Falls back to logging when credentials are not configured.
/// Configuration: SmsProvider:TwilioAccountSid, SmsProvider:TwilioAuthToken, SmsProvider:TwilioFromNumber
/// </summary>
public class TwilioSmsService : ISmsService
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<TwilioSmsService> _logger;
    private readonly string? _accountSid;
    private readonly string? _authToken;
    private readonly string? _fromNumber;

    public TwilioSmsService(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<TwilioSmsService> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _logger = logger;

        _accountSid = configuration["SmsProvider:TwilioAccountSid"];
        _authToken = configuration["SmsProvider:TwilioAuthToken"];
        _fromNumber = configuration["SmsProvider:TwilioFromNumber"] ?? "PayGuard";
    }

    public async Task SendSmsAsync(string phoneNumber, string message, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_accountSid) || string.IsNullOrEmpty(_authToken))
        {
            _logger.LogInformation(
                "[TWILIO SMS STUB] To: {Phone} | Message: {Message}",
                phoneNumber, Truncate(message, 200));
            return;
        }

        await SendViaTwilioAsync(phoneNumber, message, cancellationToken);
    }

    public async Task SendTemplatedSmsAsync(string phoneNumber, string templateName, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_accountSid) || string.IsNullOrEmpty(_authToken))
        {
            var paramSummary = string.Join(", ", parameters.Select(kv => $"{kv.Key}={kv.Value}"));
            _logger.LogInformation(
                "[TWILIO SMS STUB] To: {Phone} | Template: {Template} | Params: {Params}",
                phoneNumber, templateName, paramSummary);
            return;
        }

        var message = $"Template: {templateName}: {string.Join(", ", parameters.Select(kv => $"{kv.Key}={kv.Value}"))}";
        await SendViaTwilioAsync(phoneNumber, message, cancellationToken);
    }

    private async Task SendViaTwilioAsync(string phoneNumber, string message, CancellationToken cancellationToken)
    {
        try
        {
            var authBytes = Encoding.UTF8.GetBytes($"{_accountSid}:{_authToken}");
            var authHeader = Convert.ToBase64String(authBytes);

            var payload = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("To", phoneNumber),
                new KeyValuePair<string, string>("From", _fromNumber!),
                new KeyValuePair<string, string>("Body", message)
            });

            var request = new HttpRequestMessage(HttpMethod.Post,
                $"https://api.twilio.com/2010-04-01/Accounts/{_accountSid}/Messages.json")
            {
                Content = payload,
                Headers = { { "Authorization", $"Basic {authHeader}" } }
            };

            var response = await _httpClient.SendAsync(request, cancellationToken);
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Twilio SMS API returned {StatusCode} for {Phone}: {Error}",
                    response.StatusCode, phoneNumber, responseBody);
            }
            else
            {
                _logger.LogInformation("Twilio SMS sent successfully to {Phone}", phoneNumber);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send SMS via Twilio to {Phone}", phoneNumber);
        }
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength] + "...";
}
