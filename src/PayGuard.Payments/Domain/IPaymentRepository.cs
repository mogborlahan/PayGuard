namespace PayGuard.Payments.Domain;

public interface IPaymentRepository
{
    Task<Payment?> GetByIdAsync(Guid id);
    Task<Payment?> GetByTransactionAsync(Guid transactionId);
    Task<Payment?> GetByReferenceAsync(string reference);
    Task<IReadOnlyList<Payment>> GetAllAsync(int skip, int take, PaymentStatus? status, string? search);
    Task AddAsync(Payment payment);
    Task UpdateAsync(Payment payment);

    // ── Virtual Accounts ────────────────────────────────────────────────
    Task<VirtualAccount?> GetVirtualAccountByUserIdAsync(Guid userId);
    Task<VirtualAccount?> GetVirtualAccountByCustomerCodeAsync(string customerCode);
    Task<IReadOnlyList<VirtualAccount>> GetAllVirtualAccountsAsync(bool? activeOnly = null);
    Task AddVirtualAccountAsync(VirtualAccount account);
    Task UpdateVirtualAccountAsync(VirtualAccount account);
}
