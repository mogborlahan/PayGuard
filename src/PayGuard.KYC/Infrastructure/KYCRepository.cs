using Microsoft.EntityFrameworkCore;
using PayGuard.KYC.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.KYC.Infrastructure;

public class KYCRepository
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

    /// <summary>
    /// Returns all verified documents that have passed their expiry date.
    /// Used by the KycDocumentExpiryService background job.
    /// </summary>
    public async Task<IReadOnlyList<KYCDocument>> GetExpiredDocumentsAsync() =>
        await _context.KYCDocuments
            .Where(d => d.Status == KYCStatus.Verified && d.ExpiresAt != null && d.ExpiresAt <= DateTime.UtcNow)
            .OrderBy(d => d.ExpiresAt)
            .ToListAsync();

    /// <summary>
    /// Returns the latest pending document for a user of a specific type (if any).
    /// Used to check if a user has already resubmitted a document.
    /// </summary>
    public async Task<KYCDocument?> GetLatestPendingByUserAndTypeAsync(Guid userId, DocumentType documentType) =>
        await _context.KYCDocuments
            .Where(d => d.UserId == userId && d.DocumentType == documentType && d.Status == KYCStatus.Pending)
            .OrderByDescending(d => d.CreatedAt)
            .FirstOrDefaultAsync();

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
