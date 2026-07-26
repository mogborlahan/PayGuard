using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Background service that periodically scans for deliveries past their grace window
/// (no buyer confirmation and no recent "still waiting" ping) and marks them as overdue.
/// Hourly check frequency.
/// </summary>
public class DeliveryOverdueCheckService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DeliveryOverdueCheckService> _logger;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);

    public DeliveryOverdueCheckService(
        IServiceScopeFactory scopeFactory,
        ILogger<DeliveryOverdueCheckService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Delivery overdue check service started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckOverdueDeliveriesAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error occurred while checking overdue deliveries");
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Delivery overdue check service stopping");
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

    private async Task CheckOverdueDeliveriesAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<EscrowRepository>();

        // Check all in-transit states — legacy DispatchSubmitted and IVR DispatchPinIssued, DispatchConfirmed, InTransit
        var inTransit = new List<DeliveryRecord>();
        var statuses = new[]
        {
            DeliveryStatus.DispatchSubmitted,
            DeliveryStatus.DispatchPinIssued,
            DeliveryStatus.DispatchConfirmed,
            DeliveryStatus.InTransit
        };
        foreach (var s in statuses)
        {
            var records = await repository.GetDeliveriesByStatusAsync(s);
            inTransit.AddRange(records);
        }
        var now = DateTime.UtcNow;
        var flagged = 0;

        foreach (var record in inTransit)
        {
            try
            {
                var gracePeriod = DeliveryService.GetGracePeriod(record.DispatchType);
                var elapsed = now - record.DispatchedAt;

                // Check if past grace period
                if (elapsed <= gracePeriod)
                    continue;

                // Check if recent "still waiting" ping extends the timer
                var lastPing = record.LastStillWaitingPing();
                if (lastPing.HasValue)
                {
                    var sinceLastPing = now - lastPing.Value;
                    var extension = DeliveryService.GetStillWaitingExtension();
                    if (sinceLastPing <= extension)
                        continue; // still within extended window
                }

                // Also check if a dispute is open on the transaction — skip if so
                var transaction = await repository.GetByIdAsync(record.TransactionId);
                if (transaction is not null && transaction.Status == TransactionStatus.Disputed)
                    continue; // dispute freezes delivery timers

                // Mark overdue
                record.MarkOverdue();
                await repository.UpdateDeliveryRecordAsync(record);
                flagged++;

                _logger.LogWarning(
                    "Delivery marked overdue for transaction {TxnId} — dispatched at {DispatchedAt:O}, elapsed {Elapsed}",
                    record.TransactionId, record.DispatchedAt, elapsed);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to check overdue status for delivery on transaction {TxnId}", record.TransactionId);
            }
        }

        if (flagged > 0)
        {
            _logger.LogInformation("Marked {Count} deliveries as overdue", flagged);
        }
    }
}
