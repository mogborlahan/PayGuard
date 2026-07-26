using PayGuard.Payments.Domain;

namespace PayGuard.Payments.Application;

public interface IPaymentRepository
{
    Task<Payment?> GetByIdAsync(Guid id);
    Task<Payment?> GetByTransactionAsync(Guid transactionId);
    Task<Payment?> GetByReferenceAsync(string reference);
    Task<IReadOnlyList<Payment>> GetAllAsync(int skip, int take, PaymentStatus? status, string? search);
    Task<IReadOnlyList<Payment>> GetPendingInitializedPaymentsAsync(DateTime olderThan, DateTime lastActivityBefore);
    Task AddAsync(Payment payment);
    Task UpdateAsync(Payment payment);

    // Virtual Accounts
    Task<VirtualAccount?> GetVirtualAccountByUserIdAsync(Guid userId);
    Task<VirtualAccount?> GetVirtualAccountByCustomerCodeAsync(string customerCode);
    Task<IReadOnlyList<VirtualAccount>> GetAllVirtualAccountsAsync(bool? activeOnly = null);
    Task AddVirtualAccountAsync(VirtualAccount account);
    Task UpdateVirtualAccountAsync(VirtualAccount account);

    // Payout Accounts
    Task<PayoutAccount?> GetActivePayoutAccountByUserIdAsync(Guid userId);
    Task AddPayoutAccountAsync(PayoutAccount account);
    Task UpdatePayoutAccountAsync(PayoutAccount account);
}
