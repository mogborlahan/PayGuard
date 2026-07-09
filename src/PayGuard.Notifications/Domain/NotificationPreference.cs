using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;

namespace PayGuard.Notifications.Domain;

/// <summary>
/// Stores per-user notification preferences, allowing users to opt in or out
/// of specific notification channels (email, SMS, push, in-app) for different
/// notification types (transaction events, dispute updates, admin broadcasts).
/// Default: all channels enabled for all types.
/// </summary>
public class NotificationPreference : BaseEntity
{
    public Guid UserId { get; private set; }

    /// <summary>
    /// The notification event type (e.g., "transaction.*", "dispute.*", "admin.broadcast").
    /// Use "*" for wildcard matching all types.
    /// </summary>
    public string EventType { get; private set; }

    /// <summary>
    /// The delivery channel (e.g., "email", "sms", "push", "in-app").
    /// </summary>
    public string Channel { get; private set; }

    /// <summary>
    /// Whether this channel is enabled for this event type.
    /// </summary>
    public bool IsEnabled { get; private set; }

    private NotificationPreference()
    {
        EventType = string.Empty;
        Channel = string.Empty;
    }

    public NotificationPreference(Guid userId, string eventType, string channel, bool isEnabled = true)
    {
        UserId = userId;
        EventType = eventType.ToLowerInvariant();
        Channel = channel.ToLowerInvariant();
        IsEnabled = isEnabled;
    }

    public void SetEnabled(bool enabled)
    {
        IsEnabled = enabled;
        UpdatedAt = DateTime.UtcNow;
    }
}
