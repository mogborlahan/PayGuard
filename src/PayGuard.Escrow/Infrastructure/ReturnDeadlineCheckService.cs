using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Background service that periodically scans for return records past their return deadline
/// where the buyer hasn't submitted dispatch. Marks as overdue and applies the configured
/// consequence (auto-reverse resolution or auto-escalate to admin review).
/// Hourly check frequency.
/// </summary>
public class ReturnDeadlineCheckService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ReturnDeadlineCheckService> _logger;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);

    /// <summary>
    /// Policy flag: if true, overdue returns auto-reverse the dispute resolution
    /// (release funds to seller). If false, they auto-escalate to admin review.
    /// Configurable without redeploying logic.
    /// </summary>
    private static readonly bool AutoReverseOnReturnOverdue = false;

    public ReturnDeadlineCheckService(
        IServiceScopeFactory scopeFactory,
        ILogger<ReturnDeadlineCheckService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Return deadline check service started (AutoReverseOnOverdue: {AutoReverse})",
            AutoReverseOnReturnOverdue);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await CheckOverdueReturnsAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error occurred while checking overdue returns");
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Return deadline check service stopping");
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

    private async Task CheckOverdueReturnsAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<EscrowRepository>();

        var now = DateTime.UtcNow;
        var overdueReturns = await repository.GetOverdueReturnsAsync(now);
        var flagged = 0;

        foreach (var record in overdueReturns)
        {
            try
            {
                record.MarkOverdue();

                if (AutoReverseOnReturnOverdue)
                {
                    // Auto-reverse: release funds to seller
                    var transaction = await repository.GetByIdAsync(record.TransactionId);
                    if (transaction is not null && transaction.Status == TransactionStatus.Disputed)
                    {
                        transaction.MarkReleased($"AUTO-RVR-{transaction.Reference}");
                        await repository.UpdateAsync(transaction);
                        _logger.LogInformation(
                            "Overdue return auto-reversed for transaction {TxnId} — funds released to seller",
                            record.TransactionId);
                    }
                }
                else
                {
                    // Auto-escalate to admin review
                    record.Escalate();
                    _logger.LogWarning(
                        "Overdue return escalated for transaction {TxnId} — admin review required",
                        record.TransactionId);
                }

                await repository.UpdateReturnRecordAsync(record);
                flagged++;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to process overdue return for transaction {TxnId}", record.TransactionId);
            }
        }

        if (flagged > 0)
        {
            _logger.LogInformation("Processed {Count} overdue returns", flagged);
        }
    }
}
