using Microsoft.EntityFrameworkCore;
using PayGuard.Admin.Domain;

namespace PayGuard.Admin.Infrastructure;

public class AdminRepository
{
    private readonly AdminDbContext _context;

    public AdminRepository(AdminDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<AuditLog>> GetAuditLogsAsync(
        int skip,
        int take,
        string? entityType = null,
        string? action = null,
        Guid? adminId = null,
        DateTime? fromDate = null,
        DateTime? toDate = null)
    {
        IQueryable<AuditLog> query = _context.AuditLogs;

        if (!string.IsNullOrWhiteSpace(entityType))
            query = query.Where(l => l.EntityType == entityType);

        if (!string.IsNullOrWhiteSpace(action))
            query = query.Where(l => l.Action.Contains(action));

        if (adminId.HasValue)
            query = query.Where(l => l.AdminId == adminId.Value);

        if (fromDate.HasValue)
            query = query.Where(l => l.CreatedAt >= fromDate.Value);

        if (toDate.HasValue)
            query = query.Where(l => l.CreatedAt <= toDate.Value);

        query = query.OrderByDescending(l => l.CreatedAt);

        return await query
            .Skip(skip)
            .Take(take)
            .ToListAsync();
    }

    public async Task AddAuditLogAsync(AuditLog log)
    {
        await _context.AuditLogs.AddAsync(log);
        await _context.SaveChangesAsync();
    }

    public async Task<SystemConfiguration?> GetConfigurationByKeyAsync(string key) =>
        await _context.SystemConfigurations.FirstOrDefaultAsync(c => c.Key == key);

    public async Task<IReadOnlyList<SystemConfiguration>> GetAllConfigurationsAsync() =>
        await _context.SystemConfigurations
            .OrderBy(c => c.Key)
            .ToListAsync();

    public async Task<int> GetAuditLogCountAsync() =>
        await _context.AuditLogs.CountAsync();

    public async Task AddConfigurationAsync(SystemConfiguration config)
    {
        await _context.SystemConfigurations.AddAsync(config);
        await _context.SaveChangesAsync();
    }

    public async Task UpdateConfigurationAsync(SystemConfiguration config)
    {
        _context.SystemConfigurations.Update(config);
        await _context.SaveChangesAsync();
    }
}
