using PayGuard.Shared.Enums;

namespace PayGuard.KYC.Domain;

public interface IKYCRepository
{
    Task<KYCDocument?> GetByIdAsync(Guid id);
    Task<IReadOnlyList<KYCDocument>> GetByUserIdAsync(Guid userId);
    Task<IReadOnlyList<KYCDocument>> GetByStatusAsync(KYCStatus status);
    Task AddAsync(KYCDocument document);
    Task UpdateAsync(KYCDocument document);
}
