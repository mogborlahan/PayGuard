using Microsoft.EntityFrameworkCore;
using PayGuard.Dispute.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.Dispute.Infrastructure;

using Dispute = PayGuard.Dispute.Domain.Dispute;

public class DisputeRepository
{
    private readonly DisputeDbContext _context;

    public DisputeRepository(DisputeDbContext context)
    {
        _context = context;
    }

    public async Task<Dispute?> GetByIdAsync(Guid id) =>
        await _context.Disputes
            .Include(d => d.Evidence)
            .Include(d => d.Messages)
            .FirstOrDefaultAsync(d => d.Id == id);

    public async Task<IReadOnlyList<Dispute>> GetByUserAsync(Guid userId) =>
        await _context.Disputes
            .Include(d => d.Evidence)
            .Include(d => d.Messages)
            .Where(d => d.OpenedBy == userId)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync();

    public async Task<IReadOnlyList<Dispute>> GetByTransactionAsync(Guid transactionId) =>
        await _context.Disputes
            .Include(d => d.Evidence)
            .Include(d => d.Messages)
            .Where(d => d.TransactionId == transactionId)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync();

    public async Task<IReadOnlyList<Dispute>> GetByTransactionIdsAsync(IReadOnlyList<Guid> transactionIds)
    {
        if (transactionIds.Count == 0)
            return Array.Empty<Dispute>();

        return await _context.Disputes
            .Include(d => d.Evidence)
            .Include(d => d.Messages)
            .Where(d => transactionIds.Contains(d.TransactionId))
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync();
    }

    public virtual async Task<IReadOnlyList<Dispute>> GetByStatusAsync(DisputeStatus status) =>
        await _context.Disputes
            .Include(d => d.Evidence)
            .Include(d => d.Messages)
            .Where(d => d.Status == status)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync();

    public async Task AddAsync(Dispute dispute)
    {
        await _context.Disputes.AddAsync(dispute);
        await _context.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<DisputeMessage>> GetMessagesAsync(Guid disputeId)
    {
        return await _context.DisputeMessages
            .Where(m => m.DisputeId == disputeId)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync();
    }

    public async Task AddMessageAsync(DisputeMessage message)
    {
        await _context.DisputeMessages.AddAsync(message);
        await _context.SaveChangesAsync();
    }

    public virtual async Task UpdateAsync(Dispute dispute)
    {
        _context.Disputes.Update(dispute);
        await _context.SaveChangesAsync();
    }

    public async Task AddFaultLinkAsync(DisputeFaultLink faultLink)
    {
        await _context.DisputeFaultLinks.AddAsync(faultLink);
        await _context.SaveChangesAsync();
    }

    public async Task<DisputeFaultLink?> GetFaultLinkByDisputeAsync(Guid disputeId) =>
        await _context.DisputeFaultLinks
            .FirstOrDefaultAsync(f => f.DisputeId == disputeId);
}
