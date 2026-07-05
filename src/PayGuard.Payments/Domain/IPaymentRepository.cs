namespace PayGuard.Payments.Domain;

public interface IPaymentRepository
{
    Task<Payment?> GetByIdAsync(Guid id);
    Task<Payment?> GetByTransactionAsync(Guid transactionId);
    Task<Payment?> GetByReferenceAsync(string reference);
    Task<IReadOnlyList<Payment>> GetAllAsync(int skip, int take, PaymentStatus? status, string? search);
    Task AddAsync(Payment payment);
    Task UpdateAsync(Payment payment);

    /// <summary>Returns pending initialized payments whose CreatedAt is older than the given threshold, filtered to avoid re-processing recently handled payments.</summary>
    Task<IReadOnlyList<Payment>> GetPendingInitializedPaymentsAsync(DateTime olderThan, DateTime lastActivityBefore);

    // ── Virtual Accounts ────────────────────────────────────────────────
    Task<VirtualAccount?> GetVirtualAccountByUserIdAsync(Guid userId);
    Task<VirtualAccount?> GetVirtualAccountByCustomerCodeAsync(string customerCode);
    Task<IReadOnlyList<VirtualAccount>> GetAllVirtualAccountsAsync(bool? activeOnly = null);
    Task AddVirtualAccountAsync(VirtualAccount account);
    Task UpdateVirtualAccountAsync(VirtualAccount account);
}
