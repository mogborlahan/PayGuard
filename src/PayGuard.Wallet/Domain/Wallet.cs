using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;

namespace PayGuard.Wallet.Domain;

public class Wallet : BaseEntity, IAggregateRoot
{
    public Guid UserId { get; private set; }
    public decimal Balance { get; private set; }
    public string Currency { get; private set; }
    public WalletStatus Status { get; private set; }
    public DateTime? FrozenAt { get; private set; }

    private readonly List<WalletTransaction> _transactions = [];
    public IReadOnlyCollection<WalletTransaction> Transactions => _transactions.AsReadOnly();

    private Wallet()
    {
        Currency = string.Empty;
    }

    public Wallet(Guid userId, string currency)
    {
        UserId = userId;
        Balance = 0;
        Currency = currency.ToUpperInvariant();
        Status = WalletStatus.Active;
    }

    public void Credit(decimal amount, string reference, string? description = null)
    {
        Balance += amount;
        UpdatedAt = DateTime.UtcNow;
        _transactions.Add(new WalletTransaction(Id, WalletTransactionType.Credit, amount, Balance, reference, description));
    }

    public void Debit(decimal amount, string reference, string? description = null)
    {
        if (Balance < amount)
            throw new InvalidOperationException("Insufficient funds");

        Balance -= amount;
        UpdatedAt = DateTime.UtcNow;
        _transactions.Add(new WalletTransaction(Id, WalletTransactionType.Debit, amount, Balance, reference, description));
    }

    public void Freeze()
    {
        Status = WalletStatus.Frozen;
        FrozenAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    public void Unfreeze()
    {
        Status = WalletStatus.Active;
        UpdatedAt = DateTime.UtcNow;
    }

    public void Close()
    {
        if (Balance > 0)
            throw new InvalidOperationException("Cannot close wallet with positive balance");

        Status = WalletStatus.Closed;
        UpdatedAt = DateTime.UtcNow;
    }
}
