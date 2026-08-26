using System.Net;
using System.Net.Mail;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Identity.Infrastructure;

/// <summary>
/// Sends emails through a local Mailpit SMTP server for development/testing.
/// Mailpit (axllent/mailpit) captures every message in a local store — nothing ever
/// leaves the machine — and exposes a web UI (default <c>http://localhost:8025</c>).
///
/// Configuration: <c>Mailpit__Host</c> (default empty → stub logging), <c>Mailpit__Port</c>
/// (default 1025), <c>Mailpit__FromAddress</c>, <c>Mailpit__FromName</c>.
///
/// Selected via the email adapter selector (configPrefix "email") under the provider
/// name "mailpit".
/// </summary>
public class MailpitEmailService : IEmailService
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<MailpitEmailService> _logger;
    private readonly string? _host;
    private readonly int _port;
    private readonly string _fromAddress;
    private readonly string _fromName;

    public MailpitEmailService(IConfiguration configuration, ILogger<MailpitEmailService> logger)
    {
        _configuration = configuration;
        _logger = logger;
        _host = string.IsNullOrWhiteSpace(configuration["Mailpit:Host"]) ? null : configuration["Mailpit:Host"];
        _port = int.TryParse(configuration["Mailpit:Port"], out var port) ? port : 1025;
        _fromAddress = configuration["Mailpit:FromAddress"] ?? "noreply@payguard.com";
        _fromName = configuration["Mailpit:FromName"] ?? "PayGuard";
    }

    public async Task SendEmailAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken = default)
    {
        if (_host is null)
        {
            _logger.LogInformation(
                "[MAILPIT STUB] To: {To} | Subject: {Subject} | Body: {Body}",
                to, subject, Truncate(htmlBody, 500));
            return;
        }

        await SendViaSmtpAsync(to, subject, htmlBody, cancellationToken);
    }

    public async Task SendTemplatedEmailAsync(
        string to,
        string templateName,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken = default)
    {
        if (_host is null)
        {
            var paramSummary = string.Join(", ", parameters.Select(kv => $"{kv.Key}={kv.Value}"));
            _logger.LogInformation(
                "[MAILPIT STUB] To: {To} | Template: {Template} | Params: {Params}",
                to, templateName, paramSummary);
            return;
        }

        var subject = $"[PayGuard] {templateName.Replace("-", " ").Replace("_", " ")}";
        var body = BuildTemplateBody(templateName, parameters);
        await SendViaSmtpAsync(to, subject, body, cancellationToken);
    }

    private async Task SendViaSmtpAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken)
    {
        try
        {
            using var client = new SmtpClient(_host, _port)
            {
                EnableSsl = false,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                Timeout = 15000,
            };

            var message = new MailMessage
            {
                From = new MailAddress(_fromAddress, _fromName),
                Subject = subject,
                Body = htmlBody,
                IsBodyHtml = true,
            };
            message.To.Add(to);

            await client.SendMailAsync(message, cancellationToken);
            _logger.LogInformation(
                "Mailpit email sent to {To} | Subject: {Subject} (UI: http://{Host}:8025)", to, subject, _host);
        }
        catch (Exception ex)
        {
            // SMTP delivery to a dev sink must never break the caller (e.g. an OTP send).
            _logger.LogError(ex, "Failed to send email via Mailpit to {To}", to);
        }
    }

    private static string BuildTemplateBody(string templateName, IReadOnlyDictionary<string, string> parameters)
    {
        var sb = new StringBuilder();
        sb.Append("<h3>PayGuard</h3>");
        sb.Append("<p>").Append(templateName.Replace("-", " ").Replace("_", " ")).Append("</p>");
        sb.Append("<dl>");
        foreach (var kv in parameters)
            sb.Append("<dt><strong>").Append(kv.Key).Append("</strong></dt><dd>").Append(kv.Value).Append("</dd>");
        sb.Append("</dl>");
        return sb.ToString();
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength] + "...";
}
