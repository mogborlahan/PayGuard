namespace PayGuard.Wallet.Application;

public record WalletResult(
    Guid Id,
    decimal Balance,
    string Currency,
    string Status,
    DateTime CreatedAt);

public record WalletTransactionResult(
    Guid Id,
    string Type,
    decimal Amount,
    decimal BalanceBefore,
    decimal BalanceAfter,
    string Reference,
    string? Description,
    DateTime CreatedAt);

public record CreditWalletCommand(
    Guid UserId,
    decimal Amount,
    string Currency,
    string Reference,
    string? Description);

public record DebitWalletCommand(
    Guid UserId,
    decimal Amount,
    string Currency,
    string Reference,
    string? Description);

public record TransferCommand(
    Guid FromUserId,
    Guid ToUserId,
    decimal Amount,
    string Currency,
    string? Description);

public record WithdrawCommand(
    Guid UserId,
    decimal Amount,
    string Currency,
    string? Description);
