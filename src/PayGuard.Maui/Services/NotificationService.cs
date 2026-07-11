using System.Net.Http.Json;
using System.Text.Json;
using PayGuard.Maui.Models;

namespace PayGuard.Maui.Services;

public record UnreadCountResult(int Count);

public interface INotificationService
{
    Task<IReadOnlyList<NotificationResult>> ListAsync(bool unreadOnly = false, int page = 1, int pageSize = 50);
    Task<int> GetUnreadCountAsync();
    Task<bool> MarkAsReadAsync(Guid id);
}

public class NotificationService : INotificationService
{
    private readonly ApiClient _api;
    public NotificationService(ApiClient api) => _api = api;

    public async Task<IReadOnlyList<NotificationResult>> ListAsync(bool unreadOnly = false, int page = 1, int pageSize = 50)
        => await _api.GetAsync<List<NotificationResult>>($"api/notifications?unreadOnly={unreadOnly}&page={page}&pageSize={pageSize}") ?? [];

    public async Task<int> GetUnreadCountAsync()
    {
        var result = await _api.GetAsync<UnreadCountResult>("api/notifications/unread-count");
        return result?.Count ?? 0;
    }

    public async Task<bool> MarkAsReadAsync(Guid id)
    {
        try { await _api.PostAsync($"api/notifications/{id}/read"); return true; }
        catch { return false; }
    }
}
