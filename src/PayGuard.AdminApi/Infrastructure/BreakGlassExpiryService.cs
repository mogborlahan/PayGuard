using PayGuard.Admin.Infrastructure;

namespace PayGuard.AdminApi.Infrastructure;

/// <summary>
/// Background service that periodically expires stale break-glass sessions.
/// Runs every 60 seconds and proactively marks sessions past their expiry
/// as Expired, ensuring no stale break-glass access remains active.
/// </summary>
public class BreakGlassExpiryService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<BreakGlassExpiryService> _logger;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(60);

    public BreakGlassExpiryService(
        IServiceScopeFactory scopeFactory,
        ILogger<BreakGlassExpiryService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("BreakGlassExpiryService started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(CheckInterval, stoppingToken);
                await ExpireStaleSessionsAsync();
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "BreakGlassExpiryService encountered an error");
            }
        }

        _logger.LogInformation("BreakGlassExpiryService stopped");
    }

    private async Task ExpireStaleSessionsAsync()
    {
        using var scope = _scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<AdminRepository>();

        try
        {
            await repository.ExpireStaleBreakGlassSessionsAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to expire stale break-glass sessions");
        }
    }
}
