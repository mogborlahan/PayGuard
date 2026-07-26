using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Identity.Infrastructure;

/// <summary>
/// Mock implementation of <see cref="IEmailService"/> for development and testing.
/// All emails are logged — no real API calls are made.
/// Toggle via configuration: email.adapter.mock_enabled = true
/// </summary>
public class MockEmailService : IEmailService
{
    private readonly ILogger<MockEmailService> _logger;

    public MockEmailService(ILogger<MockEmailService> logger)
    {
        _logger = logger;
    }

    public Task SendEmailAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("[MOCK EMAIL] To: {To} | Subject: {Subject} | Body: {Body}",
            to, subject, htmlBody.Length > 500 ? htmlBody[..500] + "..." : htmlBody);
        return Task.CompletedTask;
    }

    public Task SendTemplatedEmailAsync(string to, string templateName, IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken = default)
    {
        var paramSummary = string.Join(", ", parameters.Select(kv => $"{kv.Key}={kv.Value}"));
        _logger.LogInformation("[MOCK EMAIL] To: {To} | Template: {Template} | Params: {Params}",
            to, templateName, paramSummary);
        return Task.CompletedTask;
    }
}
