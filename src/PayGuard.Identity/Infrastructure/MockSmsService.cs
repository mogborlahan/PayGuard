using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Identity.Infrastructure;

/// <summary>
/// Mock implementation of <see cref="ISmsService"/> for development and testing.
/// All messages are logged — no real API calls are made.
/// Toggle via configuration: sms.adapter.mock_enabled = true
/// </summary>
public class MockSmsService : ISmsService
{
    private readonly ILogger<MockSmsService> _logger;

    public MockSmsService(ILogger<MockSmsService> logger)
    {
        _logger = logger;
    }

    public Task SendSmsAsync(string phoneNumber, string message, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("[MOCK SMS] To: {Phone} | Message: {Message}",
            phoneNumber, message.Length > 200 ? message[..200] + "..." : message);
        return Task.CompletedTask;
    }

    public Task SendTemplatedSmsAsync(string phoneNumber, string templateName, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken = default)
    {
        var paramSummary = string.Join(", ", parameters.Select(kv => $"{kv.Key}={kv.Value}"));
        _logger.LogInformation("[MOCK SMS] To: {Phone} | Template: {Template} | Params: {Params}",
            phoneNumber, templateName, paramSummary);
        return Task.CompletedTask;
    }
}
