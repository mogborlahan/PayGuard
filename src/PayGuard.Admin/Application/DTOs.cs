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
    DateTime Timestamp);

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
    long AuditLogs);
