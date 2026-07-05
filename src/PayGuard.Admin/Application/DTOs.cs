namespace PayGuard.Admin.Application;

public record AuditLogResult(
    Guid Id,
    Guid AdminId,
    string Action,
    string EntityType,
    string EntityId,
    string? Details,
    DateTime CreatedAt);

public record ConfigurationResult(
    Guid Id,
    string Key,
    string Value,
    string? Description,
    DateTime UpdatedAt,
    Guid? UpdatedBy);

public record SetConfigurationCommand(
    string Key,
    string Value,
    string? Description,
    Guid UpdatedBy);

public record LogAdminActionCommand(
    Guid AdminId,
    string Action,
    string EntityType,
    string EntityId,
    string? Details);
