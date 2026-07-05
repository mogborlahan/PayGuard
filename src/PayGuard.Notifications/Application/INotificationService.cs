using PayGuard.Shared.Extensions;

namespace PayGuard.Notifications.Application;

/// <summary>Command to send a notification to a user via a specified channel.</summary>
public record SendNotificationCommand(
    Guid UserId,
    string Type,
    string Channel,
    string Recipient,
    string Subject,
    string Body);

/// <summary>Notification details including delivery status and read tracking.</summary>
public record NotificationResult(
    Guid Id,
    string Type,
    string Channel,
    string Recipient,
    string Subject,
    string Body,
    bool IsSent,
    DateTime? SentAt,
    bool IsRead,
    DateTime? ReadAt,
    DateTime CreatedAt);

/// <summary>Service for sending and managing user notifications.</summary>
public interface INotificationService
{
    Task<Result<NotificationResult>> SendAsync(SendNotificationCommand command);
    Task<Result<IReadOnlyList<NotificationResult>>> GetUserNotificationsAsync(Guid userId, bool unreadOnly = false, int page = 1, int pageSize = 50);
    Task<Result> MarkAsReadAsync(Guid notificationId, Guid userId);
    Task<Result<int>> GetUnreadCountAsync(Guid userId);
}
