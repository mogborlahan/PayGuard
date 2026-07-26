namespace PayGuard.Identity.Domain;

/// <summary>
/// Append-only audit log for session lifecycle events.
/// Never mutated — only inserted. Provides a complete audit trail
/// for compliance and dispute resolution.
/// </summary>
public class SessionEventLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SessionId { get; set; }
    public Guid UserId { get; set; }

    /// <summary>
    /// CREATED, REFRESHED, EXPIRED_IDLE, EXPIRED_ABSOLUTE,
    /// REVOKED, CONCURRENT_KICKOUT, REUSE_DETECTED, STEP_UP_REQUIRED
    /// </summary>
    public string EventType { get; set; } = string.Empty;

    /// <summary>JSON blob with event details (ip, device_label, reason, etc.)</summary>
    public string? Metadata { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
