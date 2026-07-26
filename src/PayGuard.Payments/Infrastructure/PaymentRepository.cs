using Microsoft.EntityFrameworkCore;
using PayGuard.Payments.Application;
using PayGuard.Payments.Domain;

namespace PayGuard.Payments.Infrastructure;

public class PaymentRepository : IPaymentRepository
{
    private readonly PaymentDbContext _context;

    public PaymentRepository(PaymentDbContext context)
    {
        _context = context;
    }

    public async Task<Payment?> GetByIdAsync(Guid id) =>
        await _context.Payments.FirstOrDefaultAsync(p => p.Id == id);

    public async Task<Payment?> GetByTransactionAsync(Guid transactionId) =>
        await _context.Payments
            .Where(p => p.TransactionId == transactionId)
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync();

    public async Task<Payment?> GetByReferenceAsync(string reference) =>
        await _context.Payments.FirstOrDefaultAsync(p => p.PaystackReference == reference);

    public async Task<IReadOnlyList<Payment>> GetAllAsync(int skip, int take, PaymentStatus? status, string? search)
    {
        var query = _context.Payments.AsQueryable();

        if (status is not null)
            query = query.Where(p => p.Status == status);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var normalizedSearch = search.Trim();
            query = Guid.TryParse(normalizedSearch, out var parsedId)
                ? query.Where(p => p.Id == parsedId || p.TransactionId == parsedId || p.UserId == parsedId)
                : query.Where(p => p.PaystackReference != null && p.PaystackReference.Contains(normalizedSearch));
        }

        return await query
            .OrderByDescending(p => p.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync();
    }

    public async Task<IReadOnlyList<Payment>> GetPendingInitializedPaymentsAsync(DateTime olderThan, DateTime lastActivityBefore) =>
        await _context.Payments
            .Where(p => p.Status == PaymentStatus.Pending)
            .Where(p => p.PaystackReference != null)
            .Where(p => p.CreatedAt <= olderThan)
            .Where(p => p.UpdatedAt <= lastActivityBefore)
            .OrderBy(p => p.CreatedAt)
            .ToListAsync();

    public async Task AddAsync(Payment payment)
    {
        await _context.Payments.AddAsync(payment);
        await _context.SaveChangesAsync();
    }

    public async Task UpdateAsync(Payment payment)
    {
        _context.Payments.Update(payment);
        await _context.SaveChangesAsync();
    }

    // ── Virtual Accounts ────────────────────────────────────────────────

    public async Task<VirtualAccount?> GetVirtualAccountByUserIdAsync(Guid userId) =>
        await _context.VirtualAccounts
            .Where(v => v.UserId == userId)
            .OrderByDescending(v => v.AssignedAt)
            .FirstOrDefaultAsync();

    public async Task<VirtualAccount?> GetVirtualAccountByCustomerCodeAsync(string customerCode) =>
        await _context.VirtualAccounts
            .FirstOrDefaultAsync(v => v.CustomerCode == customerCode);

    public async Task<IReadOnlyList<VirtualAccount>> GetAllVirtualAccountsAsync(bool? activeOnly = null)
    {
        var query = _context.VirtualAccounts.AsQueryable();

        if (activeOnly.HasValue)
            query = query.Where(v => v.IsActive == activeOnly.Value);

        return await query
            .OrderByDescending(v => v.AssignedAt)
            .ToListAsync();
    }

    public async Task AddVirtualAccountAsync(VirtualAccount account)
    {
        await _context.VirtualAccounts.AddAsync(account);
        await _context.SaveChangesAsync();
    }

    public async Task UpdateVirtualAccountAsync(VirtualAccount account)
    {
        _context.VirtualAccounts.Update(account);
        await _context.SaveChangesAsync();
    }

    // ── Payout Accounts ─────────────────────────────────────────────────

    public async Task<PayoutAccount?> GetActivePayoutAccountByUserIdAsync(Guid userId) =>
        await _context.PayoutAccounts
            .Where(p => p.UserId == userId && p.IsActive)
            .OrderByDescending(p => p.CreatedAt)
            .FirstOrDefaultAsync();

    public async Task AddPayoutAccountAsync(PayoutAccount account)
    {
        await _context.PayoutAccounts.AddAsync(account);
        await _context.SaveChangesAsync();
    }

    public async Task UpdatePayoutAccountAsync(PayoutAccount account)
    {
        _context.PayoutAccounts.Update(account);
        await _context.SaveChangesAsync();
    }
}
