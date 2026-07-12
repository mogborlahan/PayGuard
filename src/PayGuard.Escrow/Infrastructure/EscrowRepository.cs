using Microsoft.EntityFrameworkCore;
using PayGuard.Escrow.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Infrastructure;

public class EscrowRepository
{
    private readonly EscrowDbContext _context;

    public EscrowRepository(EscrowDbContext context)
    {
        _context = context;
    }

    public virtual async Task<Transaction?> GetByIdAsync(Guid id) =>
        await _context.Transactions
            .Include(t => t.Events)
            .FirstOrDefaultAsync(t => t.Id == id);

    public async Task<Transaction?> GetByReferenceAsync(string reference) =>
        await _context.Transactions
            .Include(t => t.Events)
            .FirstOrDefaultAsync(t => t.Reference == reference);

    public virtual async Task<IReadOnlyList<Transaction>> GetByUserAsync(Guid userId) =>
        await _context.Transactions
            .Where(t => t.BuyerId == userId || t.SellerId == userId)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync();

    public async Task<IReadOnlyList<Transaction>> GetByStatusAsync(TransactionStatus status) =>
        await _context.Transactions
            .Where(t => t.Status == status)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync();

    public async Task<IReadOnlyList<Transaction>> GetExpiredByStatusAsync(TransactionStatus status, DateTime cutoffDate) =>
        await _context.Transactions
            .Where(t => t.Status == status && t.CreatedAt <= cutoffDate)
            .OrderBy(t => t.CreatedAt)
            .ToListAsync();

    public virtual async Task<IReadOnlyList<Transaction>> GetAllAsync(int skip, int take, TransactionStatus? status, string? search)
    {
        var query = _context.Transactions
            .Include(t => t.Events)
            .AsQueryable();

        if (status is not null)
            query = query.Where(t => t.Status == status);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var normalizedSearch = search.Trim();
            query = Guid.TryParse(normalizedSearch, out var parsedId)
                ? query.Where(t => t.Id == parsedId || t.BuyerId == parsedId || t.SellerId == parsedId)
                : query.Where(t => t.Reference.Contains(normalizedSearch) || t.Description.Contains(normalizedSearch));
        }

        return await query
            .OrderByDescending(t => t.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync();
    }

    public virtual async Task AddAsync(Transaction transaction)
    {
        await _context.Transactions.AddAsync(transaction);
        await _context.SaveChangesAsync();
    }

    public virtual async Task UpdateAsync(Transaction transaction)
    {
        _context.Transactions.Update(transaction);
        await _context.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<TransactionEvent>> GetEventsAsync(Guid transactionId) =>
        await _context.TransactionEvents
            .Where(e => e.TransactionId == transactionId)
            .OrderBy(e => e.CreatedAt)
            .ToListAsync();

    public virtual async Task<int> GetTransactionCountSinceAsync(Guid userId, DateTime since) =>
        await _context.Transactions
            .CountAsync(t => (t.BuyerId == userId || t.SellerId == userId) && t.CreatedAt >= since);

    public virtual async Task<decimal> GetAverageTransactionAmountAsync(Guid userId)
    {
        var amounts = await _context.Transactions
            .Where(t => t.BuyerId == userId || t.SellerId == userId)
            .Select(t => t.Amount)
            .ToListAsync();

        return amounts.Count > 0 ? amounts.Average() : 0m;
    }

    /// <summary>
    /// Returns transactions that have been flagged by fraud detection.
    /// A transaction is considered flagged when any of its events has
    /// a FraudScore >= 50 (High/Critical risk level).
    /// </summary>
    public virtual async Task<IReadOnlyList<Transaction>> GetFraudFlaggedAsync(
        int skip = 0, int take = 50, int minimumScore = 50)
    {
        // Find transaction IDs that have events with fraud scores >= minimumScore
        var flaggedIds = await _context.TransactionEvents
            .Where(e => e.FraudScore >= minimumScore)
            .Select(e => e.TransactionId)
            .Distinct()
            .Skip(skip)
            .Take(take)
            .ToListAsync();

        if (flaggedIds.Count == 0)
            return [];

        return await _context.Transactions
            .Include(t => t.Events)
            .Where(t => flaggedIds.Contains(t.Id))
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync();
    }

    /// <summary>
    /// Returns the total count of fraud-flagged transactions.
    /// </summary>
    public virtual async Task<int> GetFraudFlaggedCountAsync(int minimumScore = 50)
    {
        var flaggedIds = await _context.TransactionEvents
            .Where(e => e.FraudScore >= minimumScore)
            .Select(e => e.TransactionId)
            .Distinct()
            .CountAsync();

        return flaggedIds;
    }
}
