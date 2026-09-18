using Microsoft.Extensions.Logging;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Domain;
using PayGuard.Shared.Enums;
using PayGuard.Shared.Extensions;

namespace PayGuard.Notifications.Infrastructure;

public class NotificationService
{
    private readonly NotificationRepository _repository;
    private readonly NotificationPreferenceRepository _preferenceRepository;
    private readonly FirebasePushService _pushService;
    private readonly ILogger<NotificationService> _logger;

    public NotificationService(
        NotificationRepository repository,
        NotificationPreferenceRepository preferenceRepository,
        FirebasePushService pushService,
        ILogger<NotificationService> logger)
    {
        _repository = repository;
        _preferenceRepository = preferenceRepository;
        _pushService = pushService;
        _logger = logger;
    }

    public virtual async Task<Result<NotificationResult>> SendAsync(SendNotificationCommand command)
    {
        if (!Enum.TryParse<NotificationType>(command.Type, ignoreCase: true, out var type))
            return Result.Failure<NotificationResult>($"Invalid notification type: {command.Type}");

        // Check user's notification preferences before sending.
        // If the user has disabled this channel/event type, skip silently.
        var isEnabled = await _preferenceRepository.IsNotificationEnabledAsync(
            command.UserId, command.Type, command.Channel);

        if (!isEnabled)
        {
            _logger.LogDebug(
                "Notification skipped: user {UserId} has disabled {Channel} for {EventType}",
                command.UserId, command.Channel, command.Type);
            return Result.Failure<NotificationResult>("Notification skipped per user preference");
        }

        var notification = new Notification(
            command.UserId, type, command.Channel, command.Recipient, command.Subject, command.Body);

        await _repository.AddAsync(notification);

        try
        {
            await SendToChannelAsync(notification);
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
        var skip = (Math.Max(page, 1) - 1) * pageSize;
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

    /// <summary>
    /// Gets all notification preferences for a user.
    /// If no preferences exist yet, creates default ones first.
    /// </summary>
    public async Task<Result<IReadOnlyList<NotificationPreferenceResult>>> GetPreferencesAsync(Guid userId)
    {
        await _preferenceRepository.SetDefaultPreferencesAsync(userId);
        var prefs = await _preferenceRepository.GetByUserAsync(userId);

        return Result.Success<IReadOnlyList<NotificationPreferenceResult>>(
            prefs.Select(p => new NotificationPreferenceResult(
                p.Id, p.EventType, p.Channel, p.IsEnabled)).ToList());
    }

    /// <summary>
    /// Sets a notification preference for a user.
    /// </summary>
    public async Task<Result<NotificationPreferenceResult>> SetPreferenceAsync(SetPreferenceCommand command)
    {
        var validChannels = new[] { "email", "sms", "push", "in-app" };
        if (!validChannels.Contains(command.Channel.ToLowerInvariant()))
            return Result.Failure<NotificationPreferenceResult>(
                $"Invalid channel. Allowed: {string.Join(", ", validChannels)}");

        if (string.IsNullOrWhiteSpace(command.EventType))
            return Result.Failure<NotificationPreferenceResult>("Event type is required");

        var pref = await _preferenceRepository.SetPreferenceAsync(
            command.UserId, command.EventType, command.Channel, command.IsEnabled);

        return Result.Success(new NotificationPreferenceResult(
            pref.Id, pref.EventType, pref.Channel, pref.IsEnabled));
    }

    private async Task SendToChannelAsync(Notification notification)
    {
        switch (notification.Channel.ToLowerInvariant())
        {
            case "email":
                _logger.LogInformation("EMAIL TO {Recipient}: {Subject}", notification.Recipient, notification.Subject);
                break;
            case "sms":
                _logger.LogInformation("SMS TO {Recipient}: {Subject}", notification.Recipient, notification.Subject);
                break;
            case "in-app":
                _logger.LogInformation("IN-APP TO {UserId}: {Subject}", notification.UserId, notification.Subject);
                break;
            case "push":
                await SendPushNotificationAsync(notification);
                break;
            default:
                _logger.LogWarning("Unknown channel {Channel} for notification {Id}", notification.Channel, notification.Id);
                break;
        }
    }

    private async Task SendPushNotificationAsync(Notification notification)
    {
        var sent = await _pushService.SendToUserAsync(notification.UserId, notification.Subject, notification.Body);
        _logger.LogInformation("PUSH TO User {UserId}: {Subject} — sent to {Count} device(s)",
            notification.UserId, notification.Subject, sent);
    }

    private static NotificationResult Map(Notification n) => new(
        n.Id, n.Type.ToString(), n.Channel, n.Recipient, n.Subject, n.Body,
        n.IsSent, n.SentAt, n.IsRead, n.ReadAt, n.CreatedAt);
}
