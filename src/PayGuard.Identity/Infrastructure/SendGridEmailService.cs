using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Identity.Infrastructure;

/// <summary>
/// SendGrid email implementation of <see cref="IEmailService"/>.
/// Falls back to logging when API key is not configured.
/// Configuration: EmailProvider:SendGridApiKey, EmailProvider:FromAddress, EmailProvider:FromName
/// SendGrid API: https://api.sendgrid.com/v3/mail/send
/// </summary>
public class SendGridEmailService : IEmailService
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<SendGridEmailService> _logger;
    private readonly string? _apiKey;
    private readonly string? _fromAddress;
    private readonly string? _fromName;

    public SendGridEmailService(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<SendGridEmailService> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _logger = logger;

        _apiKey = configuration["EmailProvider:SendGridApiKey"];
        _fromAddress = configuration["EmailProvider:FromAddress"] ?? "noreply@payguard.com";
        _fromName = configuration["EmailProvider:FromName"] ?? "PayGuard";
    }

    public async Task SendEmailAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_apiKey))
        {
            _logger.LogInformation(
                "[SENDGRID STUB] To: {To} | Subject: {Subject} | Body: {Body}",
                to, subject, Truncate(htmlBody, 500));
            return;
        }

        await SendViaSendGridAsync(to, subject, htmlBody, cancellationToken);
    }

    public async Task SendTemplatedEmailAsync(string to, string templateName, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_apiKey))
        {
            var paramSummary = string.Join(", ", parameters.Select(kv => $"{kv.Key}={kv.Value}"));
            _logger.LogInformation(
                "[SENDGRID STUB] To: {To} | Template: {Template} | Params: {Params}",
                to, templateName, paramSummary);
            return;
        }

        var message = $"Template: {templateName}<br/>" +
                      string.Join("<br/>", parameters.Select(kv => $"{kv.Key}: {kv.Value}"));
        await SendViaSendGridAsync(to, $"[PayGuard] {templateName.Replace("-", " ")}", message, cancellationToken);
    }

    private async Task SendViaSendGridAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken)
    {
        try
        {
            var payload = new
            {
                personalizations = new[]
                {
                    new { to = new[] { new { email = to } }, subject }
                },
                from = new { email = _fromAddress, name = _fromName },
                content = new[]
                {
                    new { type = "text/html", value = htmlBody }
                }
            };

            var json = JsonSerializer.Serialize(payload);
            var request = new HttpRequestMessage(HttpMethod.Post, "https://api.sendgrid.com/v3/mail/send")
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
                Headers = { { "Authorization", $"Bearer {_apiKey}" } }
            };

            var response = await _httpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogWarning(
                    "SendGrid API returned {StatusCode} for email to {To}: {Error}",
                    response.StatusCode, to, errorBody);
            }
            else
            {
                _logger.LogInformation("SendGrid email sent successfully to {To} | Subject: {Subject}", to, subject);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send email via SendGrid to {To}", to);
        }
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength] + "...";
}
