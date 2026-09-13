using PayGuard.Payments.Domain;

namespace PayGuard.Payments.Application;

public interface IPaymentLinkRepository
{
    Task<PaymentLink?> GetByIdAsync(Guid id);

    /// <summary>Resolves a link by its hashed redemption credential (spec §6.2).</summary>
    Task<PaymentLink?> GetByTokenHashAsync(string tokenHash);

    Task<IReadOnlyList<PaymentLink>> GetBySellerAsync(Guid sellerUserId, PaymentLinkStatus? status = null);
    Task<(IReadOnlyList<PaymentLink> Items, int TotalCount)> GetAllAsync(int page, int pageSize);
    Task<IReadOnlyList<PaymentLink>> GetExpiredLinksAsync();
    Task<PaymentLink?> GetByTransactionIdAsync(Guid transactionId);

    /// <summary>
    /// Returns only the intended buyer ID for a token hash — no view recording, no
    /// event publishing. Used for auth-gated access checks at /pay/{token}.
    /// </summary>
    Task<Guid?> GetLockedBuyerByTokenHashAsync(string tokenHash);

    Task AddAsync(PaymentLink link);
    Task UpdateAsync(PaymentLink link);

    /// <summary>
    /// Atomic compare-and-swap redemption (spec §22): transitions the link from
    /// ACTIVE (unexpired) to USED, recording the claiming buyer + transaction, in a
    /// single conditional UPDATE. Returns true for exactly one of any set of
    /// concurrent claims; false for all losers.
    /// </summary>
    Task<bool> TryRedeemAsync(string tokenHash, Guid buyerUserId, Guid transactionId);

    /// <summary>
    /// Revokes outstanding (ACTIVE) links created by <paramref name="creatorUserId"/>
    /// under an authorization version older than <paramref name="newAuthorizationVersion"/>
    /// (spec §7.2/§30). Returns the number of links revoked.
    /// </summary>
    Task<int> RevokeStaleByCreatorAsync(Guid creatorUserId, int newAuthorizationVersion);

    /// <summary>
    /// Revokes outstanding (ACTIVE, un-redeemed) links created under the given
    /// delegation (roadmap D-4 disposition on delegation revocation, spec §14).
    /// Redeemed/paid/expired/cancelled links are historical records and are never
    /// touched (§7.4). Returns the number of links revoked.
    /// </summary>
    Task<int> RevokeActiveByDelegationAsync(Guid delegationId);

    Task<int> GetViewCountAsync(Guid id);
    Task<int> GetConversionCountAsync(Guid sellerUserId);
    Task<decimal> GetTotalVolumeAsync(Guid sellerUserId);
    Task<decimal> GetTotalFeesAsync(Guid sellerUserId);
}
