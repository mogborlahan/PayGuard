using Microsoft.EntityFrameworkCore;
using Npgsql;
using PayGuard.Payments.Application;
using PayGuard.Payments.Domain;

namespace PayGuard.Payments.Infrastructure;

public class PaymentLinkRepository : IPaymentLinkRepository
{
    private readonly PaymentDbContext _context;

    public PaymentLinkRepository(PaymentDbContext context)
    {
        _context = context;
    }

    public async Task<PaymentLink?> GetByIdAsync(Guid id) =>
        await _context.PaymentLinks.FirstOrDefaultAsync(p => p.Id == id);

    public async Task<PaymentLink?> GetByTokenHashAsync(string tokenHash) =>
        await _context.PaymentLinks.FirstOrDefaultAsync(p => p.TokenHash == tokenHash);

    public async Task<IReadOnlyList<PaymentLink>> GetBySellerAsync(Guid sellerUserId, PaymentLinkStatus? status = null)
    {
        var query = _context.PaymentLinks.Where(p => p.SellerUserId == sellerUserId);

        if (status.HasValue)
            query = query.Where(p => p.Status == status.Value);

        return await query
            .OrderByDescending(p => p.CreatedAt)
            .ToListAsync();
    }

    public async Task<(IReadOnlyList<PaymentLink> Items, int TotalCount)> GetAllAsync(int page, int pageSize)
    {
        var query = _context.PaymentLinks.OrderByDescending(p => p.CreatedAt);
        var total = await query.CountAsync();
        var items = await query.Skip((Math.Max(page, 1) - 1) * pageSize).Take(pageSize).ToListAsync();
        return (items, total);
    }

    public async Task<PaymentLink?> GetByTransactionIdAsync(Guid transactionId) =>
        await _context.PaymentLinks.FirstOrDefaultAsync(p => p.TransactionId == transactionId);

    public async Task<Guid?> GetLockedBuyerByTokenHashAsync(string tokenHash) =>
        await _context.PaymentLinks
            .Where(p => p.TokenHash == tokenHash)
            .Select(p => p.LockedBuyerId)
            .FirstOrDefaultAsync();

    public async Task<IReadOnlyList<PaymentLink>> GetExpiredLinksAsync() =>
        await _context.PaymentLinks
            .Where(p => p.Status == PaymentLinkStatus.Active && p.ExpiresAt <= DateTime.UtcNow)
            .ToListAsync();

    public async Task AddAsync(PaymentLink link)
    {
        await _context.PaymentLinks.AddAsync(link);
        try
        {
            await _context.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Detach the failed entity so a retry from PaymentLinkService (fresh
            // token) doesn't double-insert the tracked failed instance.
            _context.Entry(link).State = EntityState.Detached;
            throw;
        }
    }

    public async Task UpdateAsync(PaymentLink link)
    {
        _context.PaymentLinks.Update(link);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Single conditional UPDATE (compare-and-swap) — the spec's §22 canonical
    /// redemption pattern. Exactly one concurrent caller can flip an ACTIVE,
    /// unexpired link to USED; losers observe an affected-row count of zero and
    /// must fail the redemption. The status/expiry preconditions are re-asserted in
    /// the WHERE clause of the same statement that performs the transition, so a
    /// read-then-write race can never double-redeem.
    /// </summary>
    public async Task<bool> TryRedeemAsync(string tokenHash, Guid buyerUserId, Guid transactionId)
    {
        const string sql = @"
            UPDATE payments.payment_links
            SET ""Status"" = @status,
                ""BuyerUserId"" = @buyerUserId,
                ""TransactionId"" = @transactionId,
                ""UpdatedAt"" = @now
            WHERE ""TokenHash"" = @tokenHash
              AND ""Status"" = @activeStatus
              AND ""ExpiresAt"" > @now";

        var rows = await _context.Database.ExecuteSqlRawAsync(
            sql,
            new NpgsqlParameter { ParameterName = "status", Value = (int)PaymentLinkStatus.Used },
            new NpgsqlParameter { ParameterName = "buyerUserId", Value = buyerUserId },
            new NpgsqlParameter { ParameterName = "transactionId", Value = transactionId },
            new NpgsqlParameter { ParameterName = "now", Value = DateTime.UtcNow },
            new NpgsqlParameter { ParameterName = "tokenHash", Value = tokenHash },
            new NpgsqlParameter { ParameterName = "activeStatus", Value = (int)PaymentLinkStatus.Active });

        return rows == 1;
    }

    /// <summary>
    /// Revokes outstanding ACTIVE links created by the user under a stale
    /// authorization version (spec §30). Terminal links (used/expired/cancelled/
    /// revoked) are historical records and are never touched (§7.4).
    /// </summary>
    public async Task<int> RevokeStaleByCreatorAsync(Guid creatorUserId, int newAuthorizationVersion)
    {
        const string sql = @"
            UPDATE payments.payment_links
            SET ""Status"" = @revokedStatus,
                ""UpdatedAt"" = @now
            WHERE ""SellerUserId"" = @creatorUserId
              AND ""Status"" = @activeStatus
              AND ""AuthorizationVersion"" < @newAuthorizationVersion";

        return await _context.Database.ExecuteSqlRawAsync(
            sql,
            new NpgsqlParameter { ParameterName = "revokedStatus", Value = (int)PaymentLinkStatus.Revoked },
            new NpgsqlParameter { ParameterName = "now", Value = DateTime.UtcNow },
            new NpgsqlParameter { ParameterName = "creatorUserId", Value = creatorUserId },
            new NpgsqlParameter { ParameterName = "activeStatus", Value = (int)PaymentLinkStatus.Active },
            new NpgsqlParameter { ParameterName = "newAuthorizationVersion", Value = newAuthorizationVersion });
    }

    /// <summary>
    /// Revokes outstanding ACTIVE links created under the given delegation (roadmap
    /// D-4: delegation revocation invalidates un-redeemed sponsored links). Terminal
    /// links (used/expired/cancelled/revoked) are historical records and are never
    /// touched (§7.4) — a redeemed link's transaction stays governed by its own
    /// state machine (Test 16).
    ///
    /// Provider-agnostic (works on Npgsql AND the EF InMemory test provider): a
    /// filtered tracked update through the entity's <see cref="PaymentLink.Revoke"/>
    /// — the Active-only WHERE semantics are identical to the previous raw-SQL form,
    /// and going through the entity keeps the B-1 transition validator in the loop.
    /// </summary>
    public async Task<int> RevokeActiveByDelegationAsync(Guid delegationId)
    {
        var active = await _context.PaymentLinks
            .Where(p => p.DelegationId == delegationId && p.Status == PaymentLinkStatus.Active)
            .ToListAsync();

        foreach (var link in active)
            link.Revoke(); // entity guard: no-ops on non-Active (belt-and-braces on the WHERE)

        if (active.Count > 0)
            await _context.SaveChangesAsync();

        return active.Count;
    }

    public async Task<int> GetViewCountAsync(Guid id)
    {
        var link = await _context.PaymentLinks
            .Where(p => p.Id == id)
            .Select(p => p.ViewCount)
            .FirstOrDefaultAsync();
        return link;
    }

    public async Task<int> GetConversionCountAsync(Guid sellerUserId) =>
        await _context.PaymentLinks
            .CountAsync(p => p.SellerUserId == sellerUserId && p.Status == PaymentLinkStatus.Used);

    public async Task<decimal> GetTotalVolumeAsync(Guid sellerUserId) =>
        await _context.PaymentLinks
            .Where(p => p.SellerUserId == sellerUserId && p.Status == PaymentLinkStatus.Used)
            .SumAsync(p => p.EscrowAmount);

    public async Task<decimal> GetTotalFeesAsync(Guid sellerUserId) =>
        await _context.PaymentLinks
            .Where(p => p.SellerUserId == sellerUserId && p.Status == PaymentLinkStatus.Used)
            .SumAsync(p => p.TotalFee);
}
