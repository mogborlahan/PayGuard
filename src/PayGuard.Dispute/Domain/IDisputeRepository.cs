using PayGuard.Shared.Enums;

namespace PayGuard.Dispute.Domain;

public interface IDisputeRepository
{
    Task<Dispute?> GetByIdAsync(Guid id);
    Task<IReadOnlyList<Dispute>> GetByUserAsync(Guid userId);
    Task<IReadOnlyList<Dispute>> GetByTransactionAsync(Guid transactionId);
    Task<IReadOnlyList<Dispute>> GetByStatusAsync(DisputeStatus status);
    Task AddAsync(Dispute dispute);
    Task UpdateAsync(Dispute dispute);
}
