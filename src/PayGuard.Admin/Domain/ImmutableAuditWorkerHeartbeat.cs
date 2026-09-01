namespace PayGuard.Admin.Domain;

/// <summary>Durable liveness and counters for the dedicated immutable-audit worker.</summary>
public sealed class ImmutableAuditWorkerHeartbeat
{
    public int Id { get; set; } = 1;
    public DateTime LastSeenAtUtc { get; set; }
    public long ProcessedCount { get; set; }
    public long DeliveredCount { get; set; }
    public long FailedCount { get; set; }
    public string? LastError { get; set; }
}
