namespace PayGuard.AdminApi.Authorization;

/// <summary>
/// Permission constants for admin authorization.
/// Format: {Entity}.{Action}
/// These are checked by <see cref="RequirePermissionAttribute"/> and matched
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

    // Transactions
    public const string TransactionsView = "Transactions.View";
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

    // Wallet
    public const string WalletFreeze = "Wallet.Freeze";
    public const string WalletUnfreeze = "Wallet.Unfreeze";
    public const string WalletClose = "Wallet.Close";

    // Audit
    public const string AuditView = "Audit.View";

    // Config
    public const string ConfigView = "Config.View";
    public const string ConfigEdit = "Config.Edit";

    // Notifications
    public const string NotificationBroadcast = "Notification.Broadcast";

    // Reports
    public const string ReportsView = "Reports.View";
}
