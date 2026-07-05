using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;

namespace PayGuard.Notifications.Domain;

public class Notification : BaseEntity
{
    public Guid UserId { get; private set; }
    public NotificationType Type { get; private set; }
    public string Channel { get; private set; }
    public string Recipient { get; private set; }
    public string Subject { get; private set; }
    public string Body { get; private set; }
    public bool IsSent { get; private set; }
    public DateTime? SentAt { get; private set; }
    public bool IsRead { get; private set; }
    public DateTime? ReadAt { get; private set; }
    public string? ErrorMessage { get; private set; }

    private Notification()
    {
        Channel = string.Empty;
        Recipient = string.Empty;
        Subject = string.Empty;
        Body = string.Empty;
    }

    public Notification(Guid userId, NotificationType type, string channel, string recipient, string subject, string body)
    {
        UserId = userId;
        Type = type;
        Channel = channel;
        Recipient = recipient;
        Subject = subject;
        Body = body;
        IsSent = false;
        IsRead = false;
    }

    public void MarkSent()
    {
        IsSent = true;
        SentAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    public void MarkFailed(string error)
    {
        ErrorMessage = error;
        UpdatedAt = DateTime.UtcNow;
    }

    public void MarkRead()
    {
        IsRead = true;
        ReadAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }
}
