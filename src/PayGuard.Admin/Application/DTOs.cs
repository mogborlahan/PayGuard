namespace PayGuard.Admin.Application;

public record AuditLogResult(
    Guid Id,
    Guid AdminId,
    string Action,
    string EntityType,
    string EntityId,
    string? Details,
    DateTime CreatedAt,
    string? ActorName = null,
    string? ActorType = null);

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
    string? Reason,
    Guid UpdatedBy)
{
    public int ExpectedVersion { get; init; } = 1;
    public int Tier { get; init; } = 1;
    public bool IsSecret { get; init; } = false;
}

public record LogAdminActionCommand(
    Guid AdminId,
    string Action,
    string EntityType,
    string EntityId,
    string? Details);

public record CreateAdminRequest(
    string Email,
    string Role,
    string? FirstName = null,
    string? LastName = null,
    string? PhoneNumber = null);

public record CreateAdminResult
{
    public Guid UserId { get; init; }
    public string Email { get; init; } = string.Empty;
    public string Role { get; init; } = string.Empty;
    public string TemporaryPassword { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
}

public record DashboardMetricsResult(
    long TotalUsers,
    long ActiveUsers,
    long TotalTransactions,
    long CompletedTransactions,
    long ActiveDisputes,
    long PendingKycReviews,
    long TotalPayments,
    long SuccessfulPayments,
    decimal TotalEscrowVolume,
    decimal CompletedEscrowVolume,
    decimal PlatformRevenue,
    DateTime Timestamp,
    double AverageSettlementVelocityHours = 0,
    decimal TotalTelephonyCost = 0,
    decimal MonthlyTelephonyCost = 0,
    int TotalTelephonyCalls = 0,
    decimal AverageCostPerCall = 0,
    long PendingPayouts = 0,
    decimal PendingPayoutVolume = 0,
    decimal PendingEscrowVolume = 0,
    // Live sessions with Status = Active. Counts ALL user types (admin sessions
    // included) — an ops/security metric, not a user-count metric.
    long ActiveSessions = 0);

/// <summary>
/// A single row in the admin Sessions view — the user's session with the active
/// role it was minted for (the same ActiveRole that token refresh preserves),
/// device/IP context, and lifecycle timestamps.
/// </summary>
public record UserSessionAdminResult(
    Guid Id,
    Guid UserId,
    string Email,
    string Name,
    string? ActiveRole,
    string Status,
    string? DeviceLabel,
    string? IpAddress,
    DateTime CreatedAt,
    DateTime LastActivityAt,
    DateTime? IdleExpiresAt,
    DateTime? AbsoluteExpiresAt,
    DateTime? RevokedAt,
    string? RevokedBy,
    string? RevocationReason,
    int RefreshTokenVersion,
    bool CurrentJtiLegacy = false);

public record DashboardTrendPoint(
    DateTime Date,
    long Transactions,
    decimal Volume,
    long NewUsers,
    long Disputes);

public record DashboardTrendResult(
    string Period,
    IReadOnlyList<DashboardTrendPoint> Data);

public record SlaStatusResult(
    long KycPendingCount,
    long KycBreachedCount,
    long DisputeOpenCount,
    long DisputeBreachedCount,
    SlaConfigResult KyConfig,
    SlaConfigResult DisputeConfig);

public record SlaConfigResult(
    int TargetHours,
    int BreachedCount,
    double ComplianceRate);

public record SidebarCountsResult(
    long Users,
    long Transactions,
    long Escrows,
    long PaymentLinks,
    long Disputes,
    long KycPending,
    long AuditLogs,
    long KybThreshold = 0);

// ── Maker-Checker (§9.2) ────────────────────────────────────────────

public record ApprovalRequestResult(
    Guid Id,
    string RequestType,
    Guid? TransactionId,
    decimal Amount,
    Guid RequestedBy,
    string Status,
    Guid? ReviewedBy,
    DateTime? ReviewedAt,
    string? Reason,
    string? RejectionReason,
    DateTime CreatedAt,
    // Structured intent for Tier 2/3 config changes (null for transaction approvals
    // and for requests created before the columns existed).
    string? ConfigKey = null,
    string? ProposedValue = null,
    // Set on the approve response for config changes, describing what was actually applied
    // (null when nothing was written — the checkers' UI reads this to avoid claiming success).
    string? AppliedMessage = null);

public record CreateApprovalRequestCommand(
    string RequestType,
    Guid? TransactionId,
    decimal Amount,
    Guid RequestedBy,
    string? Reason);

public record ReviewApprovalCommand(
    Guid ApprovalId,
    Guid ReviewerId,
    string Action, // "approve" or "reject"
    string? RejectionReason);

public record RejectApprovalRequest(string Reason);

// ── Configuration Governance (§13) ──────────────────────────────────

public record ConfigHistoryResult(
    Guid Id,
    string Key,
    string? OldValueMasked,
    string? NewValueMasked,
    Guid ChangedBy,
    DateTime ChangedAt,
    string Reason,
    string Action,
    string ApprovalStatus,
    Guid? ApprovedBy,
    DateTime? ApprovedAt,
    int NewVersion);

public record SetConfigApiRequest(
    string Value,
    string? Reason,
    int? ExpectedVersion,
    int? Tier,
    bool? IsSecret);

public record RollbackConfigRequest(
    int TargetVersion,
    string Reason);

public record SetRoutingModeRequest(string Mode);

public record ToggleKillSwitchRequest(
    bool Active,
    string? Reason);

// ── Delivery & Return Stats ────────────────────────────────────────

public record DeliveryStatsResult(
    long ActiveDeliveries,
    long FlaggedDeliveries,
    long OverdueDeliveries,
    long ActiveReturns,
    long OverdueReturns,
    long TotalRiders,
    bool HasData);

// ── Growth KYB Threshold Sellers ───────────────────────────────────

/// <summary>
/// A seller who has hit the 20M monthly volume threshold without completing KYB.
/// </summary>
public record KybThresholdSellerResult(
    Guid UserId,
    string FirstName,
    string LastName,
    string Email,
    decimal MonthlyVolume,
    int TransactionCount,
    DateTime LastTransactionDate);

// ── KYC Optimization Stats ────────────────────────────────────────────

public record KycOptimizationStatsResult(
    long TotalNinVerified,
    long NinOptimizedCount,
    double NinOptimizedPercent,
    long TotalBvnVerified,
    long BvnOptimizedCount,
    double BvnOptimizedPercent,
    long TotalFaceMatched,
    bool HasData);
