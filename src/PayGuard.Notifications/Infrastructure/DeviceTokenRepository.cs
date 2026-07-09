using Microsoft.EntityFrameworkCore;
using PayGuard.Notifications.Domain;

namespace PayGuard.Notifications.Infrastructure;

public class DeviceTokenRepository
{
    private readonly NotificationDbContext _context;

    public DeviceTokenRepository(NotificationDbContext context)
    {
        _context = context;
    }

    /// <summary>Returns all active tokens for a user.</summary>
    public async Task<IReadOnlyList<DeviceToken>> GetActiveByUserAsync(Guid userId) =>
        await _context.DeviceTokens
            .Where(t => t.UserId == userId && t.IsActive)
            .ToListAsync();

    /// <summary>Finds an active token by its value.</summary>
    public async Task<DeviceToken?> GetByTokenAsync(string token) =>
        await _context.DeviceTokens
            .FirstOrDefaultAsync(t => t.Token == token && t.IsActive);

    /// <summary>Registers a new token, or re-activates an existing one.</summary>
    public async Task<DeviceToken> RegisterTokenAsync(Guid userId, string token, string platform)
    {
        var existing = await _context.DeviceTokens
            .FirstOrDefaultAsync(t => t.Token == token);

        if (existing is not null)
        {
            // Re-activate if previously deactivated
            if (!existing.IsActive)
            {
                // Deactivated token was re-registered — create a fresh entry
                existing.Deactivate();
                existing = new DeviceToken(userId, token, platform);
                await _context.DeviceTokens.AddAsync(existing);
            }
            else
            {
                existing.MarkUsed();
            }
        }
        else
        {
            existing = new DeviceToken(userId, token, platform);
            await _context.DeviceTokens.AddAsync(existing);
        }

        await _context.SaveChangesAsync();
        return existing;
    }

    /// <summary>Removes (deactivates) a token — e.g., on logout or when FCM reports it as invalid.</summary>
    public async Task UnregisterTokenAsync(string token)
    {
        var deviceToken = await _context.DeviceTokens.FirstOrDefaultAsync(t => t.Token == token);
        if (deviceToken is not null)
        {
            deviceToken.Deactivate();
            await _context.SaveChangesAsync();
        }
    }

    /// <summary>Removes all active tokens for a user — e.g., on logout-all.</summary>
    public async Task UnregisterAllUserTokensAsync(Guid userId)
    {
        var tokens = await _context.DeviceTokens
            .Where(t => t.UserId == userId && t.IsActive)
            .ToListAsync();

        foreach (var token in tokens)
            token.Deactivate();

        if (tokens.Count > 0)
            await _context.SaveChangesAsync();
    }
}
