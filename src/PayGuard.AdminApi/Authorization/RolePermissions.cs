namespace PayGuard.AdminApi.Authorization;

/// <summary>
/// Maps admin roles to their granted permissions.
/// Each role receives only the permissions required for its responsibilities.
/// </summary>
public static class RolePermissions
{
    private static readonly Dictionary<string, HashSet<string>> RolePermissionMap = new()
    {
        ["SuperAdmin"] = new HashSet<string>
        {
            Permissions.DashboardView,
            Permissions.UsersView, Permissions.UsersSuspend, Permissions.UsersManageRoles, Permissions.UsersRevokeTokens,
            Permissions.TransactionsView, Permissions.TransactionsCancel, Permissions.TransactionsRefund, Permissions.TransactionsRelease,
            Permissions.KycView, Permissions.KycApprove, Permissions.KycReject,
            Permissions.DisputesView, Permissions.DisputesResolve, Permissions.DisputesDismiss, Permissions.DisputesEscalate,
            Permissions.PaymentsView, Permissions.VirtualAccountsView,
            Permissions.WalletFreeze, Permissions.WalletUnfreeze, Permissions.WalletClose,
            Permissions.AuditView,
            Permissions.ConfigView, Permissions.ConfigEdit,
            Permissions.NotificationBroadcast,
            Permissions.ReportsView,
        },
        ["SupportAgent"] = new HashSet<string>
        {
            Permissions.DashboardView,
            Permissions.UsersView, Permissions.UsersSuspend,
            Permissions.TransactionsView, Permissions.TransactionsCancel,
            Permissions.KycView, Permissions.KycApprove, Permissions.KycReject,
            Permissions.DisputesView, Permissions.DisputesResolve, Permissions.DisputesDismiss, Permissions.DisputesEscalate,
            Permissions.PaymentsView,
            Permissions.WalletFreeze, Permissions.WalletUnfreeze,
            Permissions.ReportsView,
        },
        ["FraudAnalyst"] = new HashSet<string>
        {
            Permissions.DashboardView,
            Permissions.UsersView,
            Permissions.TransactionsView, Permissions.TransactionsCancel, Permissions.TransactionsRelease,
            Permissions.PaymentsView,
            Permissions.ReportsView,
        },
        ["Auditor"] = new HashSet<string>
        {
            Permissions.DashboardView,
            Permissions.UsersView,
            Permissions.TransactionsView,
            Permissions.PaymentsView,
            Permissions.AuditView,
            Permissions.ReportsView,
        },
        ["Viewer"] = new HashSet<string>
        {
            Permissions.DashboardView,
            Permissions.UsersView,
            Permissions.TransactionsView,
            Permissions.KycView,
            Permissions.DisputesView,
            Permissions.PaymentsView,
            Permissions.AuditView,
            Permissions.ConfigView,
            Permissions.ReportsView,
        },
        ["Admin"] = new HashSet<string> // Legacy backward-compat role
        {
            Permissions.DashboardView,
            Permissions.UsersView, Permissions.UsersSuspend, Permissions.UsersManageRoles,
            Permissions.TransactionsView, Permissions.TransactionsCancel, Permissions.TransactionsRefund, Permissions.TransactionsRelease,
            Permissions.KycView, Permissions.KycApprove, Permissions.KycReject,
            Permissions.DisputesView, Permissions.DisputesResolve, Permissions.DisputesDismiss, Permissions.DisputesEscalate,
            Permissions.PaymentsView,
            Permissions.WalletFreeze, Permissions.WalletUnfreeze, Permissions.WalletClose,
            Permissions.AuditView,
            Permissions.ConfigView, Permissions.ConfigEdit,
        },
    };

    /// <summary>
    /// Returns the set of permissions granted to the given role.
    /// Returns an empty set for unknown roles.
    /// </summary>
    public static IReadOnlySet<string> GetPermissions(string role)
    {
        return RolePermissionMap.TryGetValue(role, out var permissions)
            ? permissions
            : new HashSet<string>();
    }

    /// <summary>
    /// Returns true if the given role has the specified permission.
    /// </summary>
    public static bool HasPermission(string role, string permission)
    {
        return RolePermissionMap.TryGetValue(role, out var permissions)
            && permissions.Contains(permission);
    }

    /// <summary>
    /// Returns all roles that have the specified permission.
    /// </summary>
    public static IReadOnlyList<string> GetRolesWithPermission(string permission)
    {
        return RolePermissionMap
            .Where(kvp => kvp.Value.Contains(permission))
            .Select(kvp => kvp.Key)
            .ToList();
    }
}
