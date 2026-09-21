namespace PayGuard.AdminApi.Authorization;

/// <summary>
/// Permission constants for admin authorization.
/// Format: {Entity}.{Action}
/// These are checked by the admin authorization middleware and matched
/// against the permissions granted to each admin role.
/// </summary>
public static class Permissions
{
    // Dashboard
    public const string DashboardView = "Dashboard.View";

    // Users
    public const string UsersView = "Users.View";
    public const string UsersSuspend = "Users.Suspend";
    public const string UsersManageRoles = "Users.ManageRoles";
    public const string UsersRevokeTokens = "Users.RevokeTokens";
    public const string UsersDelete = "Users.Delete";

    // Transactions
    public const string TransactionsView = "Transactions.View";
    public const string TransactionsManage = "Transactions.Manage";

    /// <summary>
    /// Pinging on the buyer's behalf so the auto-release window restarts. Split out of
    /// <see cref="TransactionsManage"/> because that permission also gates ledger-split
    /// configuration, ledger reconciliation and payment-ops retry — capabilities a support
    /// agent has no business holding just to press "still waiting".
    /// </summary>
    public const string TransactionsPing = "Transactions.Ping";
    public const string TransactionsCancel = "Transactions.Cancel";
    public const string TransactionsRefund = "Transactions.Refund";
    public const string TransactionsRelease = "Transactions.Release";

    // KYC
    public const string KycView = "KYC.View";
    public const string KycApprove = "KYC.Approve";
    public const string KycReject = "KYC.Reject";

    // Disputes
    public const string DisputesView = "Disputes.View";
    public const string DisputesResolve = "Disputes.Resolve";
    public const string DisputesDismiss = "Disputes.Dismiss";
    public const string DisputesEscalate = "Disputes.Escalate";

    // Payments
    public const string PaymentsView = "Payments.View";
    public const string VirtualAccountsView = "VirtualAccounts.View";

    // Audit
    public const string AuditView = "Audit.View";

    // Config — SuperAdmin only (legacy names kept for backward compat but unused by new code)
    public const string ConfigView = "Config.View";
    public const string ConfigEdit = "Config.Edit";

    // SystemConfig — granular tier-based permissions, SuperAdmin ONLY (§9.1, §13.1)
    public const string SystemConfigView = "SystemConfig.View";
    public const string SystemConfigEdit = "SystemConfig.Edit";
    public const string SystemConfigTier2Approve = "SystemConfig.Tier2.Approve";
    public const string SystemConfigTier3Approve = "SystemConfig.Tier3.Approve";
    public const string SystemConfigKillSwitch = "SystemConfig.KillSwitch";

    // Notifications
    public const string NotificationBroadcast = "Notification.Broadcast";

    // Reports
    public const string ReportsView = "Reports.View";

    // Maker-Checker (§9.2)
    /// <summary>
    /// Reading the approvals queue. Deliberately separate from <see cref="MakerCheckerApprove"/>:
    /// a partial approver (see the ConfigApprover role) is allowed to *see* everything awaiting
    /// review without being allowed to action the transaction approvals the queue also contains.
    /// </summary>
    public const string MakerCheckerView = "MakerChecker.View";
    public const string MakerCheckerApprove = "MakerChecker.Approve";
    public const string MakerCheckerThreshold = "MakerChecker.Threshold";

    // Delegations (G-2, spec §16/§27.12)
    public const string DelegationsView = "Delegations.View";
    public const string DelegationsRevoke = "Delegations.Revoke";

    // Credential rotation on behalf of a user (T-2, spec §7/§30/§27.12)
    public const string CredentialRotation = "Credentials.RotateOnBehalf";
}
