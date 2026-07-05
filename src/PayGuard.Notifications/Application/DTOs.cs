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
