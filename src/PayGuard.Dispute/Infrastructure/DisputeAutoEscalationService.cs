using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Dispute.Domain;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Enums;

namespace PayGuard.Dispute.Infrastructure;

/// <summary>
/// Background service that periodically scans for open disputes that have exceeded
/// the auto-escalation period without any admin action, and escalates them to
/// "Under Review" status so they appear in the admin pending queue.
///
/// Runs every 6 hours. Escalates disputes that have been open for more than
/// the configured threshold (default: 7 days).
/// </summary>
public class DisputeAutoEscalationService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DisputeAutoEscalationService> _logger;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    /// <summary>Disputes open longer than this period are auto-escalated.</summary>
    private static readonly TimeSpan AutoEscalationThreshold = TimeSpan.FromDays(7);

    public DisputeAutoEscalationService(
        IServiceScopeFactory scopeFactory,
        ILogger<DisputeAutoEscalationService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Dispute auto-escalation service started (threshold: {Days} days, interval: {Hours}h)",
            AutoEscalationThreshold.Days, CheckInterval.Hours);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessExpiredDisputesAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error occurred while processing expired disputes");
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Dispute auto-escalation service stopping");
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

    private async Task ProcessExpiredDisputesAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<DisputeRepository>();
        var notificationService = scope.ServiceProvider.GetRequiredService<NotificationService>();

        // Fetch all Open disputes
        var openDisputes = await repository.GetByStatusAsync(DisputeStatus.Open);
        var cutoff = DateTime.UtcNow.Subtract(AutoEscalationThreshold);

        var expired = openDisputes
            .Where(d => d.CreatedAt <= cutoff)
            .ToList();

        if (expired.Count == 0)
            return;

        _logger.LogInformation(
            "Auto-escalating {Count} disputes that exceeded {Days}-day threshold",
            expired.Count, AutoEscalationThreshold.Days);

        foreach (var dispute in expired)
        {
            try
            {
                dispute.Escalate(
                    escalatedBy: Guid.Empty,
                    notes: $"Auto-escalated after {AutoEscalationThreshold.Days} days without resolution");

                await repository.UpdateAsync(dispute);

                // Notify the user that their dispute has been escalated
                try
                {
                    await notificationService.SendAsync(new SendNotificationCommand(
                        dispute.OpenedBy, "dispute.escalated", "in-app",
                        dispute.OpenedBy.ToString(),
                        "Dispute Escalated",
                        $"Your dispute has been auto-escalated after {AutoEscalationThreshold.Days} days and is now under review."));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to send escalation notification for dispute {DisputeId}", dispute.Id);
                }

                _logger.LogInformation(
                    "Auto-escalated dispute {DisputeId} on transaction {TransactionId} — open since {CreatedAt:O}",
                    dispute.Id, dispute.TransactionId, dispute.CreatedAt);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to auto-escalate dispute {DisputeId} on transaction {TransactionId}",
                    dispute.Id, dispute.TransactionId);
            }
        }
    }
}
