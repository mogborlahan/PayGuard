using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Identity.Infrastructure;

/// <summary>
/// Sends SMS messages via the Termii API when configured, or logs to ILogger as fallback.
/// Configuration: SmsProvider__ApiKey, SmsProvider__SenderId
/// </summary>
public class TermiiSmsService : ISmsService
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<TermiiSmsService> _logger;
    private readonly string? _apiKey;
    private readonly string? _senderId;

    public TermiiSmsService(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<TermiiSmsService> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _logger = logger;

        _apiKey = configuration["SmsProvider:ApiKey"];
        _senderId = configuration["SmsProvider:SenderId"] ?? "PayGuard";
    }

    public async Task SendSmsAsync(string phoneNumber, string message, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_apiKey))
        {
            _logger.LogInformation(
                "[TERMII STUB] To: {Phone} | Message: {Message}",
                phoneNumber, Truncate(message, 200));
            return;
        }

        await SendViaTermiiAsync(phoneNumber, message, cancellationToken);
    }

    public async Task SendTemplatedSmsAsync(string phoneNumber, string templateName, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_apiKey))
        {
            var paramSummary = string.Join(", ", parameters.Select(kv => $"{kv.Key}={kv.Value}"));
            _logger.LogInformation(
                "[TERMII STUB] To: {Phone} | Template: {Template} | Params: {Params}",
                phoneNumber, templateName, paramSummary);
            return;
        }

        var message = $"Template: {templateName}: {string.Join(", ", parameters.Select(kv => $"{kv.Key}={kv.Value}"))}";
        await SendViaTermiiAsync(phoneNumber, message, cancellationToken);
    }

    private async Task SendViaTermiiAsync(string phoneNumber, string message, CancellationToken cancellationToken)
    {
        try
        {
            var payload = new
            {
                api_key = _apiKey,
                to = phoneNumber,
                from = _senderId,
                sms = message,
                type = "plain",
                channel = "generic"
            };

            var response = await _httpClient.PostAsJsonAsync(
                "https://api.termii.com/api/sms/send", payload, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogWarning(
                    "Termii API returned {StatusCode} for SMS to {Phone}: {Error}",
                    response.StatusCode, phoneNumber, errorBody);
            }
            else
            {
                _logger.LogInformation("Termii SMS sent successfully to {Phone}", phoneNumber);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send SMS via Termii to {Phone}", phoneNumber);
        }
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength] + "...";
}
