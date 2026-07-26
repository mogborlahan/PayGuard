using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Identity.Infrastructure;

/// <summary>
/// Twilio Voice OTP implementation of <see cref="IVoiceOtpService"/>.
/// Uses Twilio's Programmable Voice API to deliver OTP codes via phone call.
/// Falls back to logging when credentials are not configured.
/// Configuration: VoiceOtp:TwilioAccountSid, VoiceOtp:TwilioAuthToken, VoiceOtp:TwilioFromNumber
/// </summary>
public class TwilioVoiceOtpService : IVoiceOtpService
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<TwilioVoiceOtpService> _logger;
    private readonly string? _accountSid;
    private readonly string? _authToken;
    private readonly string? _fromNumber;

    public TwilioVoiceOtpService(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<TwilioVoiceOtpService> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _logger = logger;

        _accountSid = configuration["VoiceOtp:TwilioAccountSid"];
        _authToken = configuration["VoiceOtp:TwilioAuthToken"];
        _fromNumber = configuration["VoiceOtp:TwilioFromNumber"];
    }

    public async Task SendVoiceOtpAsync(string phoneNumber, string otp, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_accountSid) || string.IsNullOrEmpty(_authToken))
        {
            _logger.LogInformation(
                "[TWILIO VOICE OTP STUB] Call to {Phone} | Code: {Otp}",
                phoneNumber, otp);
            return;
        }

        await CallWithTwilioAsync(phoneNumber, otp, cancellationToken);
    }

    private async Task CallWithTwilioAsync(string phoneNumber, string otp, CancellationToken cancellationToken)
    {
        try
        {
            var authBytes = Encoding.UTF8.GetBytes($"{_accountSid}:{_authToken}");
            var authHeader = Convert.ToBase64String(authBytes);

            // Build TwiML that reads the OTP digits one by one for clarity
            var digits = string.Join(", ", otp.ToCharArray());
            var twimlBody = $@"<?xml version=""1.0"" encoding=""UTF-8""?>
<Response>
    <Say voice=""alice"" language=""en-US"">
        Your PayGuard verification code is: {digits}. 
        I repeat: {digits}.
        This code will expire in 5 minutes.
    </Say>
</Response>";

            var payload = new FormUrlEncodedContent(new[]
            {
                new KeyValuePair<string, string>("To", phoneNumber),
                new KeyValuePair<string, string>("From", _fromNumber ?? "+15005550006"),
                new KeyValuePair<string, string>("Twiml", twimlBody)
            });

            var request = new HttpRequestMessage(HttpMethod.Post,
                $"https://api.twilio.com/2010-04-01/Accounts/{_accountSid}/Calls.json")
            {
                Content = payload,
                Headers = { { "Authorization", $"Basic {authHeader}" } }
            };

            var response = await _httpClient.SendAsync(request, cancellationToken);
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "Twilio Voice OTP API returned {StatusCode} for {Phone}: {Error}",
                    response.StatusCode, phoneNumber, responseBody);
            }
            else
            {
                _logger.LogInformation("Twilio Voice OTP call initiated to {Phone}", phoneNumber);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send voice OTP via Twilio to {Phone}", phoneNumber);
        }
    }
}
