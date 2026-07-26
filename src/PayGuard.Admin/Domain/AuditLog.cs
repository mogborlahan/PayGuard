using PayGuard.Shared.Abstractions;

namespace PayGuard.Admin.Domain;

public class AuditLog : BaseEntity
{
    public Guid AdminId { get; private set; }
    public string Action { get; private set; }
    public string EntityType { get; private set; }
    public string EntityId { get; private set; }
    public string? Details { get; private set; }
    public string ActorType { get; private set; }

    private AuditLog()
    {
        Action = string.Empty;
        EntityType = string.Empty;
        EntityId = string.Empty;
        ActorType = "Admin";
    }

    /// <summary>
    /// Creates an audit log entry.
    /// </summary>
    /// <param name="adminId">The ID of the actor (admin or user).</param>
    /// <param name="action">The action performed.</param>
    /// <param name="entityType">The type of entity affected.</param>
    /// <param name="entityId">The ID of the entity affected.</param>
    /// <param name="details">Optional details about the action.</param>
    /// <param name="actorType">The type of actor: "Admin", "User", or "System". Defaults to "Admin" for backward compatibility.</param>
    public AuditLog(Guid adminId, string action, string entityType, string entityId, string? details = null, string actorType = "Admin")
    {
        AdminId = adminId;
        Action = action;
        EntityType = entityType;
        EntityId = entityId;
        Details = details;
        ActorType = actorType;
    }
}
