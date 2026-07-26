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
    string? AccountNumber);
