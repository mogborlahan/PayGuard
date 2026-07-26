namespace PayGuard.Admin.Domain;

/// <summary>
/// Append-only record of every configuration change.
/// Per §13.2: changed_by, changed_at, mandatory reason, old/new values (masked if secret),
/// and approval status are recorded. The table is INSERT-only — never updated or deleted.
/// </summary>
public class SystemConfigurationHistory
{
    public Guid Id { get; private set; }
    public string Key { get; private set; }
    public string? OldValueMasked { get; private set; }
    public string? NewValueMasked { get; private set; }
    public Guid ChangedBy { get; private set; }
    public DateTime ChangedAt { get; private set; }
    public string Reason { get; private set; }
    public string Action { get; private set; } // "updated", "created", "rollback"
    public int NewVersion { get; private set; }

    // Maker-checker fields
    public ConfigChangeApprovalStatus ApprovalStatus { get; private set; }
    public Guid? ApprovedBy { get; private set; }
    public DateTime? ApprovedAt { get; private set; }

    private SystemConfigurationHistory()
    {
        Key = string.Empty;
        Reason = string.Empty;
        Action = string.Empty;
    }

    public SystemConfigurationHistory(
        string key,
        string? oldValueMasked,
        string? newValueMasked,
        Guid changedBy,
        string reason,
        string action,
        int newVersion,
        ConfigChangeApprovalStatus approvalStatus = ConfigChangeApprovalStatus.NotRequired)
    {
        Id = Guid.NewGuid();
        Key = key;
        OldValueMasked = oldValueMasked;
        NewValueMasked = newValueMasked;
        ChangedBy = changedBy;
        ChangedAt = DateTime.UtcNow;
        Reason = reason;
        Action = action;
        NewVersion = newVersion;
        ApprovalStatus = approvalStatus;
    }

    /// <summary>
    /// Records the approval/rejection of a pending Tier 2/3 config change.
    /// </summary>
    public void RecordApproval(Guid approvedBy, ConfigChangeApprovalStatus status)
    {
        ApprovalStatus = status;
        ApprovedBy = approvedBy;
        ApprovedAt = DateTime.UtcNow;
    }
}

/// <summary>
/// Approval status for a configuration change in the history log.
/// </summary>
public enum ConfigChangeApprovalStatus
{
    NotRequired = 0,
    Pending = 1,
    Approved = 2,
    Rejected = 3
}
