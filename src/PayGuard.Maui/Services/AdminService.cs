using System.Net.Http.Json;
using PayGuard.Maui.Models;
using PayGuard.Shared.DTOs;

namespace PayGuard.Maui.Services;

public interface IAdminService
{
    // Dashboard
    Task<DashboardMetricsResult?> GetDashboardAsync();
    Task<IReadOnlyList<DashboardTrendResult>> GetDashboardTrendsAsync(int days = 30);
    Task<SlaStatusResult?> GetDashboardSlaAsync();
    Task<SidebarCountsResult?> GetDashboardSidebarAsync();

    // Users
    Task<AdminPagedResponse<AdminUserDto>?> GetUsersAsync(int page = 1, int pageSize = 50, string? search = null);
    Task<AdminUserDto?> GetUserAsync(Guid id);
    Task<AdminUserDto?> UpdateKycStatusAsync(Guid id, UpdateUserKycStatusRequest request);
    Task<AdminUserDto?> UpdateTrustScoreAsync(Guid id, UpdateUserTrustScoreRequest request);
    Task<AdminUserDto?> AddUserRoleAsync(Guid id, SetUserRoleRequest request);
    Task<bool> RevokeUserTokensAsync(Guid id);
    Task<bool> DisableUserAsync(Guid id, DisableUserRequest request);
    Task<bool> EnableUserAsync(Guid id);

    // Transactions
    Task<AdminPagedResponse<TransactionResult>?> GetTransactionsAsync(int page = 1, int pageSize = 50, string? status = null, string? search = null);
    Task<TransactionDetailResult?> GetTransactionAsync(Guid id);
    Task<TransactionDetailResult?> CancelTransactionAsync(Guid id, CancelTransactionRequest request);
    Task<TransactionDetailResult?> RefundTransactionAsync(Guid id, RefundTransactionRequest request);
    Task<TransactionDetailResult?> ReleaseTransactionAsync(Guid id, ReleaseFundsRequest request);

    // KYC
    Task<IReadOnlyList<KycDocumentResult>> GetPendingKycAsync();
    Task<KycDocumentResult?> ApproveKycAsync(Guid documentId);
    Task<KycDocumentResult?> RejectKycAsync(Guid documentId, ReviewDocumentRequest request);

    // Disputes
    Task<IReadOnlyList<DisputeResult>> GetPendingDisputesAsync();
    Task<DisputeResult?> GetDisputeAsync(Guid id);
    Task<DisputeResult?> ResolveDisputeAsync(Guid id, ResolveDisputeRequest request);
    Task<DisputeResult?> DismissDisputeAsync(Guid id, DismissDisputeRequest request);

    // Audit Logs
    Task<AdminPagedResponse<AuditLogResult>?> GetAuditLogsAsync(int page = 1, int pageSize = 50, string? entityType = null, string? action = null);

    // Config
    Task<IReadOnlyList<ConfigurationResult>> GetConfigurationsAsync();
    Task<ConfigurationResult?> SetConfigurationAsync(string key, SetConfigRequest request);
}

public class AdminService : IAdminService
{
    private readonly ApiClient _api;
    public AdminService(ApiClient api) => _api = api;

    // Dashboard
    public async Task<DashboardMetricsResult?> GetDashboardAsync()
        => await _api.GetAsync<DashboardMetricsResult>("api/admin/dashboard");
    public async Task<IReadOnlyList<DashboardTrendResult>> GetDashboardTrendsAsync(int days = 30)
        => await _api.GetAsync<List<DashboardTrendResult>>($"api/admin/dashboard/trends?days={days}") ?? [];
    public async Task<SlaStatusResult?> GetDashboardSlaAsync()
        => await _api.GetAsync<SlaStatusResult>("api/admin/dashboard/sla");
    public async Task<SidebarCountsResult?> GetDashboardSidebarAsync()
        => await _api.GetAsync<SidebarCountsResult>("api/admin/dashboard/sidebar");

    // Users
    public async Task<AdminPagedResponse<AdminUserDto>?> GetUsersAsync(int page = 1, int pageSize = 50, string? search = null)
    {
        var url = $"api/admin/users?page={page}&pageSize={pageSize}";
        if (!string.IsNullOrEmpty(search)) url += $"&search={Uri.EscapeDataString(search)}";
        return await _api.GetAsync<AdminPagedResponse<AdminUserDto>>(url);
    }
    public async Task<AdminUserDto?> GetUserAsync(Guid id)
        => await _api.GetAsync<AdminUserDto>($"api/admin/users/{id}");
    public async Task<AdminUserDto?> UpdateKycStatusAsync(Guid id, UpdateUserKycStatusRequest request)
        => await _api.PutAsync<AdminUserDto>($"api/admin/users/{id}/kyc-status", request);
    public async Task<AdminUserDto?> UpdateTrustScoreAsync(Guid id, UpdateUserTrustScoreRequest request)
        => await _api.PutAsync<AdminUserDto>($"api/admin/users/{id}/trust-score", request);
    public async Task<AdminUserDto?> AddUserRoleAsync(Guid id, SetUserRoleRequest request)
        => await _api.PostAsync<AdminUserDto>($"api/admin/users/{id}/roles", request);
    public async Task<bool> RevokeUserTokensAsync(Guid id)
    {
        try { await _api.PostAsync($"api/admin/users/{id}/revoke-tokens"); return true; }
        catch { return false; }
    }
    public async Task<bool> DisableUserAsync(Guid id, DisableUserRequest request)
    {
        try { await _api.PostAsync($"api/admin/users/{id}/disable", request); return true; }
        catch { return false; }
    }
    public async Task<bool> EnableUserAsync(Guid id)
    {
        try { await _api.PostAsync($"api/admin/users/{id}/enable"); return true; }
        catch { return false; }
    }

    // Transactions
    public async Task<AdminPagedResponse<TransactionResult>?> GetTransactionsAsync(int page = 1, int pageSize = 50, string? status = null, string? search = null)
    {
        var url = $"api/admin/transactions?page={page}&pageSize={pageSize}";
        if (!string.IsNullOrEmpty(status)) url += $"&status={Uri.EscapeDataString(status)}";
        if (!string.IsNullOrEmpty(search)) url += $"&search={Uri.EscapeDataString(search)}";
        return await _api.GetAsync<AdminPagedResponse<TransactionResult>>(url);
    }
    public async Task<TransactionDetailResult?> GetTransactionAsync(Guid id)
        => await _api.GetAsync<TransactionDetailResult>($"api/admin/transactions/{id}");
    public async Task<TransactionDetailResult?> CancelTransactionAsync(Guid id, CancelTransactionRequest request)
        => await _api.PostAsync<TransactionDetailResult>($"api/admin/transactions/{id}/cancel", request);
    public async Task<TransactionDetailResult?> RefundTransactionAsync(Guid id, RefundTransactionRequest request)
        => await _api.PostAsync<TransactionDetailResult>($"api/admin/transactions/{id}/refund", request);
    public async Task<TransactionDetailResult?> ReleaseTransactionAsync(Guid id, ReleaseFundsRequest request)
        => await _api.PostAsync<TransactionDetailResult>($"api/admin/transactions/{id}/release", request);

    // KYC
    public async Task<IReadOnlyList<KycDocumentResult>> GetPendingKycAsync()
        => await _api.GetAsync<List<KycDocumentResult>>("api/admin/kyc/pending") ?? [];
    public async Task<KycDocumentResult?> ApproveKycAsync(Guid documentId)
        => await _api.PostAsync<KycDocumentResult>($"api/admin/kyc/{documentId}/approve");
    public async Task<KycDocumentResult?> RejectKycAsync(Guid documentId, ReviewDocumentRequest request)
        => await _api.PostAsync<KycDocumentResult>($"api/admin/kyc/{documentId}/reject", request);

    // Disputes
    public async Task<IReadOnlyList<DisputeResult>> GetPendingDisputesAsync()
        => await _api.GetAsync<List<DisputeResult>>("api/admin/disputes/pending") ?? [];
    public async Task<DisputeResult?> GetDisputeAsync(Guid id)
        => await _api.GetAsync<DisputeResult>($"api/admin/disputes/{id}");
    public async Task<DisputeResult?> ResolveDisputeAsync(Guid id, ResolveDisputeRequest request)
        => await _api.PostAsync<DisputeResult>($"api/admin/disputes/{id}/resolve", request);
    public async Task<DisputeResult?> DismissDisputeAsync(Guid id, DismissDisputeRequest request)
        => await _api.PostAsync<DisputeResult>($"api/admin/disputes/{id}/dismiss", request);

    // Audit Logs
    public async Task<AdminPagedResponse<AuditLogResult>?> GetAuditLogsAsync(int page = 1, int pageSize = 50, string? entityType = null, string? action = null)
    {
        var url = $"api/admin/audit-logs?page={page}&pageSize={pageSize}";
        if (!string.IsNullOrEmpty(entityType)) url += $"&entityType={Uri.EscapeDataString(entityType)}";
        if (!string.IsNullOrEmpty(action)) url += $"&action={Uri.EscapeDataString(action)}";
        return await _api.GetAsync<AdminPagedResponse<AuditLogResult>>(url);
    }

    // Config
    public async Task<IReadOnlyList<ConfigurationResult>> GetConfigurationsAsync()
        => await _api.GetAsync<List<ConfigurationResult>>("api/admin/config") ?? [];
    public async Task<ConfigurationResult?> SetConfigurationAsync(string key, SetConfigRequest request)
        => await _api.PutAsync<ConfigurationResult>($"api/admin/config/{key}", request);
}
