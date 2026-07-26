using PayGuard.Payments.Domain;

namespace PayGuard.Payments.Application;

public interface IPaymentLinkRepository
{
    Task<PaymentLink?> GetByIdAsync(Guid id);
    Task<PaymentLink?> GetByTokenAsync(string token);
    Task<IReadOnlyList<PaymentLink>> GetBySellerAsync(Guid sellerUserId, PaymentLinkStatus? status = null);
    Task<(IReadOnlyList<PaymentLink> Items, int TotalCount)> GetAllAsync(int page, int pageSize);
    Task<IReadOnlyList<PaymentLink>> GetExpiredLinksAsync();
    Task<PaymentLink?> GetByTransactionIdAsync(Guid transactionId);

    /// <summary>
    /// Returns only the locked buyer ID for a token — no view recording, no event publishing.
    /// Used for auth-gated access checks at /pay/{token} (§4).
    /// </summary>
    Task<Guid?> GetLockedBuyerByTokenAsync(string token);

    Task AddAsync(PaymentLink link);
    Task UpdateAsync(PaymentLink link);
    Task<int> GetViewCountAsync(Guid id);
    Task<int> GetConversionCountAsync(Guid sellerUserId);
    Task<decimal> GetTotalVolumeAsync(Guid sellerUserId);
    Task<decimal> GetTotalFeesAsync(Guid sellerUserId);
}
