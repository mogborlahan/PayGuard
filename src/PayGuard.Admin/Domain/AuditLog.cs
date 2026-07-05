using PayGuard.Shared.Abstractions;

namespace PayGuard.Admin.Domain;

public class AuditLog : BaseEntity
{
    public Guid AdminId { get; private set; }
    public string Action { get; private set; }
    public string EntityType { get; private set; }
    public string EntityId { get; private set; }
    public string? Details { get; private set; }

    private AuditLog()
    {
        Action = string.Empty;
        EntityType = string.Empty;
        EntityId = string.Empty;
    }

    public AuditLog(Guid adminId, string action, string entityType, string entityId, string? details = null)
    {
        AdminId = adminId;
        Action = action;
        EntityType = entityType;
        EntityId = entityId;
        Details = details;
    }
}
