using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Identity.Infrastructure;

/// <summary>
/// Sends transactional emails via the Mailgun API when configured, or logs to ILogger as fallback.
/// Configuration: EmailProvider__ApiKey, EmailProvider__Domain, EmailProvider__FromAddress, EmailProvider__FromName
/// </summary>
public class MailgunEmailService : IEmailService
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;
    private readonly ILogger<MailgunEmailService> _logger;
    private readonly string? _apiKey;
    private readonly string? _domain;
    private readonly string? _fromAddress;
    private readonly string? _fromName;

    public MailgunEmailService(
        HttpClient httpClient,
        IConfiguration configuration,
        ILogger<MailgunEmailService> logger)
    {
        _httpClient = httpClient;
        _configuration = configuration;
        _logger = logger;

        _apiKey = configuration["EmailProvider:ApiKey"];
        _domain = configuration["EmailProvider:Domain"];
        _fromAddress = configuration["EmailProvider:FromAddress"] ?? "noreply@payguard.com";
        _fromName = configuration["EmailProvider:FromName"] ?? "PayGuard";
    }

    public async Task SendEmailAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_apiKey) || string.IsNullOrEmpty(_domain))
        {
            _logger.LogInformation(
                "[MAILGUN STUB] To: {To} | Subject: {Subject} | Body: {Body}",
                to, subject, Truncate(htmlBody, 500));
            return;
        }

        await SendViaMailgunAsync(to, subject, htmlBody, cancellationToken);
    }

    public async Task SendTemplatedEmailAsync(string to, string templateName, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(_apiKey) || string.IsNullOrEmpty(_domain))
        {
            var paramSummary = string.Join(", ", parameters.Select(kv => $"{kv.Key}={kv.Value}"));
            _logger.LogInformation(
                "[MAILGUN STUB] To: {To} | Template: {Template} | Params: {Params}",
                to, templateName, paramSummary);
            return;
        }

        var message = $"Template: {templateName}, Params: {string.Join(", ", parameters.Select(kv => $"{kv.Key}={kv.Value}"))}";
        await SendViaMailgunAsync(to, $"[PayGuard] {templateName.Replace("-", " ").Replace("_", " ")}", message, cancellationToken);
    }

    private async Task SendViaMailgunAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken)
    {
        try
        {
            var credentials = Convert.ToBase64String(Encoding.ASCII.GetBytes($"api:{_apiKey}"));

            var request = new HttpRequestMessage(HttpMethod.Post, $"https://api.mailgun.net/v3/{_domain}/messages")
            {
                Headers = { Authorization = new AuthenticationHeaderValue("Basic", credentials) },
                Content = new FormUrlEncodedContent(new[]
                {
                    new KeyValuePair<string, string>("from", $"{_fromName} <{_fromAddress}>"),
                    new KeyValuePair<string, string>("to", to),
                    new KeyValuePair<string, string>("subject", subject),
                    new KeyValuePair<string, string>("html", htmlBody)
                })
            };

            var response = await _httpClient.SendAsync(request, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogWarning(
                    "Mailgun API returned {StatusCode} for email to {To}: {Error}",
                    response.StatusCode, to, errorBody);
            }
            else
            {
                _logger.LogInformation("Mailgun email sent successfully to {To} | Subject: {Subject}", to, subject);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send email via Mailgun to {To}", to);
        }
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength] + "...";
}
