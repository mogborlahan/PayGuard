using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Background service that periodically scans for unfunded transactions that have exceeded
/// their TimelineDays and auto-cancels them. Runs every hour.
/// </summary>
public class TransactionAutoCancelService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TransactionAutoCancelService> _logger;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);

    public TransactionAutoCancelService(
        IServiceScopeFactory scopeFactory,
        ILogger<TransactionAutoCancelService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Transaction auto-cancel service started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessExpiredTransactionsAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error occurred while processing expired transactions");
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Transaction auto-cancel service stopping");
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

    private async Task ProcessExpiredTransactionsAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<EscrowRepository>();

        // Fetch all AwaitingFunding transactions; filter in-memory by per-transaction TimelineDays.
        var awaitingFunding = await repository.GetByStatusAsync(TransactionStatus.AwaitingFunding);
        var now = DateTime.UtcNow;

        var expired = awaitingFunding
            .Where(t => t.CreatedAt.AddDays(t.TimelineDays) <= now)
            .ToList();

        if (expired.Count == 0)
            return;

        _logger.LogInformation("Auto-cancelling {Count} expired transactions", expired.Count);

        foreach (var transaction in expired)
        {
            try
            {
                transaction.MarkCancelled("Auto-cancelled: payment not received within timeline");
                await repository.UpdateAsync(transaction);
                _logger.LogInformation(
                    "Auto-cancelled transaction {Reference} ({Id}) — TimelineDays {Days}",
                    transaction.Reference, transaction.Id, transaction.TimelineDays);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to auto-cancel transaction {Reference} ({Id})",
                    transaction.Reference, transaction.Id);
            }
        }
    }
}
