using Microsoft.EntityFrameworkCore;
using PayGuard.Notifications.Domain;

namespace PayGuard.Notifications.Infrastructure;

public class NotificationRepository
{
    private readonly NotificationDbContext _context;

    public NotificationRepository(NotificationDbContext context)
    {
        _context = context;
    }

    public async Task<Notification?> GetByIdAsync(Guid id) =>
        await _context.Notifications.FirstOrDefaultAsync(n => n.Id == id);

    public async Task<IReadOnlyList<Notification>> GetByUserAsync(
        Guid userId, bool unreadOnly = false, int skip = 0, int take = 50)
    {
        var query = _context.Notifications.Where(n => n.UserId == userId);

        if (unreadOnly)
            query = query.Where(n => !n.IsRead);

        return await query
            .OrderByDescending(n => n.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync();
    }

    public async Task<int> GetUnreadCountAsync(Guid userId) =>
        await _context.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead);

    public async Task AddAsync(Notification notification)
    {
        await _context.Notifications.AddAsync(notification);
        await _context.SaveChangesAsync();
    }

    public async Task UpdateAsync(Notification notification)
    {
        _context.Notifications.Update(notification);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Returns all distinct user IDs that have at least one unread notification.
    /// Used by the digest background service to find recipients.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> GetDistinctUsersWithUnreadAsync()
    {
        return await _context.Notifications
            .Where(n => !n.IsRead)
            .Select(n => n.UserId)
            .Distinct()
            .ToListAsync();
    }
}
