using PayGuard.Shared.Extensions;

namespace PayGuard.Admin.Application;

/// <summary>An audit log entry recording an administrative action.</summary>
public record AuditLogResult(
    Guid Id,
    Guid AdminId,
    string Action,
    string EntityType,
    string EntityId,
    string? Details,
    DateTime CreatedAt);

/// <summary>A system configuration key-value pair with audit metadata.</summary>
public record ConfigurationResult(
    Guid Id,
    string Key,
    string Value,
    string? Description,
    DateTime UpdatedAt,
    Guid? UpdatedBy);

/// <summary>Command to create or update a system configuration value.</summary>
public record SetConfigurationCommand(
    string Key,
    string Value,
    string? Description,
    Guid UpdatedBy);

/// <summary>Command to manually log an administrative action for audit purposes.</summary>
public record LogAdminActionCommand(
    Guid AdminId,
    string Action,
    string EntityType,
    string EntityId,
    string? Details);

/// <summary>Service for administrative operations including audit and configuration.</summary>
public interface IAdminService
{
    Task<Result<IReadOnlyList<AuditLogResult>>> GetAuditLogsAsync(int page = 1, int pageSize = 50);
    Task<Result<IReadOnlyList<ConfigurationResult>>> GetAllConfigurationsAsync();
    Task<Result<ConfigurationResult>> SetConfigurationAsync(SetConfigurationCommand command);
    Task<Result<ConfigurationResult>> GetConfigurationAsync(string key);
    Task LogAdminActionAsync(LogAdminActionCommand command);
}
