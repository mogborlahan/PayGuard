using Microsoft.EntityFrameworkCore;
using PayGuard.Wallet.Application;
using PayGuard.Wallet.Domain;

namespace PayGuard.Wallet.Infrastructure;

public class WalletRepository : IWalletRepository
{
    private readonly WalletDbContext _context;

    public WalletRepository(WalletDbContext context)
    {
        _context = context;
    }

    public async Task<Domain.Wallet?> GetByIdAsync(Guid id) =>
        await _context.Wallets
            .Include(w => w.Transactions)
            .FirstOrDefaultAsync(w => w.Id == id);

    public async Task<Domain.Wallet?> GetByUserIdAsync(Guid userId) =>
        await _context.Wallets
            .Include(w => w.Transactions)
            .FirstOrDefaultAsync(w => w.UserId == userId);

    public async Task<IReadOnlyList<Domain.Wallet>> GetByUserIdsAsync(IEnumerable<Guid> userIds) =>
        await _context.Wallets
            .Where(w => userIds.Contains(w.UserId))
            .ToListAsync();

    public async Task AddAsync(Domain.Wallet wallet)
    {
        await _context.Wallets.AddAsync(wallet);
        await _context.SaveChangesAsync();
    }

    public async Task UpdateAsync(Domain.Wallet wallet)
    {
        _context.Wallets.Update(wallet);
        await _context.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<WalletTransaction>> GetTransactionsAsync(Guid walletId, int skip, int take) =>
        await _context.WalletTransactions
            .Where(t => t.WalletId == walletId)
            .OrderByDescending(t => t.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync();
}
