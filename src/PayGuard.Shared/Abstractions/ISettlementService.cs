using PayGuard.Shared.Extensions;

namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Abstraction for initiating payouts to users' bank accounts.
/// Decouples EscrowService from the Payments module's TransferService.
/// Implements the settlement mechanism described in §4 of the hardening spec.
/// </summary>
public interface ISettlementService
{
    /// <summary>
    /// Initiates a payout transfer to the specified user's active payout account.
    /// Returns the transfer reference on success, or a failure message.
    /// </summary>
    Task<Result<SettlementResult>> InitiatePayoutAsync(
        Guid userId,
        decimal amountKobo,
        string currency,
        string transactionReference);

    /// <summary>
    /// Initiates the seller's payout on escrow release, applying the config-driven
    /// seller platform fee so the actual payout matches the <c>SellerPayout</c> quoted
    /// on the linked payment link at creation.
    /// The fee rate is resolved from the linked payment link's snapshotted
    /// <c>SellerFeeBps</c> first; when the transaction has no payment link it falls back
    /// to the live <c>SELLER_FEE_BPS</c> config registry key (100 bps = 1% default).
    /// When a payment link is linked, the fee is charged on the <b>escrow amount only</b>
    /// (the delivery fee is exempt and passes through 100% to the seller), and the
    /// snapshotted buyer fee is collected alongside — so the actual payout equals
    /// <c>SellerPayout</c> and the platform collects buyer fee + seller fee.
    /// The returned <see cref="SettlementResult"/> carries the deducted fees
    /// (<see cref="SettlementResult.FeeKobo"/> = total platform fee,
    /// <see cref="SettlementResult.BuyerFeeKobo"/> / <see cref="SettlementResult.SellerFeeBps"/>
    /// / <see cref="SettlementResult.BuyerFeeBps"/>) so the caller can record the
    /// platform <c>Fee</c> ledger entry.
    /// </summary>
    Task<Result<SettlementResult>> InitiateSellerPayoutAsync(
        Guid sellerId,
        Guid transactionId,
        decimal grossAmountKobo,
        string currency,
        string transactionReference);

    /// <summary>
    /// Verifies the status of a previously initiated transfer.
    /// </summary>
    Task<Result<SettlementResult>> VerifyTransferAsync(string transferReference);
}

/// <summary>
/// Result of a settlement/payout operation.
/// </summary>
public record SettlementResult(
    string TransferReference,
    string Status,
    string Amount,
    string Currency,
    string? BankName,
    string? AccountNumber,
    long? FeeKobo = null,
    int? SellerFeeBps = null,
    long? BuyerFeeKobo = null,
    int? BuyerFeeBps = null);
