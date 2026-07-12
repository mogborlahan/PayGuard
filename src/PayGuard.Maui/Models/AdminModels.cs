namespace PayGuard.Maui.Models;

// Dashboard DTOs
public record DashboardMetricsResult(
    long TotalUsers, long ActiveUsers, long TotalTransactions,
    long CompletedTransactions, long ActiveDisputes, long PendingKycReviews,
    long TotalPayments, long SuccessfulPayments,
    decimal TotalEscrowVolume, decimal CompletedEscrowVolume,
    decimal PlatformRevenue, DateTime Timestamp);

public record DashboardTrendPoint(
    DateTime Date, long Transactions, decimal Volume, long NewUsers, long Disputes);

public record DashboardTrendResult(
    string Period, IReadOnlyList<DashboardTrendPoint> Data);

public record SlaStatusResult(
    long KycPendingCount, long KycBreachedCount,
    long DisputeOpenCount, long DisputeBreachedCount,
    SlaConfigResult KyConfig, SlaConfigResult DisputeConfig);

public record SlaConfigResult(
    int TargetHours, int BreachedCount, double ComplianceRate);

public record SidebarCountsResult(
    long Users, long Transactions, long Escrows,
    long PaymentLinks, long Disputes, long KycPending, long AuditLogs);

// Admin User DTOs (mirrors PayGuard.Shared.DTOs.AdminUserDto)
// Note: AdminUserDto is already in PayGuard.Shared.DTOs so we reference it directly

// Admin Paged Response (mirrors PayGuard.Shared.DTOs.AdminPagedResponse<T>)
// Note: AdminPagedResponse<T> is already in PayGuard.Shared.DTOs

// Audit Log
public record AuditLogResult(
    Guid Id, Guid AdminId, string Action, string EntityType,
    string EntityId, string? Details, DateTime CreatedAt);

// Configuration
public record ConfigurationResult(
    Guid Id, string Key, string Value, string? Description,
    DateTime UpdatedAt, Guid? UpdatedBy);

// Wallet admin DTOs (reuse WalletResult from ApiModels.cs)
// Transaction detail DTOs (reuse from ApiModels.cs)
// Dispute DTOs (reuse from ApiModels.cs)
// KYC DTOs (reuse from ApiModels.cs)
