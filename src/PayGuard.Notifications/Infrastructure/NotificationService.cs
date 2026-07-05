using Microsoft.Extensions.Logging;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Domain;
using PayGuard.Shared.Enums;
using PayGuard.Shared.Extensions;

namespace PayGuard.Notifications.Infrastructure;

public class NotificationService : INotificationService
{
    private readonly INotificationRepository _repository;
    private readonly ILogger<NotificationService> _logger;

    public NotificationService(INotificationRepository repository, ILogger<NotificationService> logger)
    {
        _repository = repository;
        _logger = logger;
    }

    public async Task<Result<NotificationResult>> SendAsync(SendNotificationCommand command)
    {
        if (!Enum.TryParse<NotificationType>(command.Type, ignoreCase: true, out var type))
            return Result.Failure<NotificationResult>($"Invalid notification type: {command.Type}");

        var notification = new Notification(
            command.UserId, type, command.Channel, command.Recipient, command.Subject, command.Body);

        await _repository.AddAsync(notification);

        try
        {
            SendToChannel(notification);
            notification.MarkSent();
            await _repository.UpdateAsync(notification);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send notification {Id}", notification.Id);
            notification.MarkFailed(ex.Message);
            await _repository.UpdateAsync(notification);
        }

        return Result.Success(Map(notification));
    }

    public async Task<Result<IReadOnlyList<NotificationResult>>> GetUserNotificationsAsync(
        Guid userId, bool unreadOnly = false, int page = 1, int pageSize = 50)
    {
        var skip = (page - 1) * pageSize;
        var notifications = await _repository.GetByUserAsync(userId, unreadOnly, skip, pageSize);
        return Result.Success<IReadOnlyList<NotificationResult>>(
            notifications.Select(Map).ToList());
    }

    public async Task<Result> MarkAsReadAsync(Guid notificationId, Guid userId)
    {
        var notification = await _repository.GetByIdAsync(notificationId);
        if (notification is null)
            return Result.Failure("Notification not found");

        if (notification.UserId != userId)
            return Result.Failure("Notification does not belong to this user");

        notification.MarkRead();
        await _repository.UpdateAsync(notification);
        return Result.Success();
    }

    public async Task<Result<int>> GetUnreadCountAsync(Guid userId)
    {
        var count = await _repository.GetUnreadCountAsync(userId);
        return Result.Success(count);
    }

    private void SendToChannel(Notification notification)
    {
        switch (notification.Channel.ToLowerInvariant())
        {
            case "email":
                _logger.LogInformation("EMAIL TO {Recipient}: {Subject}", notification.Recipient, notification.Subject);
                break;
            case "sms":
                _logger.LogInformation("SMS TO {Recipient}: {Subject}", notification.Recipient, notification.Subject);
                break;
            case "inapp":
                _logger.LogInformation("IN-APP TO {UserId}: {Subject}", notification.UserId, notification.Subject);
                break;
            default:
                _logger.LogWarning("Unknown channel {Channel} for notification {Id}", notification.Channel, notification.Id);
                break;
        }
    }

    private static NotificationResult Map(Notification n) => new(
        n.Id, n.Type.ToString(), n.Channel, n.Recipient, n.Subject, n.Body,
        n.IsSent, n.SentAt, n.IsRead, n.ReadAt, n.CreatedAt);
}
