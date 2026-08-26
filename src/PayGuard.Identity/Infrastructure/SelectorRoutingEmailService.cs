using Microsoft.Extensions.DependencyInjection;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Identity.Infrastructure;

/// <summary>
/// <see cref="IEmailService"/> facade that routes every send through the email adapter
/// selector, so the active provider (mailgun / sendgrid / mock / mailpit) is picked from
/// the SystemConfiguration-backed adapter registry at runtime (configPrefix "email").
///
/// Registered as the default <see cref="IEmailService"/> by the Identity module; the
/// selector itself is registered at the composition root (Program.cs), so it is resolved
/// lazily here to avoid registration-order coupling.
/// </summary>
public class SelectorRoutingEmailService : IEmailService
{
    private readonly IServiceProvider _serviceProvider;

    public SelectorRoutingEmailService(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
    }

    private IAdapterSelector<IEmailService> Selector =>
        _serviceProvider.GetRequiredService<IAdapterSelector<IEmailService>>();

    public Task SendEmailAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken = default)
        => Selector.GetActiveAdapter().SendEmailAsync(to, subject, htmlBody, cancellationToken);

    public Task SendTemplatedEmailAsync(
        string to,
        string templateName,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken = default)
        => Selector.GetActiveAdapter().SendTemplatedEmailAsync(to, templateName, parameters, cancellationToken);
}
