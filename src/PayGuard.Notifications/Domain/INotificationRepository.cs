namespace PayGuard.Notifications.Domain;

public interface INotificationRepository
{
    Task<Notification?> GetByIdAsync(Guid id);
    Task<IReadOnlyList<Notification>> GetByUserAsync(Guid userId, bool unreadOnly = false, int skip = 0, int take = 50);
    Task<int> GetUnreadCountAsync(Guid userId);
    Task AddAsync(Notification notification);
    Task UpdateAsync(Notification notification);
}
