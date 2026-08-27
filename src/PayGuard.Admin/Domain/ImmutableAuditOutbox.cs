using PayGuard.Shared.Abstractions;

namespace PayGuard.Admin.Domain;

/// <summary>
/// Durable work item for copying a PostgreSQL audit entry into immudb.
/// The row is mutable operational metadata; the referenced AuditLog remains append-only.
/// </summary>
public sealed class ImmutableAuditOutbox : BaseEntity
{
    public Guid AuditLogId { get; private set; }
    public Guid ActorId { get; private set; }
    public string Action { get; private set; }
    public string EntityType { get; private set; }
    public string EntityId { get; private set; }
    public string? Details { get; private set; }
    public int AttemptCount { get; private set; }
    public DateTime NextAttemptAtUtc { get; private set; }
    public DateTime? ClaimedAtUtc { get; private set; }
    public DateTime? DeliveredAtUtc { get; private set; }
    public string? LastError { get; private set; }

    private ImmutableAuditOutbox()
    {
        Action = string.Empty;
        EntityType = string.Empty;
        EntityId = string.Empty;
    }

    public ImmutableAuditOutbox(AuditLog auditLog)
    {
        AuditLogId = auditLog.Id;
        ActorId = auditLog.AdminId;
        Action = auditLog.Action;
        EntityType = auditLog.EntityType;
        EntityId = auditLog.EntityId;
        Details = auditLog.Details;
        NextAttemptAtUtc = DateTime.UtcNow;
    }

    public bool IsPending(DateTime now) => DeliveredAtUtc is null && NextAttemptAtUtc <= now;

    public void Claim(DateTime now) => ClaimedAtUtc = now;

    public void MarkDelivered(DateTime now)
    {
        DeliveredAtUtc = now;
        ClaimedAtUtc = null;
        LastError = null;
        Touch();
    }

    public void MarkFailed(string error, DateTime now)
    {
        AttemptCount++;
        ClaimedAtUtc = null;
        LastError = error.Length > 2000 ? error[..2000] : error;
        var delaySeconds = Math.Min(3600, Math.Pow(2, Math.Min(AttemptCount, 10)));
        NextAttemptAtUtc = now.AddSeconds(delaySeconds);
        Touch();
    }
}
