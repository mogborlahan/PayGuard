using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Domain;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Background service that periodically scans for unfunded transactions that have exceeded
/// their TimelineDays and auto-cancels them. Runs every hour.
/// Retries on optimistic concurrency exceptions to handle race conditions
/// when the same transaction is updated concurrently by other services.
/// Publishes a <c>transaction.cancelled</c> event for every successful auto-cancel so
/// dependent services (e.g. payment-link cancellation) stay in sync — auto-cancels bypass
/// the controller, so they would otherwise silently skip the link bookkeeping.
/// </summary>
public class TransactionAutoCancelService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TransactionAutoCancelService> _logger;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);
    private const int MaxRetries = 3;
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(500);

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
        // IEventBus is SCOPED (OutboxEventBus shares the scope's EscrowDbContext so events are
        // committed in the same transaction as the state change they describe). Resolving it
        // from the sweep's own scope — not the root provider, which is what DI scope validation
        // rejects for a singleton hosted service — publishes through the same transaction.
        var eventBus = scope.ServiceProvider.GetRequiredService<IEventBus>();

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
            var currentTxn = transaction;

            for (int attempt = 1; attempt <= MaxRetries; attempt++)
            {
                try
                {
                    var fromStatus = currentTxn.Status.ToString();
                    currentTxn.MarkCancelled("Auto-cancelled: payment not received within timeline");
                    await repository.UpdateAsync(currentTxn);
                    _logger.LogInformation(
                        "Auto-cancelled transaction {Reference} ({Id}) — TimelineDays {Days}",
                        currentTxn.Reference, currentTxn.Id, currentTxn.TimelineDays);

                    // Publish transaction.cancelled so cross-module bookkeeping (e.g. cancelling
                    // the linked payment link) runs for auto-cancels too. Best-effort: a publish
                    // failure must not fail the sweep — the lazy link guard still covers the link.
                    try
                    {
                        await eventBus.PublishAsync(new TransactionEventMessage(
                            currentTxn.Id,
                            currentTxn.Reference,
                            "cancelled",
                            fromStatus,
                            currentTxn.Status.ToString(),
                            currentTxn.Amount,
                            currentTxn.Currency,
                            ActorId: Guid.Empty,
                            Reason: "Auto-cancelled: payment not received within timeline",
                            OccurredAt: DateTime.UtcNow), cancellationToken);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex,
                            "Failed to publish cancelled event for auto-cancelled transaction {Reference} ({Id})",
                            currentTxn.Reference, currentTxn.Id);
                    }

                    break; // Success — exit retry loop
                }
                catch (DbUpdateConcurrencyException) when (attempt < MaxRetries)
                {
                    _logger.LogWarning(
                        "Concurrency conflict cancelling transaction {Reference} ({Id}), retry {Attempt}/{MaxRetries}",
                        currentTxn.Reference, currentTxn.Id, attempt, MaxRetries);

                    // Wait briefly, then reload the transaction to get fresh state
                    await Task.Delay(RetryDelay, cancellationToken);
                    currentTxn = await repository.GetByIdAsync(currentTxn.Id);
                    if (currentTxn is null)
                    {
                        _logger.LogWarning(
                            "Transaction {Reference} ({Id}) no longer exists during retry",
                            transaction.Reference, transaction.Id);
                        break;
                    }
                }
                catch (DbUpdateConcurrencyException ex) when (attempt >= MaxRetries)
                {
                    _logger.LogError(ex,
                        "Failed to auto-cancel transaction {Reference} ({Id}) after {MaxRetries} retries due to concurrency conflicts",
                        currentTxn.Reference, currentTxn.Id, MaxRetries);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex,
                        "Failed to auto-cancel transaction {Reference} ({Id})",
                        currentTxn.Reference, currentTxn.Id);
                    break; // Non-concurrency error — no point retrying
                }
            }
        }
    }
}
