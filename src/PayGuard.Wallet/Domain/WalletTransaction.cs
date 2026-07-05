using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;

namespace PayGuard.Wallet.Domain;

public class WalletTransaction : BaseEntity
{
    public Guid WalletId { get; private set; }
    public WalletTransactionType Type { get; private set; }
    public decimal Amount { get; private set; }
    public decimal BalanceBefore { get; private set; }
    public decimal BalanceAfter { get; private set; }
    public string Reference { get; private set; }
    public string? Description { get; private set; }

    private WalletTransaction()
    {
        Reference = string.Empty;
    }

    public WalletTransaction(
        Guid walletId,
        WalletTransactionType type,
        decimal amount,
        decimal balanceAfter,
        string reference,
        string? description = null)
    {
        WalletId = walletId;
        Type = type;
        Amount = amount;
        BalanceBefore = balanceAfter - (type == WalletTransactionType.Credit ? amount : -amount);
        BalanceAfter = balanceAfter;
        Reference = reference;
        Description = description;
    }
}
