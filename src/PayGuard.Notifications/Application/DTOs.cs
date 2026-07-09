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

/// <summary>A user's notification preference for a specific event type and channel.</summary>
public record NotificationPreferenceResult(
    Guid Id,
    string EventType,
    string Channel,
    bool IsEnabled);

/// <summary>Command to update a notification preference for a user.</summary>
public record SetPreferenceCommand(
    Guid UserId,
    string EventType,
    string Channel,
    bool IsEnabled);

#region Notification Digest

/// <summary>A grouped summary of unread notifications for digest purposes.</summary>
public record NotificationDigestResult(
    Guid UserId,
    int TotalUnread,
    IReadOnlyList<DigestGroup> Groups);

/// <summary>A group of notifications in the digest, categorized by event type.</summary>
public record DigestGroup(
    string Category,
    string DisplayName,
    int Count,
    IReadOnlyList<DigestItem> Items);

/// <summary>A single notification item in the digest.</summary>
public record DigestItem(
    Guid Id,
    string Subject,
    string Body,
    string Type,
    DateTime CreatedAt);

#endregion
