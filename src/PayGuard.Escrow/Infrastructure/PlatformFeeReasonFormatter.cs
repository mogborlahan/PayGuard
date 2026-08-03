using PayGuard.Shared.Abstractions;

namespace PayGuard.Escrow.Infrastructure;

/// <summary>
/// Formats the platform-fee ledger reason, including the buyer-fee component when the
/// settlement collected one (payment-link transactions charge a buyer fee + seller fee on
/// the escrow portion; the delivery fee is exempt and passes through to the seller).
/// Single source of truth shared by <see cref="EscrowService"/> and
/// <see cref="TransactionAutoReleaseService"/> so the ledger wording can never drift
/// between the two release paths.
/// </summary>
internal static class PlatformFeeReasonFormatter
{
    public static string Format(SettlementResult settlementResult) =>
        settlementResult.BuyerFeeBps is > 0
            ? $"Platform fee (buyer {settlementResult.BuyerFeeBps} bps + seller {settlementResult.SellerFeeBps} bps)"
            : $"Platform fee ({settlementResult.SellerFeeBps} bps)";
}
