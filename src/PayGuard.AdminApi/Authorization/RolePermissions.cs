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
            Permissions.UsersView, Permissions.UsersSuspend, Permissions.UsersManageRoles,            Permissions.UsersRevokeTokens, Permissions.UsersDelete,
            Permissions.TransactionsView, Permissions.TransactionsManage, Permissions.TransactionsCancel, Permissions.TransactionsRefund, Permissions.TransactionsRelease,
            Permissions.TransactionsPing,
            Permissions.KycView, Permissions.KycApprove, Permissions.KycReject,
            Permissions.DisputesView, Permissions.DisputesResolve, Permissions.DisputesDismiss, Permissions.DisputesEscalate,
            Permissions.PaymentsView, Permissions.VirtualAccountsView,
            Permissions.AuditView,
            Permissions.ConfigView, Permissions.ConfigEdit,
            Permissions.NotificationBroadcast,
            Permissions.ReportsView,

            // SystemConfig — SuperAdmin ONLY per §9.1, §13.1
            Permissions.SystemConfigView,
            Permissions.SystemConfigEdit,
            Permissions.SystemConfigTier2Approve,
            Permissions.SystemConfigTier3Approve,
            Permissions.SystemConfigKillSwitch,

            // Maker-Checker (§9.2)
            Permissions.MakerCheckerView,
            Permissions.MakerCheckerApprove,
            Permissions.MakerCheckerThreshold,

            // Delegations (G-2)
            Permissions.DelegationsView,
            Permissions.DelegationsRevoke,

            // Credential rotation on behalf of a user (T-2) — sensitive, SuperAdmin only
            Permissions.CredentialRotation,
        },
        ["SupportAgent"] = new HashSet<string>
        {
            Permissions.DashboardView,
            Permissions.UsersView, Permissions.UsersSuspend,
            Permissions.TransactionsView, Permissions.TransactionsCancel,
            Permissions.TransactionsPing,
            Permissions.KycView, Permissions.KycApprove, Permissions.KycReject,
            Permissions.DisputesView, Permissions.DisputesResolve, Permissions.DisputesDismiss, Permissions.DisputesEscalate,
            Permissions.PaymentsView,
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
            Permissions.DelegationsView,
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
        // Least-privilege partial approver: sees the approvals queue and can approve a Tier 2
        // (Sensitive) config change, and nothing else. Deliberately NOT granted
        // SystemConfigTier3Approve (Critical changes stay SuperAdmin-only), NOT
        // MakerCheckerApprove (so it cannot action the transaction approvals — refunds, releases,
        // dispute settlements — that share the queue), and NOT SystemConfigEdit (a checker must not
        // also be a maker: this role approves other people's changes, it cannot propose its own).
        //
        // Before this role existed both approve permissions sat on SuperAdmin alone, so the
        // tier-aware gate in ConfigApprovalGate was correct but unexercisable.
        ["ConfigApprover"] = new HashSet<string>
        {
            Permissions.DashboardView,
            Permissions.SystemConfigView,
            Permissions.MakerCheckerView,
            Permissions.SystemConfigTier2Approve,
        },
        ["Admin"] = new HashSet<string> // Legacy backward-compat role
        {
            Permissions.DashboardView,
            Permissions.UsersView, Permissions.UsersSuspend, Permissions.UsersManageRoles,
            Permissions.TransactionsView, Permissions.TransactionsManage, Permissions.TransactionsCancel, Permissions.TransactionsRefund, Permissions.TransactionsRelease,
            Permissions.TransactionsPing,
            Permissions.KycView, Permissions.KycApprove, Permissions.KycReject,
            Permissions.DisputesView, Permissions.DisputesResolve, Permissions.DisputesDismiss, Permissions.DisputesEscalate,
            Permissions.PaymentsView,
            Permissions.AuditView,
            Permissions.DelegationsView,
            Permissions.DelegationsRevoke,
            // NOTE: ConfigView/ConfigEdit intentionally removed per §9.1.
            // Only SuperAdmin can view or edit system configuration.
        },
    };

    /// <summary>
    /// Roles that may be granted through the team-management endpoints — exactly the roles this
    /// model defines, so the two cannot drift. The endpoints used to validate against their own
    /// hardcoded lists, which offered "ComplianceOfficer" (a role nothing seeds and nothing
    /// grants permissions to) and omitted FraudAnalyst entirely.
    /// </summary>
    public static IReadOnlyList<string> AssignableRoles { get; } =
        RolePermissionMap.Keys.OrderBy(r => r, StringComparer.Ordinal).ToArray();

    /// <summary>
    /// Resolves a caller-supplied role name to the canonical spelling this model (and the
    /// seeded Identity roles) use. Returns false for anything not in the model, so a role
    /// invention cannot be handed out.
    /// </summary>
    public static bool TryGetCanonicalRole(string? role, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(role))
            return false;

        var match = AssignableRoles.FirstOrDefault(
            r => r.Equals(role.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match is null)
            return false;

        canonical = match;
        return true;
    }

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
