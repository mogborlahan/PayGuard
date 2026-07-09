using Microsoft.EntityFrameworkCore;
using PayGuard.Notifications.Domain;

namespace PayGuard.Notifications.Infrastructure;

public class NotificationPreferenceRepository
{
    private readonly NotificationDbContext _context;

    public NotificationPreferenceRepository(NotificationDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<NotificationPreference>> GetByUserAsync(Guid userId) =>
        await _context.NotificationPreferences
            .Where(p => p.UserId == userId)
            .OrderBy(p => p.EventType)
            .ThenBy(p => p.Channel)
            .ToListAsync();

    public async Task<NotificationPreference?> GetByUserAndEventAndChannelAsync(
        Guid userId, string eventType, string channel) =>
        await _context.NotificationPreferences
            .FirstOrDefaultAsync(p =>
                p.UserId == userId &&
                p.EventType == eventType.ToLowerInvariant() &&
                p.Channel == channel.ToLowerInvariant());

    /// <summary>
    /// Returns all enabled preferences for a user filtered by event type and channel.
    /// Used by the notification service to check if a notification should be sent.
    /// </summary>
    public async Task<bool> IsNotificationEnabledAsync(
        Guid userId, string eventType, string channel)
    {
        // Check for exact event type match
        var exact = await _context.NotificationPreferences
            .FirstOrDefaultAsync(p =>
                p.UserId == userId &&
                p.EventType == eventType.ToLowerInvariant() &&
                p.Channel == channel.ToLowerInvariant());

        if (exact is not null)
            return exact.IsEnabled;

        // Check for wildcard event type match ("*" covers all types)
        var wildcard = await _context.NotificationPreferences
            .FirstOrDefaultAsync(p =>
                p.UserId == userId &&
                p.EventType == "*" &&
                p.Channel == channel.ToLowerInvariant());

        if (wildcard is not null)
            return wildcard.IsEnabled;

        // No preference set — enabled by default
        return true;
    }

    public async Task<NotificationPreference> SetPreferenceAsync(
        Guid userId, string eventType, string channel, bool isEnabled)
    {
        var pref = await GetByUserAndEventAndChannelAsync(userId, eventType, channel);

        if (pref is not null)
        {
            pref.SetEnabled(isEnabled);
            _context.NotificationPreferences.Update(pref);
        }
        else
        {
            pref = new NotificationPreference(userId, eventType, channel, isEnabled);
            await _context.NotificationPreferences.AddAsync(pref);
        }

        await _context.SaveChangesAsync();
        return pref;
    }

    public async Task SetDefaultPreferencesAsync(Guid userId)
    {
        var existing = await _context.NotificationPreferences
            .Where(p => p.UserId == userId)
            .CountAsync();

        if (existing > 0)
            return;

        // Create default preferences: all channels enabled (wildcard event type)
        var defaults = new[]
        {
            new NotificationPreference(userId, "*", "in-app", true),
            new NotificationPreference(userId, "*", "email", true),
            new NotificationPreference(userId, "*", "sms", true),
            new NotificationPreference(userId, "*", "push", true),
        };

        await _context.NotificationPreferences.AddRangeAsync(defaults);
        await _context.SaveChangesAsync();
    }
}
