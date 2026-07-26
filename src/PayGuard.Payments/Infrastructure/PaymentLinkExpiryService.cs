using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace PayGuard.Payments.Infrastructure;

/// <summary>
/// Background service that periodically scans for active payment links that have
/// passed their expiry date and marks them as expired. Runs every 30 minutes.
/// </summary>
public class PaymentLinkExpiryService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PaymentLinkExpiryService> _logger;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(30);

    public PaymentLinkExpiryService(
        IServiceScopeFactory scopeFactory,
        ILogger<PaymentLinkExpiryService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Payment link expiry service started (check interval: {Interval})", CheckInterval);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessExpiredLinksAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error occurred while processing expired payment links");
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Payment link expiry service stopping");
                break;
            }

            try
            {
                await Task.Delay(CheckInterval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task ProcessExpiredLinksAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<PaymentLinkService>();

        await service.ProcessExpiredLinksAsync();
    }
}
