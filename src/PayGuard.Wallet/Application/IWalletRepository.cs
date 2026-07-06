using PayGuard.Wallet.Domain;

namespace PayGuard.Wallet.Application;

public interface IWalletRepository
{
    Task<Domain.Wallet?> GetByIdAsync(Guid id);
    Task<Domain.Wallet?> GetByUserIdAsync(Guid userId);
    Task<IReadOnlyList<Domain.Wallet>> GetByUserIdsAsync(IEnumerable<Guid> userIds);
    Task AddAsync(Domain.Wallet wallet);
    Task UpdateAsync(Domain.Wallet wallet);
    Task<IReadOnlyList<WalletTransaction>> GetTransactionsAsync(Guid walletId, int skip, int take);
}
