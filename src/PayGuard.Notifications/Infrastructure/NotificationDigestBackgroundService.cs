using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace PayGuard.Notifications.Infrastructure;

/// <summary>
/// Background service that sends daily notification digests to users with
/// unread notifications. Runs on a configurable schedule (default: every 24 hours,
/// aligned to start at midnight UTC).
/// </summary>
public class NotificationDigestBackgroundService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<NotificationDigestBackgroundService> _logger;
    private static readonly TimeSpan RunInterval = TimeSpan.FromHours(24);

    public NotificationDigestBackgroundService(
        IServiceScopeFactory scopeFactory,
        ILogger<NotificationDigestBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Notification digest background service started");

        // Delay first run to align with midnight UTC (calculate time until next midnight)
        var now = DateTime.UtcNow;
        var nextMidnight = now.Date.AddDays(1);
        var initialDelay = nextMidnight - now;

        _logger.LogInformation("First digest scheduled in {Delay:hh\\:mm\\:ss}", initialDelay);
        await Task.Delay(initialDelay, stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await SendDigestsAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error occurred while sending daily digests");
            }

            await Task.Delay(RunInterval, stoppingToken);
        }
    }

    private async Task SendDigestsAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var digestService = scope.ServiceProvider.GetRequiredService<NotificationDigestService>();

        _logger.LogInformation("Starting daily digest dispatch");
        await digestService.SendDailyDigestsAsync();
        _logger.LogInformation("Daily digest dispatch completed");
    }
}
