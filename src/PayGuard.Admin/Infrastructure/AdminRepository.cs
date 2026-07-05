using Microsoft.EntityFrameworkCore;
using PayGuard.Admin.Domain;

namespace PayGuard.Admin.Infrastructure;

public class AdminRepository : IAdminRepository
{
    private readonly AdminDbContext _context;

    public AdminRepository(AdminDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<AuditLog>> GetAuditLogsAsync(int skip, int take) =>
        await _context.AuditLogs
            .OrderByDescending(l => l.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync();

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
