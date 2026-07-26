using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Payments.Application;

namespace PayGuard.Payments.Infrastructure;

/// <summary>
/// Background service that periodically scans for initialized but unpaid payments
/// and sends reminder notifications to users. Runs every hour.
/// Sends a reminder when a payment has been pending for more than the configured
/// threshold (default: 24 hours) and hasn't received a reminder in the last interval.
/// </summary>
public class PendingPaymentReminderService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<PendingPaymentReminderService> _logger;

    /// <summary>How often the service checks for pending payments.</summary>
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);

    /// <summary>Payments older than this threshold are candidates for a reminder.</summary>
    private static readonly TimeSpan PendingThreshold = TimeSpan.FromHours(24);

    /// <summary>Minimum time between reminders for the same payment.</summary>
    private static readonly TimeSpan MinReminderInterval = TimeSpan.FromHours(24);

    public PendingPaymentReminderService(
        IServiceScopeFactory scopeFactory,
        ILogger<PendingPaymentReminderService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "Pending payment reminder service started (threshold: {ThresholdHours}h, interval: {IntervalHours}h)",
            PendingThreshold.Hours, CheckInterval.Hours);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessPendingPaymentsAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Error occurred while processing pending payment reminders");
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation("Pending payment reminder service stopping");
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

    private async Task ProcessPendingPaymentsAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IPaymentRepository>();
        var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();

        var olderThan = DateTime.UtcNow.Subtract(PendingThreshold);
        var lastActivityBefore = DateTime.UtcNow.Subtract(MinReminderInterval);

        var pendingPayments = await repository.GetPendingInitializedPaymentsAsync(olderThan, lastActivityBefore);

        if (pendingPayments.Count == 0)
            return;

        _logger.LogInformation(
            "Found {Count} pending payments requiring reminder notification",
            pendingPayments.Count);

        foreach (var payment in pendingPayments)
        {
            try
            {
                var notificationResult = await notifications.SendAsync(new SendNotificationCommand(
                    UserId: payment.UserId,
                    Type: "PaymentReminder",
                    Channel: "inapp",
                    Recipient: payment.UserId.ToString(),
                    Subject: "Complete your pending payment",
                    Body: $"You have a pending payment of {payment.Amount:N2} {payment.Currency} " +
                          $"that was initiated {FormatAge(payment.CreatedAt)} ago. " +
                          $"Please complete the payment through your Paystack authorization link to proceed with your transaction."));

                if (notificationResult.IsSuccess)
                {
                    _logger.LogInformation(
                        "Sent payment reminder for payment {PaymentId}, user {UserId}, amount {Amount} {Currency}",
                        payment.Id, payment.UserId, payment.Amount, payment.Currency);

                    // Touch UpdatedAt so we don't re-send another reminder within MinReminderInterval
                    payment.Touch();
                    await repository.UpdateAsync(payment);
                }
                else
                {
                    _logger.LogWarning(
                        "Failed to send payment reminder for payment {PaymentId}: {Error}",
                        payment.Id, notificationResult.Error);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "Failed to process payment reminder for payment {PaymentId}",
                    payment.Id);
            }
        }
    }

    private static string FormatAge(DateTime createdAt)
    {
        var age = DateTime.UtcNow - createdAt;
        if (age.TotalDays >= 1)
            return $"{(int)age.TotalDays} day{(age.TotalDays >= 2 ? "s" : "")}";
        if (age.TotalHours >= 1)
            return $"{(int)age.TotalHours} hour{(age.TotalHours >= 2 ? "s" : "")}";
        return $"{(int)age.TotalMinutes} minute{(age.TotalMinutes >= 2 ? "s" : "")}";
    }
}
