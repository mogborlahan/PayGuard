namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Abstraction for sending transactional emails (OTP, password reset, notifications).
/// Actual provider (SendGrid, Amazon SES, etc.) is configured at the composition root.
/// </summary>
public interface IEmailService
{
    /// <summary>
    /// Sends a transactional email.
    /// </summary>
    /// <param name="to">Recipient email address.</param>
    /// <param name="subject">Email subject line.</param>
    /// <param name="htmlBody">HTML body content.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    Task SendEmailAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends an email using a named template with placeholder substitution.
    /// </summary>
    /// <param name="to">Recipient email address.</param>
    /// <param name="templateName">Template identifier (e.g., "otp", "password-reset").</param>
    /// <param name="parameters">Key-value pairs for placeholder substitution.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    Task SendTemplatedEmailAsync(string to, string templateName, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken = default);
}
