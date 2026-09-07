using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Dispute.Domain;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Enums;

namespace PayGuard.Dispute.Infrastructure;

/// <summary>
/// Background service that enforces the per-dispute SLA deadlines:
///  - Open disputes past their SlaDeadline move to "Under Review" (assigned for admin review).
///  - Under Review disputes past their SlaDeadline auto-raise to the senior tier (Escalated)
///    and alert, so no dispute can hang forever without admin action.
/// Falls back to the historical flat threshold (created + 7 days) when no deadline is set
/// (rows created before the deadline columns were introduced).
/// </summary>
public class DisputeAutoEscalationService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DisputeAutoEscalationService> _logger;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);

    /// <summary>Legacy fallback for disputes without an SlaDeadline (pre-migration rows).</summary>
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
            "Dispute auto-escalation service started (SLA watchdog, interval: {Hours}h)",
            CheckInterval.Hours);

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

        var now = DateTime.UtcNow;
        var overdue = await repository.GetSlaOverdueAsync(now);
        if (overdue.Count == 0)
            return;

        var escalatedCount = 0;
        var underReviewCount = 0;

        foreach (var dispute in overdue)
        {
            try
            {
                // Disputes created before the SLA columns existed: fall back to the flat threshold.
                if (!dispute.SlaDeadline.HasValue && dispute.CreatedAt > now.Subtract(AutoEscalationThreshold))
                    continue;

                var notes = $"Auto-escalated: SLA deadline {dispute.SlaDeadline?.ToString("O") ?? "<legacy>"} passed without resolution";

                if (dispute.Status == DisputeStatus.UnderReview)
                {
                    // Second tier: an admin already took the case but missed the SLA — raise to the senior tier.
                    dispute.MarkEscalated(Guid.Empty, notes);
                    escalatedCount++;
                }
                else
                {
                    // First tier: no admin has touched it — put it into the review queue.
                    dispute.Escalate(escalatedBy: Guid.Empty, notes: notes);
                    underReviewCount++;
                }

                await repository.UpdateAsync(dispute);

                try
                {
                    await notificationService.SendAsync(new SendNotificationCommand(
                        dispute.OpenedBy, "dispute.escalated", "in-app",
                        dispute.OpenedBy.ToString(),
                        "Dispute Escalated",
                        $"Your dispute has been auto-escalated ({notes})."));
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to send escalation notification for dispute {DisputeId}", dispute.Id);
                }

                _logger.LogInformation(
                    "Auto-escalated dispute {DisputeId} on transaction {TransactionId} (status {Status})",
                    dispute.Id, dispute.TransactionId, dispute.Status);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to auto-escalate dispute {DisputeId} on transaction {TransactionId}",
                    dispute.Id, dispute.TransactionId);
            }
        }

        _logger.LogInformation(
            "SLA watchdog pass complete: {UnderReview} moved to review, {Escalated} raised to senior tier",
            underReviewCount, escalatedCount);
    }
}
