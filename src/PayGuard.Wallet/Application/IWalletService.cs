using PayGuard.Shared.Extensions;

namespace PayGuard.Wallet.Application;

/// <summary>Wallet information including current balance, currency, and status.</summary>
public record WalletResult(
    Guid Id,
    decimal Balance,
    string Currency,
    string Status,
    DateTime CreatedAt);

/// <summary>A single wallet transaction with balance before/after tracking.</summary>
public record WalletTransactionResult(
    Guid Id,
    string Type,
    decimal Amount,
    decimal BalanceBefore,
    decimal BalanceAfter,
    string Reference,
    string? Description,
    DateTime CreatedAt);

/// <summary>Command to credit (add funds to) a user's wallet.</summary>
public record CreditWalletCommand(
    Guid UserId,
    decimal Amount,
    string Currency,
    string Reference,
    string? Description);

/// <summary>Command to debit (withdraw funds from) a user's wallet.</summary>
public record DebitWalletCommand(
    Guid UserId,
    decimal Amount,
    string Currency,
    string Reference,
    string? Description);

/// <summary>Command to transfer funds from one user's wallet to another.</summary>
public record TransferCommand(
    Guid FromUserId,
    Guid ToUserId,
    decimal Amount,
    string Currency,
    string? Description);

/// <summary>Command to initiate a withdrawal from a user's wallet.</summary>
public record WithdrawCommand(
    Guid UserId,
    decimal Amount,
    string Currency,
    string? Description);

/// <summary>Service for wallet balance management and transactions.</summary>
public interface IWalletService
{
    Task<Result<WalletResult>> GetWalletAsync(Guid userId);
    /// <summary>Ensures a wallet exists for the given user, creating one with zero balance if needed.</summary>
    Task<Result> EnsureWalletExistsAsync(Guid userId, string currency);
    Task<Result<WalletResult>> CreditAsync(CreditWalletCommand command);
    Task<Result<WalletResult>> DebitAsync(DebitWalletCommand command);
    Task<Result<WalletResult>> TransferAsync(TransferCommand command);
    Task<Result<WalletResult>> WithdrawAsync(WithdrawCommand command);
    Task<Result<IReadOnlyList<WalletTransactionResult>>> GetTransactionsAsync(Guid userId, int page = 1, int pageSize = 20);

    /// <summary>Freezes a user's wallet, preventing debits and transfers.</summary>
    Task<Result<WalletResult>> FreezeWalletAsync(Guid userId);

    /// <summary>Unfreezes a previously frozen wallet, restoring normal operation.</summary>
    Task<Result<WalletResult>> UnfreezeWalletAsync(Guid userId);
}
