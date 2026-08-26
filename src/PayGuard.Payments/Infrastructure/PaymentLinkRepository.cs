using Microsoft.EntityFrameworkCore;
using PayGuard.Payments.Application;
using PayGuard.Payments.Domain;

namespace PayGuard.Payments.Infrastructure;

public class PaymentLinkRepository : IPaymentLinkRepository
{
    private readonly PaymentDbContext _context;

    public PaymentLinkRepository(PaymentDbContext context)
    {
        _context = context;
    }

    public async Task<PaymentLink?> GetByIdAsync(Guid id) =>
        await _context.PaymentLinks.FirstOrDefaultAsync(p => p.Id == id);

    public async Task<PaymentLink?> GetByTokenAsync(string token) =>
        await _context.PaymentLinks.FirstOrDefaultAsync(p => p.Token == token);

    public async Task<IReadOnlyList<PaymentLink>> GetBySellerAsync(Guid sellerUserId, PaymentLinkStatus? status = null)
    {
        var query = _context.PaymentLinks.Where(p => p.SellerUserId == sellerUserId);

        if (status.HasValue)
            query = query.Where(p => p.Status == status.Value);

        return await query
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync();
    }

    public async Task<(IReadOnlyList<PaymentLink> Items, int TotalCount)> GetAllAsync(int page, int pageSize)
    {
        var query = _context.PaymentLinks.OrderByDescending(p => p.CreatedAt);
        var total = await query.CountAsync();
        var items = await query.Skip((Math.Max(page, 1) - 1) * pageSize).Take(pageSize).ToListAsync();
        return (items, total);
    }

    public async Task<PaymentLink?> GetByTransactionIdAsync(Guid transactionId) =>
        await _context.PaymentLinks.FirstOrDefaultAsync(p => p.TransactionId == transactionId);

    public async Task<Guid?> GetLockedBuyerByTokenAsync(string token) =>
        await _context.PaymentLinks
            .Where(p => p.Token == token)
            .Select(p => p.LockedBuyerId)
            .FirstOrDefaultAsync();

    public async Task<IReadOnlyList<PaymentLink>> GetExpiredLinksAsync() =>
        await _context.PaymentLinks
            .Where(p => p.Status == PaymentLinkStatus.Active && p.ExpiresAt <= DateTime.UtcNow)
            .ToListAsync();

    public async Task AddAsync(PaymentLink link)
    {
        await _context.PaymentLinks.AddAsync(link);
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Detach the failed entity so a retry from PaymentLinkService (fresh
            // token + nonce) doesn't double-insert the tracked failed instance.
            _context.Entry(link).State = EntityState.Detached;
            throw;
        }
    }

    public async Task UpdateAsync(PaymentLink link)
    {
        _context.PaymentLinks.Update(link);
        await _context.SaveChangesAsync();
    }

    public async Task<int> GetViewCountAsync(Guid id)
    {
        var link = await _context.PaymentLinks
            .Where(p => p.Id == id)
            .Select(p => p.ViewCount)
            .FirstOrDefaultAsync();
        return link;
    }

    public async Task<int> GetConversionCountAsync(Guid sellerUserId) =>
        await _context.PaymentLinks
            .CountAsync(p => p.SellerUserId == sellerUserId && p.Status == PaymentLinkStatus.Used);

    public async Task<decimal> GetTotalVolumeAsync(Guid sellerUserId) =>
        await _context.PaymentLinks
            .Where(p => p.SellerUserId == sellerUserId && p.Status == PaymentLinkStatus.Used)
            .SumAsync(p => p.EscrowAmount);

    public async Task<decimal> GetTotalFeesAsync(Guid sellerUserId) =>
        await _context.PaymentLinks
            .Where(p => p.SellerUserId == sellerUserId && p.Status == PaymentLinkStatus.Used)
            .SumAsync(p => p.TotalFee);
}
