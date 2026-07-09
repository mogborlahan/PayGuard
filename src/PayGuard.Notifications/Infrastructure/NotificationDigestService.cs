using Microsoft.Extensions.Logging;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Domain;

namespace PayGuard.Notifications.Infrastructure;

/// <summary>
/// Compiles unread notifications into a digest summary.
/// Supports both on-demand digests (via API) and scheduled daily digests
/// delivered as in-app notifications summarizing all unread activity.
/// </summary>
public class NotificationDigestService
{
    private readonly NotificationRepository _repository;
    private readonly NotificationPreferenceRepository _preferenceRepository;
    private readonly NotificationService _notificationService;
    private readonly ILogger<NotificationDigestService> _logger;

    public NotificationDigestService(
        NotificationRepository repository,
        NotificationPreferenceRepository preferenceRepository,
        NotificationService notificationService,
        ILogger<NotificationDigestService> logger)
    {
        _repository = repository;
        _preferenceRepository = preferenceRepository;
        _notificationService = notificationService;
        _logger = logger;
    }

    /// <summary>
    /// Builds a digest of all unread notifications for a user, grouped by channel.
    /// </summary>
    public async Task<NotificationDigestResult> GetDigestAsync(Guid userId)
    {
        var unread = await _repository.GetByUserAsync(userId, unreadOnly: true, skip: 0, take: 200);

        var groups = unread
            .GroupBy(n => n.Channel.ToLowerInvariant())
            .Select(g => new DigestGroup(
                g.Key,
                GetChannelDisplayName(g.Key),
                g.Count(),
                g.Select(n => new DigestItem(n.Id, n.Subject, n.Body, n.Type.ToString(), n.CreatedAt))
                    .OrderByDescending(i => i.CreatedAt)
                    .ToList() as IReadOnlyList<DigestItem>))
            .OrderByDescending(g => g.Count)
            .ToList() as IReadOnlyList<DigestGroup>;

        return new NotificationDigestResult(userId, unread.Count, groups);
    }

    /// <summary>
    /// Sends daily digests to users who have unread notifications.
    /// Digests are sent as in-app notifications summarizing all unread activity.
    /// </summary>
    public async Task SendDailyDigestsAsync()
    {
        var allUserIds = await GetAllUsersWithUnreadNotificationsAsync();

        int sent = 0;
        foreach (var userId in allUserIds)
        {
            try
            {
                var isEnabled = await _preferenceRepository.IsNotificationEnabledAsync(
                    userId, "digest", "in-app");

                if (!isEnabled)
                    continue;

                var digest = await GetDigestAsync(userId);
                if (digest.TotalUnread == 0)
                    continue;

                var subject = $"Daily Digest \u2014 {digest.TotalUnread} unread notification{(digest.TotalUnread == 1 ? "" : "s")}";
                var body = string.Join("\n", digest.Groups.Select(g =>
                    $"\u2022 {g.DisplayName}: {g.Count} notification{(g.Count == 1 ? "" : "s")}"));

                // Use "InApp" type (matches NotificationType enum) so the notification
                // is stored and delivered successfully. The event type string is not
                // preserved in the current notification entity model.
                await _notificationService.SendAsync(new SendNotificationCommand(
                    userId, "InApp", "in-app", userId.ToString(), subject, body));

                sent++;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send daily digest to user {UserId}", userId);
            }
        }

        _logger.LogInformation("Daily digest sent to {Count} users", sent);
    }

    private static string GetChannelDisplayName(string channel) => channel.ToLowerInvariant() switch
    {
        "in-app" => "In-App Notifications",
        "email" => "Email Notifications",
        "push" => "Push Notifications",
        "sms" => "SMS Notifications",
        _ => "Notifications",
    };

    private async Task<IReadOnlyList<Guid>> GetAllUsersWithUnreadNotificationsAsync()
    {
        return await _repository.GetDistinctUsersWithUnreadAsync();
    }
}
