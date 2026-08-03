using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Domain;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Background service that periodically scans for delivered transactions that have exceeded
/// the auto-release period and releases funds to the seller. Runs every hour.
/// Also initiates real Paystack Transfer payouts via ISettlementService (§4).
/// </summary>
public class TransactionAutoReleaseService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<TransactionAutoReleaseService> _logger;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);
    private static readonly int AutoReleaseDays = 14; // Release 14 days after delivery if no dispute

    public TransactionAutoReleaseService(
        IServiceScopeFactory scopeFactory,
        ILogger<TransactionAutoReleaseService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Transaction auto-release service started");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessDeliveredTransactionsAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error occurred while processing delivered transactions");
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Transaction auto-release service stopping");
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

    private async Task ProcessDeliveredTransactionsAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<EscrowRepository>();
        var settlementService = scope.ServiceProvider.GetRequiredService<ISettlementService>();

        // Fetch all Delivered transactions; filter in-memory by DeliveredAt + auto-release period.
        // Disputed transactions have status Disputed, so they are automatically excluded.
        var deliveredAll = await repository.GetByStatusAsync(TransactionStatus.Delivered);
        var now = DateTime.UtcNow;

        var readyToRelease = deliveredAll
            .Where(t => t.DeliveredAt.HasValue && t.DeliveredAt.Value.AddDays(AutoReleaseDays) <= now)
            .ToList();

        if (readyToRelease.Count == 0)
            return;

        _logger.LogInformation("Auto-releasing {Count} delivered transactions", readyToRelease.Count);

        foreach (var transaction in readyToRelease)
        {
            try
            {
                var settlementRef = $"AUTO-RLS-{transaction.Reference}";
                transaction.MarkReleased(settlementRef);
                await repository.UpdateAsync(transaction);

                // Initiate real payout via settlement service (§4) — applies the
                // config-driven seller fee so payout matches the quoted SellerPayout.
                var amountKobo = (long)(transaction.Amount * 100);
                var settlementResult = await settlementService.InitiateSellerPayoutAsync(
                    transaction.SellerId, transaction.Id, amountKobo, transaction.Currency, transaction.Reference);

                if (settlementResult.IsSuccess)
                {
                    transaction.MarkPayoutInitiated(settlementResult.Value!.TransferReference);
                    await repository.UpdateAsync(transaction);

                    // Record the append-only ledger trail: net release to seller + platform fee.
                    // FeeKobo is the total platform fee (buyer fee + seller fee for payment-link
                    // transactions); the delivery fee is exempt and flows to the seller in the net.
                    // Clamp mirrors SettlementService so a pathological fee rate can never turn
                    // the Release entry into a credit.
                    var totalFeeKobo = settlementResult.Value!.FeeKobo ?? 0;
                    var netKobo = Math.Max(amountKobo - totalFeeKobo, 0);

                    await repository.AddLedgerEntryWithBalanceAsync(
                        transaction.Id, LedgerEntryType.Release, -netKobo,
                        transaction.SellerId, settlementResult.Value!.TransferReference,
                        "Funds auto-released to seller");

                    if (totalFeeKobo > 0)
                    {
                        await repository.AddLedgerEntryWithBalanceAsync(
                            transaction.Id, LedgerEntryType.Fee, -totalFeeKobo,
                            transaction.SellerId, settlementResult.Value!.TransferReference,
                            settlementResult.Value!.BuyerFeeBps is > 0
                                ? $"Platform fee (buyer {settlementResult.Value.BuyerFeeBps} bps + seller {settlementResult.Value.SellerFeeBps} bps)"
                                : $"Platform fee ({settlementResult.Value.SellerFeeBps} bps)");
                    }
                }
                else
                {
                    _logger.LogWarning(
                        "Auto-release settlement failed for {TxnRef}: {Reason}",
                        transaction.Reference, settlementResult.Error);
                }

                // Notify seller of auto-release
                try
                {
                    var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
                    await notifications.SendAsync(new SendNotificationCommand(
                        transaction.SellerId, "transaction.auto_released", "in-app",
                        transaction.SellerId.ToString(),
                        "Funds Auto-Released",
                        $"Funds for transaction {transaction.Reference} have been released to your bank account."));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex,
                        "Failed to send notification for auto-released transaction {Reference}",
                        transaction.Reference);
                }

                _logger.LogInformation(
                    "Auto-released transaction {Reference} ({Id}) — settlement {Settlement}, DeliveredAt {DeliveredAt:O}",
                    transaction.Reference, transaction.Id, settlementRef, transaction.DeliveredAt);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to auto-release transaction {Reference} ({Id})",
                    transaction.Reference, transaction.Id);
            }
        }
    }
}
