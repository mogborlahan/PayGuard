using PayGuard.Admin.Application;
using PayGuard.Admin.Domain;
using PayGuard.Shared.Extensions;

namespace PayGuard.Admin.Infrastructure;

public class AdminService
{
    private readonly AdminRepository _repository;

    public AdminService(AdminRepository repository)
    {
        _repository = repository;
    }

    public async Task<Result<IReadOnlyList<AuditLogResult>>> GetAuditLogsAsync(
        int page = 1,
        int pageSize = 50,
        string? entityType = null,
        string? action = null,
        Guid? adminId = null,
        DateTime? fromDate = null,
        DateTime? toDate = null)
    {
        var skip = (page - 1) * pageSize;
        var logs = await _repository.GetAuditLogsAsync(skip, pageSize, entityType, action, adminId, fromDate, toDate);
        return Result.Success<IReadOnlyList<AuditLogResult>>(
            logs.Select(l => new AuditLogResult(
                l.Id, l.AdminId, l.Action, l.EntityType, l.EntityId, l.Details, l.CreatedAt)).ToList());
    }

    public async Task<Result<IReadOnlyList<ConfigurationResult>>> GetAllConfigurationsAsync()
    {
        var configs = await _repository.GetAllConfigurationsAsync();
        return Result.Success<IReadOnlyList<ConfigurationResult>>(
            configs.Select(MapConfig).ToList());
    }

    public async Task<Result<ConfigurationResult>> SetConfigurationAsync(SetConfigurationCommand command)
    {
        var existing = await _repository.GetConfigurationByKeyAsync(command.Key);
        if (existing is not null)
        {
            existing.Update(command.Value, command.UpdatedBy, command.Description);
            await _repository.UpdateConfigurationAsync(existing);
        }
        else
        {
            existing = new SystemConfiguration(command.Key, command.Value, command.Description);
            await _repository.AddConfigurationAsync(existing);
        }

        return Result.Success(MapConfig(existing));
    }

    public async Task<Result<ConfigurationResult>> GetConfigurationAsync(string key)
    {
        var config = await _repository.GetConfigurationByKeyAsync(key);
        if (config is null)
            return Result.Failure<ConfigurationResult>($"Configuration '{key}' not found");

        return Result.Success(MapConfig(config));
    }

    public async Task LogAdminActionAsync(LogAdminActionCommand command)
    {
        var log = new AuditLog(command.AdminId, command.Action, command.EntityType, command.EntityId, command.Details);
        await _repository.AddAuditLogAsync(log);
    }

    private static ConfigurationResult MapConfig(SystemConfiguration c) => new(
        c.Id, c.Key, c.Value, c.Description, c.UpdatedAt, c.UpdatedBy);
}
