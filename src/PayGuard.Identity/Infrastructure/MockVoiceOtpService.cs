using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Identity.Infrastructure;

/// <summary>
/// Mock implementation of <see cref="IVoiceOtpService"/> for development and testing.
/// All calls are logged — no real API calls are made.
/// Toggle via configuration: voiceotp.adapter.mock_enabled = true
/// </summary>
public class MockVoiceOtpService : IVoiceOtpService
{
    private readonly ILogger<MockVoiceOtpService> _logger;

    public MockVoiceOtpService(ILogger<MockVoiceOtpService> logger)
    {
        _logger = logger;
    }

    public Task SendVoiceOtpAsync(string phoneNumber, string otp, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("[MOCK VOICE OTP] Call to {Phone} | Code: {Otp}", phoneNumber, otp);
        return Task.CompletedTask;
    }
}
