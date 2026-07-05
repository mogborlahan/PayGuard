namespace PayGuard.Shared.Constants;

/// <summary>
/// Fine-grained action scopes used for authorization.
/// These are embedded as space-separated values in the JWT <c>scope</c> claim
/// and checked by <c>[RequireScope]</c> attributes on controller actions.
/// </summary>
public static class Scopes
{
    // ── Escrow Scopes ──────────────────────────────────────────────────────
    public const string EscrowCreate        = "escrow:create";
    public const string EscrowFund          = "escrow:fund";
    public const string EscrowStartDelivery = "escrow:start-delivery";
    public const string EscrowConfirmDelivery = "escrow:confirm-delivery";
    public const string EscrowRelease       = "escrow:release";
    public const string EscrowCancel        = "escrow:cancel";
    public const string EscrowDispute       = "escrow:dispute";
    public const string EscrowRefund        = "escrow:refund";
    public const string EscrowAutoRelease  = "escrow:auto-release";

    // ── Wallet Scopes ──────────────────────────────────────────────────────
    public const string WalletTransfer      = "wallet:transfer";
    public const string WalletWithdraw      = "wallet:withdraw";

    // ── Notifications Scopes ───────────────────────────────────────────────
    public const string NotificationsRead   = "notifications:read";

    // ── Virtual Account Scopes ────────────────────────────────────────────
    public const string VirtualAccountAssign = "virtual-account:assign";
    public const string VirtualAccountManage = "virtual-account:manage";
}
