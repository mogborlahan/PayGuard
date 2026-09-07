using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Dispute.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Enums;

namespace PayGuard.Dispute.Infrastructure;

/// <summary>
/// Background service that finalises disputes whose appeal window has expired (spec §12).
/// After a party resolves/dismisses a dispute, the losing party has a 7-day appeal window.
/// Once that window closes without an appeal, the resolution becomes terminal (Finalized).
///
/// Runs every hour. Disputes in Resolved/Dismissed status whose AppealDeadline has passed
/// are transitioned to Finalized — the same terminal state as an escalated-then-ruled dispute.
/// This makes the resolution read-only and triggers the bond-settlement lifecycle.
/// </summary>
public class AppealWindowExpiryService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<AppealWindowExpiryService> _logger;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);

    public AppealWindowExpiryService(
        IServiceScopeFactory scopeFactory,
        ILogger<AppealWindowExpiryService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Appeal window expiry service started (interval: {Hours}h)", CheckInterval.Hours);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await FinaliseExpiredAppealsAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error occurred while processing expired appeal windows");
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Appeal window expiry service stopping");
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

    private async Task FinaliseExpiredAppealsAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<DisputeRepository>();
        var notificationService = scope.ServiceProvider.GetRequiredService<NotificationService>();

        var now = DateTime.UtcNow;            var expired = await repository.GetAppealExpiredAsync(now);
            if (expired.Count == 0)
                return;

            var finalisedCount = 0;

            // The bond placed on the disputant at dispute-open (spec §9.1) is settled once the
            // ruling is final: slashed when the executed ruling was frivolous, released otherwise.
            // Resolved via the escrow module's service (resolved from this scope — the Dispute
            // module only triggers it; the outbox executor performs the actual money movement).
            var bondSettlement = scope.ServiceProvider.GetService<BondSettlementService>();

            foreach (var dispute in expired)
            {
                try
                {
                    var previousStatus = dispute.Status;
                    dispute.Finalise(
                        $"Auto-finalised: appeal window expired (was {previousStatus}, deadline {dispute.AppealDeadline:O})");

                    await repository.UpdateAsync(dispute);

                    try
                    {
                        await notificationService.SendAsync(new SendNotificationCommand(
                            dispute.OpenedBy, "dispute.finalised", "in-app",
                            dispute.OpenedBy.ToString(),
                            "Dispute Finalised",
                            $"Your dispute has been finalised — the appeal window has closed."));
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to send finalisation notification for dispute {DisputeId}", dispute.Id);
                    }

                    if (bondSettlement is not null)
                    {
                        try
                        {
                            // Prefer the executed ruling's bps; dismissals / no-bps rulings release the bond.
                            if (dispute.ResolutionBuyerBps.HasValue && dispute.ResolutionSellerBps.HasValue)
                            {
                                await bondSettlement.EnqueueBondSettlementAsync(
                                    dispute.Id, dispute.TransactionId, dispute.OpenedBy,
                                    dispute.ResolutionBuyerBps.Value, dispute.ResolutionSellerBps.Value);
                            }
                            else
                            {
                                await bondSettlement.EnqueueBondSettlementAsync(
                                    dispute.Id, dispute.TransactionId, dispute.OpenedBy, 0, 0, releaseBond: true);
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex,
                                "Failed to enqueue bond settlement for finalised dispute {DisputeId}",
                                dispute.Id);
                        }
                    }

                    finalisedCount++;
                    _logger.LogInformation(
                        "Auto-finalised dispute {DisputeId} (appeal window expired, previous status {Status})",
                        dispute.Id, previousStatus);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex,
                        "Failed to finalise dispute {DisputeId} on transaction {TransactionId}",
                        dispute.Id, dispute.TransactionId);
                }
            }

        _logger.LogInformation(
            "Appeal window expiry pass complete: {Count} dispute(s) finalised", finalisedCount);
    }
}
