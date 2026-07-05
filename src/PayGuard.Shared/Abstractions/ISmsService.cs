namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Abstraction for sending transactional SMS messages (OTP, alerts).
/// Actual provider (Termii, Africa's Talking, Twilio, etc.) is configured at the composition root.
/// </summary>
public interface ISmsService
{
    /// <summary>
    /// Sends a transactional SMS message.
    /// </summary>
    /// <param name="phoneNumber">Recipient phone number in international format (e.g., +2348012345678).</param>
    /// <param name="message">SMS text content.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    Task SendSmsAsync(string phoneNumber, string message, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends an SMS using a named template with placeholder substitution.
    /// </summary>
    /// <param name="phoneNumber">Recipient phone number in international format.</param>
    /// <param name="templateName">Template identifier (e.g., "otp", "alert").</param>
    /// <param name="parameters">Key-value pairs for placeholder substitution.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    Task SendTemplatedSmsAsync(string phoneNumber, string templateName, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken = default);
}
