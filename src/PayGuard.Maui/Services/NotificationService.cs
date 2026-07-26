using System.Net.Http.Json;
using System.Text.Json;
using PayGuard.Maui.Models;

namespace PayGuard.Maui.Services;

public record UnreadCountResult(int Count);

public record NotificationPreferenceResult(
    Guid Id,
    string EventType,
    string Channel,
    bool IsEnabled);

public record SetNotificationPreferenceRequest(
    string EventType,
    string Channel,
    bool IsEnabled);

public interface INotificationService
{
    Task<IReadOnlyList<NotificationResult>> ListAsync(bool unreadOnly = false, int page = 1, int pageSize = 50);
    Task<int> GetUnreadCountAsync();
    Task<bool> MarkAsReadAsync(Guid id);
    Task<IReadOnlyList<NotificationPreferenceResult>> GetPreferencesAsync();
    Task<bool> SetPreferenceAsync(string eventType, string channel, bool isEnabled);
}

public class NotificationService : INotificationService
{
    private readonly ApiClient _api;
    public NotificationService(ApiClient api) => _api = api;

    public async Task<IReadOnlyList<NotificationResult>> ListAsync(bool unreadOnly = false, int page = 1, int pageSize = 50)
        => await _api.GetAsync<List<NotificationResult>>($"api/v1/notifications?unreadOnly={unreadOnly}&page={page}&pageSize={pageSize}") ?? [];

    public async Task<int> GetUnreadCountAsync()
    {
        var result = await _api.GetAsync<UnreadCountResult>("api/v1/notifications/unread-count");
        return result?.Count ?? 0;
    }

    public async Task<bool> MarkAsReadAsync(Guid id)
    {
        try { await _api.PostAsync($"api/v1/notifications/{id}/read"); return true; }
        catch { return false; }
    }

    public async Task<IReadOnlyList<NotificationPreferenceResult>> GetPreferencesAsync()
        => await _api.GetAsync<List<NotificationPreferenceResult>>("api/v1/notifications/preferences") ?? [];

    public async Task<bool> SetPreferenceAsync(string eventType, string channel, bool isEnabled)
    {
        try
        {
            await _api.PutAsync<NotificationPreferenceResult>("api/v1/notifications/preferences",
                new SetNotificationPreferenceRequest(eventType, channel, isEnabled));
            return true;
        }
        catch { return false; }
    }
}
