namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Abstraction for delivering one-time passwords via phone call (voice OTP).
/// Actual provider (WiFicall.ng, Twilio Voice, etc.) is configured at the composition root.
/// </summary>
public interface IVoiceOtpService
{
    /// <summary>
    /// Initiates a phone call to deliver an OTP code to the specified phone number.
    /// </summary>
    /// <param name="phoneNumber">Recipient phone number in international format (e.g., +2348012345678).</param>
    /// <param name="otp">The OTP code to deliver via voice.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    Task SendVoiceOtpAsync(string phoneNumber, string otp, CancellationToken cancellationToken = default);
}
