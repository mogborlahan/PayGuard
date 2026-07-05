using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Identity.Infrastructure;

/// <summary>
/// Delivers OTP codes via automated phone call using the WiFicall.ng (Tizeti) API.
/// Falls back to logging when API key is not configured.
/// Configuration: WiFicallNg__ApiKey, WiFicallNg__ApiBaseUrl
/// API: POST https://api.tizeti.com/developers/v1/wificall/otp
/// </summary>
public class WiFicallNgService : IVoiceOtpService
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<WiFicallNgService> _logger;
    private readonly string? _apiKey;
    private readonly string _apiBaseUrl;
    private readonly int _retryMaxAttempts;

    public WiFicallNgService(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<WiFicallNgService> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _logger = logger;

        _apiKey = configuration["WiFicallNg:ApiKey"];
        _apiBaseUrl = configuration["WiFicallNg:ApiBaseUrl"] ?? "https://api.tizeti.com/developers/v1";
        _retryMaxAttempts = int.Parse(configuration["WiFicallNg:RetryMaxAttempts"] ?? "3");
    }

    public async Task SendVoiceOtpAsync(string phoneNumber, string otp, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_apiKey))
        {
            _logger.LogInformation(
                "[WIFICALLNG STUB] Voice OTP call to {Phone} | Code: {Otp}",
                phoneNumber, otp);
            return;
        }

        await CallWithRetryAsync(phoneNumber, otp, cancellationToken);
    }

    private async Task CallWithRetryAsync(string phoneNumber, string otp, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= _retryMaxAttempts; attempt++)
        {
            try
            {
                var payload = new
                {
                    phoneNumber,
                    code = otp
                };

                var request = new HttpRequestMessage(HttpMethod.Post, $"{_apiBaseUrl}/wificall/otp")
                {
                    Headers = { Authorization = new AuthenticationHeaderValue("Bearer", _apiKey) },
                    Content = JsonContent.Create(payload)
                };

                var response = await _httpClient.SendAsync(request, cancellationToken);

                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation(
                        "WiFicall.ng voice OTP delivered to {Phone} on attempt {Attempt}",
                        phoneNumber, attempt);
                    return;
                }

                var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogWarning(
                    "WiFicall.ng API returned {StatusCode} on attempt {Attempt}: {Error}",
                    response.StatusCode, attempt, errorBody);

                if (attempt < _retryMaxAttempts)
                {
                    var delay = TimeSpan.FromSeconds(5 * attempt); // Exponential backoff
                    await Task.Delay(delay, cancellationToken);
                }
            }
            catch (Exception ex) when (attempt < _retryMaxAttempts)
            {
                _logger.LogWarning(ex,
                    "WiFicall.ng call failed on attempt {Attempt} for {Phone}, retrying...",
                    attempt, phoneNumber);

                await Task.Delay(TimeSpan.FromSeconds(5 * attempt), cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "WiFicall.ng voice OTP delivery failed for {Phone} after {Attempts} attempts",
                    phoneNumber, attempt);
            }
        }
    }
}
