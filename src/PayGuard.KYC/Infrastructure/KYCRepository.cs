using Microsoft.EntityFrameworkCore;
using PayGuard.KYC.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.KYC.Infrastructure;

public class KYCRepository : IKYCRepository
{
    private readonly KYCDbContext _context;

    public KYCRepository(KYCDbContext context)
    {
        _context = context;
    }

    public async Task<KYCDocument?> GetByIdAsync(Guid id) =>
        await _context.KYCDocuments.FirstOrDefaultAsync(d => d.Id == id);

    public async Task<IReadOnlyList<KYCDocument>> GetByUserIdAsync(Guid userId) =>
        await _context.KYCDocuments
            .Where(d => d.UserId == userId)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync();

    public async Task<IReadOnlyList<KYCDocument>> GetByStatusAsync(KYCStatus status) =>
        await _context.KYCDocuments
            .Where(d => d.Status == status)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync();

    public async Task AddAsync(KYCDocument document)
    {
        await _context.KYCDocuments.AddAsync(document);
        await _context.SaveChangesAsync();
    }

    public async Task UpdateAsync(KYCDocument document)
    {
        _context.KYCDocuments.Update(document);
        await _context.SaveChangesAsync();
    }
}
