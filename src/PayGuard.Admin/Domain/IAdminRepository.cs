namespace PayGuard.Admin.Domain;

public interface IAdminRepository
{
    Task<IReadOnlyList<AuditLog>> GetAuditLogsAsync(int skip, int take);
    Task AddAuditLogAsync(AuditLog log);
    Task<SystemConfiguration?> GetConfigurationByKeyAsync(string key);
    Task<IReadOnlyList<SystemConfiguration>> GetAllConfigurationsAsync();
    Task AddConfigurationAsync(SystemConfiguration config);
    Task UpdateConfigurationAsync(SystemConfiguration config);
}
