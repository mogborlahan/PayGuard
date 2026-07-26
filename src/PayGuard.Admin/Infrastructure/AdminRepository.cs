using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PayGuard.Admin.Domain;

namespace PayGuard.Admin.Infrastructure;

public class AdminRepository
{
    private readonly AdminDbContext _context;
    private readonly ILogger<AdminRepository> _logger;

    public AdminRepository(AdminDbContext context, ILogger<AdminRepository> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<IReadOnlyList<AuditLog>> GetAuditLogsAsync(
        int skip,
        int take,
        string? entityType = null,
        string? action = null,
        Guid? adminId = null,
        DateTime? fromDate = null,
        DateTime? toDate = null,
        string? actorType = null)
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

        if (!string.IsNullOrWhiteSpace(actorType))
            query = query.Where(l => l.ActorType == actorType);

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

    // ── Approval Requests ────────────────────────────────────────────

    public async Task<IReadOnlyList<ApprovalRequest>> GetPendingApprovalRequestsAsync(int skip, int take)
    {
        return await _context.ApprovalRequests
            .Where(a => a.Status == ApprovalStatus.Pending)
            .OrderByDescending(a => a.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync();
    }

    public async Task<int> GetPendingApprovalCountAsync()
    {
        return await _context.ApprovalRequests
            .CountAsync(a => a.Status == ApprovalStatus.Pending);
    }

    public async Task<ApprovalRequest?> GetApprovalRequestByIdAsync(Guid id)
    {
        return await _context.ApprovalRequests
            .FirstOrDefaultAsync(a => a.Id == id);
    }

    public async Task<ApprovalRequest?> GetPendingApprovalForTransactionAsync(
        Guid transactionId, ApprovalRequestType type)
    {
        return await _context.ApprovalRequests
            .Where(a => a.TransactionId == transactionId
                && a.RequestType == type
                && a.Status == ApprovalStatus.Pending)
            .FirstOrDefaultAsync();
    }

    public async Task AddApprovalRequestAsync(ApprovalRequest request)
    {
        await _context.ApprovalRequests.AddAsync(request);
        await _context.SaveChangesAsync();
    }

    public async Task UpdateApprovalRequestAsync(ApprovalRequest request)
    {
        _context.ApprovalRequests.Update(request);
        await _context.SaveChangesAsync();
    }

    public async Task<decimal> GetMakerCheckerThresholdKoboAsync()
    {
        var config = await _context.SystemConfigurations
            .FirstOrDefaultAsync(c => c.Key == "MAKER_CHECKER_THRESHOLD_KOBO");

        if (config is null || !decimal.TryParse(config.Value, out var threshold))
            return 0m; // Default: no threshold (all releases require approval)

        return threshold;
    }

    // ── Configuration Governance (§13) ───────────────────────────────

    public async Task<IReadOnlyList<SystemConfiguration>> GetConfigurationsByTierAsync(ConfigTier? tierFilter)
    {
        IQueryable<SystemConfiguration> query = _context.SystemConfigurations
            .OrderBy(c => c.Category).ThenBy(c => c.Key);

        if (tierFilter.HasValue)
            query = query.Where(c => c.Tier == tierFilter.Value);

        return await query.ToListAsync();
    }

    public async Task<IReadOnlyList<SystemConfiguration>> GetConfigurationsByPrefixAsync(string prefix)
    {
        return await _context.SystemConfigurations
            .Where(c => c.Key.StartsWith(prefix))
            .OrderBy(c => c.Key)
            .ToListAsync();
    }

    public async Task<IReadOnlyList<SystemConfigurationHistory>> GetConfigurationHistoryAsync(
        string key, int skip, int take)
    {
        return await _context.ConfigurationHistory
            .Where(h => h.Key == key)
            .OrderByDescending(h => h.ChangedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync();
    }

    public async Task AddConfigurationHistoryAsync(SystemConfigurationHistory history)
    {
        await _context.ConfigurationHistory.AddAsync(history);
        await _context.SaveChangesAsync();
    }

    public async Task<SystemConfiguration?> GetConfigurationByIdAsync(Guid id)
    {
        return await _context.SystemConfigurations.FindAsync(id);
    }

    public async Task<ApprovalRequest?> GetPendingConfigChangeApprovalAsync(string configKey)
    {
        return await _context.ApprovalRequests
            .Where(a => a.RequestType == ApprovalRequestType.ConfigChangeTier2
                || a.RequestType == ApprovalRequestType.ConfigChangeTier3)
            .Where(a => a.Status == ApprovalStatus.Pending)
            .OrderByDescending(a => a.CreatedAt)
            .FirstOrDefaultAsync();
    }
}
