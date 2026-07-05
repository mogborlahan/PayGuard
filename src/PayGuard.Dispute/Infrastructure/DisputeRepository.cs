using Microsoft.EntityFrameworkCore;
using PayGuard.Dispute.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.Dispute.Infrastructure;

using Dispute = PayGuard.Dispute.Domain.Dispute;

public class DisputeRepository : IDisputeRepository
{
    private readonly DisputeDbContext _context;

    public DisputeRepository(DisputeDbContext context)
    {
        _context = context;
    }

    public async Task<Dispute?> GetByIdAsync(Guid id) =>
        await _context.Disputes
            .Include(d => d.Evidence)
            .FirstOrDefaultAsync(d => d.Id == id);

    public async Task<IReadOnlyList<Dispute>> GetByUserAsync(Guid userId) =>
        await _context.Disputes
            .Include(d => d.Evidence)
            .Where(d => d.OpenedBy == userId)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync();

    public async Task<IReadOnlyList<Dispute>> GetByTransactionAsync(Guid transactionId) =>
        await _context.Disputes
            .Include(d => d.Evidence)
            .Where(d => d.TransactionId == transactionId)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync();

    public async Task<IReadOnlyList<Dispute>> GetByStatusAsync(DisputeStatus status) =>
        await _context.Disputes
            .Include(d => d.Evidence)
            .Where(d => d.Status == status)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync();

    public async Task AddAsync(Dispute dispute)
    {
        await _context.Disputes.AddAsync(dispute);
        await _context.SaveChangesAsync();
    }

    public async Task UpdateAsync(Dispute dispute)
    {
        _context.Disputes.Update(dispute);
        await _context.SaveChangesAsync();
    }
}
