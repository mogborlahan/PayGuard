using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Domain;

/// <summary>
/// Repository interface for escrow transaction persistence operations.
/// </summary>
public interface IEscrowRepository
{
    Task<Transaction?> GetByIdAsync(Guid id);
    Task<Transaction?> GetByReferenceAsync(string reference);
    Task<IReadOnlyList<Transaction>> GetByUserAsync(Guid userId);
    Task<IReadOnlyList<Transaction>> GetByStatusAsync(TransactionStatus status);
    Task<IReadOnlyList<Transaction>> GetAllAsync(int skip, int take, TransactionStatus? status, string? search);
    /// <summary>Returns transactions in the given status that were created before the cutoff date.</summary>
    Task<IReadOnlyList<Transaction>> GetExpiredByStatusAsync(TransactionStatus status, DateTime cutoffDate);
    Task AddAsync(Transaction transaction);
    Task UpdateAsync(Transaction transaction);
    Task<IReadOnlyList<TransactionEvent>> GetEventsAsync(Guid transactionId);

    /// <summary>Returns the number of transactions the user was involved in since the given cutoff.</summary>
    Task<int> GetTransactionCountSinceAsync(Guid userId, DateTime since);

    /// <summary>Returns the average transaction amount for the user across all their transactions.</summary>
    Task<decimal> GetAverageTransactionAmountAsync(Guid userId);
}
