using PayGuard.Payments.Domain;

namespace PayGuard.Payments.Application;

public interface IPaymentLinkRepository
{
    Task<PaymentLink?> GetByIdAsync(Guid id);
    Task<PaymentLink?> GetByTokenAsync(string token);
    Task<IReadOnlyList<PaymentLink>> GetBySellerAsync(Guid sellerUserId, PaymentLinkStatus? status = null);
    Task<IReadOnlyList<PaymentLink>> GetExpiredLinksAsync();
    Task<PaymentLink?> GetByTransactionIdAsync(Guid transactionId);
    Task AddAsync(PaymentLink link);
    Task UpdateAsync(PaymentLink link);
    Task<int> GetViewCountAsync(Guid id);
    Task<int> GetConversionCountAsync(Guid sellerUserId);
    Task<decimal> GetTotalVolumeAsync(Guid sellerUserId);
    Task<decimal> GetTotalFeesAsync(Guid sellerUserId);
}
