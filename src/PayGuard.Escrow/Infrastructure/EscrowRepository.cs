using Microsoft.EntityFrameworkCore;
using PayGuard.Escrow.Domain;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Infrastructure;

public class EscrowRepository
{
    private readonly EscrowDbContext _context;

    public EscrowRepository(EscrowDbContext context)
    {
        _context = context;
    }

    public virtual async Task<Transaction?> GetByIdAsync(Guid id) =>
        await _context.Transactions
            .Include(t => t.Events)
            .FirstOrDefaultAsync(t => t.Id == id);

    public async Task<Transaction?> GetByReferenceAsync(string reference) =>
        await _context.Transactions
            .Include(t => t.Events)
            .FirstOrDefaultAsync(t => t.Reference == reference);

    public virtual async Task<IReadOnlyList<Transaction>> GetByUserAsync(Guid userId) =>
        await _context.Transactions
            .Where(t => t.BuyerId == userId || t.SellerId == userId)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync();

    public virtual async Task<IReadOnlyList<Transaction>> GetByBuyerAsync(Guid buyerId) =>
        await _context.Transactions
            .Where(t => t.BuyerId == buyerId)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync();

    public virtual async Task<IReadOnlyList<Transaction>> GetBySellerAsync(Guid sellerId) =>
        await _context.Transactions
            .Where(t => t.SellerId == sellerId)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync();

    public async Task<IReadOnlyList<Transaction>> GetByStatusAsync(TransactionStatus status) =>
        await _context.Transactions
            .Where(t => t.Status == status)
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync();

    public async Task<IReadOnlyList<Transaction>> GetExpiredByStatusAsync(TransactionStatus status, DateTime cutoffDate) =>
        await _context.Transactions
            .Where(t => t.Status == status && t.CreatedAt <= cutoffDate)
            .OrderBy(t => t.CreatedAt)
            .ToListAsync();

    public virtual async Task<IReadOnlyList<Transaction>> GetAllAsync(int skip, int take, TransactionStatus? status, string? search)
    {
        var query = _context.Transactions
            .Include(t => t.Events)
            .AsQueryable();

        if (status is not null)
            query = query.Where(t => t.Status == status);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var normalizedSearch = search.Trim();
            query = Guid.TryParse(normalizedSearch, out var parsedId)
                ? query.Where(t => t.Id == parsedId || t.BuyerId == parsedId || t.SellerId == parsedId)
                : query.Where(t => t.Reference.Contains(normalizedSearch) || t.Description.Contains(normalizedSearch));
        }

        return await query
            .OrderByDescending(t => t.CreatedAt)
            .Skip(skip)
            .Take(take)
            .ToListAsync();
    }

    public virtual async Task AddAsync(Transaction transaction)
    {
        await _context.Transactions.AddAsync(transaction);
        await _context.SaveChangesAsync();
    }

    public virtual async Task UpdateAsync(Transaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        var entry = _context.Entry(transaction);
        if (entry.State == EntityState.Detached)
        {
            // Detached root: attach the graph, then mark only the root Modified.
            // Do NOT call DbSet.Update() here — it recursively marks ALL reachable
            // navigation entities (e.g., child TransactionEvents) as Modified.
            _context.Transactions.Attach(transaction);
            _context.Entry(transaction).State = EntityState.Modified;
        }

        // Reconcile child event states against the database — DB existence is the source
        // of truth, NOT the EF state. BaseEntity pre-assigns Id = Guid.NewGuid() on every
        // entity, so when a new TransactionEvent is added to the aggregate, EF Core sees a
        // non-default key and assumes the row already exists, tracking it as Modified —
        // emitting UPDATE instead of INSERT for a row that isn't in the database yet
        // ("expected to affect 1 row(s), but actually affected 0") -> DbUpdateConcurrencyException.
        // Events that exist in the DB keep their tracked state (Unchanged, or genuinely
        // Modified e.g. fraud scoring); events that don't exist are forced to Added.
        //
        // The existence query is intentionally REQUIRED: a discovered-as-Modified new event
        // and a genuinely-Modified existing event are indistinguishable from EF state alone,
        // so the DB is the only reliable arbiter. Do not "optimize" this away.
        //
        // Known limitation (pre-existing, not introduced here): in the detached-root path,
        // Attach() marks existing events Unchanged, so modifications made to an existing
        // event on a detached aggregate are not preserved. Events are append-only audit
        // records, so this is acceptable.
        if (transaction.Events.Count > 0)
        {
            var existingEventIds = (await _context.TransactionEvents
                .Where(e => e.TransactionId == transaction.Id)
                .Select(e => e.Id)
                .ToListAsync())
                .ToHashSet();

            foreach (var evt in transaction.Events)
            {
                if (existingEventIds.Contains(evt.Id))
                    continue; // exists in the DB — leave its tracked state as-is

                _context.Entry(evt).State = EntityState.Added; // genuinely new -> INSERT
            }
        }

        await _context.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<TransactionEvent>> GetEventsAsync(Guid transactionId) =>
        await _context.TransactionEvents
            .Where(e => e.TransactionId == transactionId)
            .OrderBy(e => e.CreatedAt)
            .ToListAsync();

    public virtual async Task<int> GetTransactionCountSinceAsync(Guid userId, DateTime since) =>
        await _context.Transactions
            .CountAsync(t => (t.BuyerId == userId || t.SellerId == userId) && t.CreatedAt >= since);

    public virtual async Task<decimal> GetAverageTransactionAmountAsync(Guid userId)
    {
        var amounts = await _context.Transactions
            .Where(t => t.BuyerId == userId || t.SellerId == userId)
            .Select(t => t.Amount)
            .ToListAsync();

        return amounts.Count > 0 ? amounts.Average() : 0m;
    }

    /// <summary>
    /// Returns the total sum of funded/released transaction amounts for a seller within a date range.
    /// Only counts transactions that actually moved money (Funded, Released, PayoutInitiated, PayoutSettled).
    /// Used for CBN Tier 3 volume limit enforcement — cancelled/refunded/pending transactions are excluded
    /// because they either didn't complete or the money was returned.
    /// </summary>
    public virtual async Task<decimal> GetSellerTransactionVolumeAsync(Guid sellerId, DateTime since)
    {
        return await _context.Transactions
            .Where(t => t.SellerId == sellerId && t.CreatedAt >= since
                && (t.Status == TransactionStatus.Funded
                    || t.Status == TransactionStatus.Released
                    || t.Status == TransactionStatus.PayoutInitiated
                    || t.Status == TransactionStatus.PayoutSettled))
            .SumAsync(t => t.Amount);
    }

    /// <summary>
    /// Returns transactions that have been flagged by fraud detection.
    /// A transaction is considered flagged when any of its events has
    /// a FraudScore >= 50 (High/Critical risk level).
    /// </summary>
    public virtual async Task<IReadOnlyList<Transaction>> GetFraudFlaggedAsync(
        int skip = 0, int take = 50, int minimumScore = 50)
    {
        // Find transaction IDs that have events with fraud scores >= minimumScore
        var flaggedIds = await _context.TransactionEvents
            .Where(e => e.FraudScore >= minimumScore)
            .Select(e => e.TransactionId)
            .Distinct()
            .Skip(skip)
            .Take(take)
            .ToListAsync();

        if (flaggedIds.Count == 0)
            return [];

        return await _context.Transactions
            .Include(t => t.Events)
            .Where(t => flaggedIds.Contains(t.Id))
            .OrderByDescending(t => t.CreatedAt)
            .ToListAsync();
    }

    /// <summary>
    /// Returns the total count of fraud-flagged transactions.
    /// </summary>
    public virtual async Task<int> GetFraudFlaggedCountAsync(int minimumScore = 50)
    {
        var flaggedIds = await _context.TransactionEvents
            .Where(e => e.FraudScore >= minimumScore)
            .Select(e => e.TransactionId)
            .Distinct()
            .CountAsync();

        return flaggedIds;
    }

    // ── Ledger Entries (Append-only) ─────────────────────────────────

    /// <summary>
    /// Returns all ledger entries for a transaction, ordered by creation time.
    /// Used to compute running balance when adding a new entry.
    /// </summary>
    public virtual async Task<IReadOnlyList<LedgerEntry>> GetLedgerEntriesAsync(Guid transactionId)
    {
        return await _context.LedgerEntries
            .Where(e => e.TransactionId == transactionId)
            .OrderBy(e => e.CreatedAt)
            .ToListAsync();
    }

    /// <summary>
    /// Adds an append-only ledger entry. This method is intentionally kept
    /// separate from the transaction update — ledger entries are never modified
    /// or deleted, so they go through AddAsync directly without Update tracking.
    /// </summary>
    public virtual async Task AddLedgerEntryAsync(LedgerEntry entry)
    {
        await _context.LedgerEntries.AddAsync(entry);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Computes the running balance for a transaction and appends a new ledger entry.
    /// Used by background services (e.g. auto-release) that record ledger entries
    /// outside the EscrowService flow. The balance is the sum of all existing
    /// entries for the transaction plus this entry's amount.
    /// </summary>
    public virtual async Task AddLedgerEntryWithBalanceAsync(
        Guid transactionId,
        LedgerEntryType entryType,
        long amountKobo,
        Guid actorId,
        string? externalReference = null,
        string? reason = null,
        string? idempotencyKey = null)
    {
        var existingEntries = await GetLedgerEntriesAsync(transactionId);
        var balanceKobo = existingEntries.Sum(e => e.AmountKobo) + amountKobo;

        var entry = new LedgerEntry(
            transactionId, entryType, amountKobo, balanceKobo,
            actorId, externalReference, reason, idempotencyKey);

        await AddLedgerEntryAsync(entry);
    }

    // ── Buyer Lock & Public ID Hardening (§7) ────────────────────────

    /// <summary>
    /// Records a payment link access attempt for audit and fraud detection.
    /// </summary>
    public virtual async Task AddLinkAccessAttemptAsync(LinkAccessAttempt attempt)
    {
        await _context.LinkAccessAttempts.AddAsync(attempt);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Counts failed redemption attempts for a token hash within a sliding window
    /// (spec §6.3). Used to lock out brute-force guessing on OPEN links where no
    /// identity check backstops a guessed credential.
    /// </summary>
    public virtual async Task<int> CountRecentLinkAttemptsAsync(
        string tokenHash,
        LinkAccessResult result,
        DateTime sinceUtc) =>
        await _context.LinkAccessAttempts
            .CountAsync(a => a.TokenHash == tokenHash && a.Result == result && a.CreatedAt >= sinceUtc);

    /// <summary>
    /// Counts access attempts for a token hash with the given result (lifetime, not
    /// windowed). Used to make wrong-recipient attempts on a DIRECTED link visible
    /// to the seller (§27.11, roadmap T-1) — the audit rows already exist, this
    /// surfaces them without exposing anything to the non-intended buyer.
    /// </summary>
    public virtual async Task<int> CountLinkAccessAttemptsAsync(
        string tokenHash,
        LinkAccessResult result) =>
        await _context.LinkAccessAttempts
            .CountAsync(a => a.TokenHash == tokenHash && a.Result == result);

    /// <summary>
    /// Counts access attempts with the given result for MULTIPLE token hashes at
    /// once, keyed by token hash. Bulk form of <see cref="CountLinkAccessAttemptsAsync"/>
    /// so a seller's whole link list can be enriched in one query (roadmap T-1).
    /// </summary>
    public virtual async Task<IReadOnlyDictionary<string, int>> CountLinkAccessAttemptsByTokenHashesAsync(
        IReadOnlyCollection<string> tokenHashes,
        LinkAccessResult result)
    {
        if (tokenHashes.Count == 0)
            return new Dictionary<string, int>();

        var counts = await _context.LinkAccessAttempts
            .Where(a => tokenHashes.Contains(a.TokenHash) && a.Result == result)
            .GroupBy(a => a.TokenHash)
            .Select(g => new { TokenHash = g.Key, Count = g.Count() })
            .ToListAsync();

        return counts.ToDictionary(c => c.TokenHash, c => c.Count);
    }

    /// <summary>
    /// Records a buyer reassignment audit trail entry.
    /// </summary>
    public virtual async Task AddBuyerReassignmentAsync(BuyerReassignment reassignment)
    {
        await _context.BuyerReassignments.AddAsync(reassignment);
        await _context.SaveChangesAsync();
    }

    // ── Delivery Records ────────────────────────────────────────────

    /// <summary>
    /// Returns the delivery record for a transaction, or null if none exists.
    /// </summary>
    public virtual async Task<DeliveryRecord?> GetDeliveryByTransactionAsync(Guid transactionId) =>
        await _context.DeliveryRecords
            .FirstOrDefaultAsync(d => d.TransactionId == transactionId);

    /// <summary>
    /// Returns delivery records matching a set of transaction IDs (bulk query).
    /// </summary>
    public virtual async Task<IReadOnlyList<DeliveryRecord>> GetDeliveriesByTransactionIdsAsync(IReadOnlyList<Guid> transactionIds) =>
        await _context.DeliveryRecords
            .Where(d => transactionIds.Contains(d.TransactionId))
            .ToListAsync();

    /// <summary>
    /// Returns all delivery records in a given status.
    /// </summary>
    public virtual async Task<IReadOnlyList<DeliveryRecord>> GetDeliveriesByStatusAsync(DeliveryStatus status) =>
        await _context.DeliveryRecords
            .Where(d => d.Status == status)
            .OrderBy(d => d.DispatchedAt)
            .ToListAsync();

    /// <summary>
    /// Adds a new delivery record.
    /// </summary>
    public virtual async Task AddDeliveryRecordAsync(DeliveryRecord record)
    {
        await _context.DeliveryRecords.AddAsync(record);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Returns deliveries that are armed and waiting for the rider to dial in, oldest first.
    /// </summary>
    /// <remarks>
    /// Takes no phone argument on purpose. `RiderOrBusPhone` is stored in whatever format the
    /// seller typed ("0801…" and "+234801…" are both legal), while the provider reports the ANI in
    /// its own format, so there is no single stored value to query against. The candidate set is
    /// small by construction — only deliveries a buyer has explicitly armed — so the service
    /// normalises both sides and compares digits. The alternative, normalising at write time, would
    /// change what sellers see in the admin record and is a data migration, not a lookup.
    /// </remarks>
    public virtual async Task<IReadOnlyList<DeliveryRecord>> GetDeliveriesAwaitingInboundCallAsync() =>
        await _context.DeliveryRecords
            .Where(d => d.Status == DeliveryStatus.DeliveryCallInProgress)
            .OrderBy(d => d.DispatchedAt)
            .ToListAsync();

    /// <summary>
    /// Returns records already in <see cref="DeliveryStatus.RiderArrived"/>, so a rider who did not
    /// catch the code on the first inbound call can dial again and hear it repeated.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="GetDeliveriesAwaitingInboundCallAsync"/> on purpose. The two answer
    /// different questions and must not be merged: "is a delivery waiting for a call?" decides
    /// whether a call *completes* a handoff, while "did a delivery already complete?" only permits a
    /// re-announcement. Folding them together would let a repeat call mutate an already-arrived
    /// record again, which is the state machine's whole guard.
    /// </remarks>
    public virtual async Task<IReadOnlyList<DeliveryRecord>> GetRiderArrivedDeliveriesAsync() =>
        await _context.DeliveryRecords
            .Where(d => d.Status == DeliveryStatus.RiderArrived)
            .OrderByDescending(d => d.UpdatedAt)
            .ToListAsync();

    /// <summary>
    /// Returns a delivery record by its dispatch or delivery call SID (efficient lookup).
    /// </summary>
    public virtual async Task<DeliveryRecord?> GetDeliveryByCallSidAsync(string callSid) =>
        await _context.DeliveryRecords
            .FirstOrDefaultAsync(d => d.DispatchCallSid == callSid || d.DeliveryCallSid == callSid);

    /// <summary>
    /// Updates an existing delivery record.
    /// </summary>
    public virtual async Task UpdateDeliveryRecordAsync(DeliveryRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var entry = _context.Entry(record);
        if (entry.State == EntityState.Detached)
            _context.DeliveryRecords.Update(record);
        await _context.SaveChangesAsync();
    }

    // ── Return Records ──────────────────────────────────────────────

    /// <summary>
    /// Returns the return record for a transaction, or null if none exists.
    /// </summary>
    public virtual async Task<ReturnRecord?> GetReturnByTransactionAsync(Guid transactionId) =>
        await _context.ReturnRecords
            .FirstOrDefaultAsync(r => r.TransactionId == transactionId);

    /// <summary>
    /// Returns return records matching a set of transaction IDs (bulk query).
    /// </summary>
    public virtual async Task<IReadOnlyList<ReturnRecord>> GetReturnsByTransactionIdsAsync(IReadOnlyList<Guid> transactionIds) =>
        await _context.ReturnRecords
            .Where(r => transactionIds.Contains(r.TransactionId))
            .ToListAsync();

    /// <summary>
    /// Returns return records by dispute ID.
    /// </summary>
    public virtual async Task<IReadOnlyList<ReturnRecord>> GetReturnsByDisputeAsync(Guid disputeId) =>
        await _context.ReturnRecords
            .Where(r => r.DisputeId == disputeId)
            .OrderBy(r => r.CreatedAt)
            .ToListAsync();

    /// <summary>
    /// Returns all return records in a given status.
    /// </summary>
    public virtual async Task<IReadOnlyList<ReturnRecord>> GetReturnsByStatusAsync(ReturnStatus status) =>
        await _context.ReturnRecords
            .Where(r => r.Status == status)
            .OrderBy(r => r.ReturnDeadline)
            .ToListAsync();

    /// <summary>
    /// Returns all return records past their deadline that haven't been submitted yet.
    /// </summary>
    public virtual async Task<IReadOnlyList<ReturnRecord>> GetOverdueReturnsAsync(DateTime cutoff) =>
        await _context.ReturnRecords
            .Where(r => r.Status == ReturnStatus.ReturnRequired && r.ReturnDeadline <= cutoff)
            .OrderBy(r => r.ReturnDeadline)
            .ToListAsync();

    /// <summary>
    /// Adds a new return record.
    /// </summary>
    public virtual async Task AddReturnRecordAsync(ReturnRecord record)
    {
        await _context.ReturnRecords.AddAsync(record);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Updates an existing return record.
    /// </summary>
    public virtual async Task UpdateReturnRecordAsync(ReturnRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var entry = _context.Entry(record);
        if (entry.State == EntityState.Detached)
            _context.ReturnRecords.Update(record);
        await _context.SaveChangesAsync();
    }

    // ── Rider Reputation ────────────────────────────────────────────

    /// <summary>
    /// Finds a rider reputation record by phone number, or null.
    /// </summary>
    public virtual async Task<RiderReputation?> GetRiderByPhoneAsync(string phoneNumber) =>
        await _context.RiderReputations
            .FirstOrDefaultAsync(r => r.PhoneNumber == phoneNumber);

    /// <summary>
    /// Returns all rider reputation records (for rollup/admin).
    /// </summary>
    public virtual async Task<IReadOnlyList<RiderReputation>> GetAllRidersAsync() =>
        await _context.RiderReputations
            .OrderByDescending(r => r.TotalDeliveriesCount)
            .ToListAsync();

    /// <summary>
    /// Creates or updates a rider reputation record.
    /// </summary>
    public virtual async Task UpsertRiderReputationAsync(RiderReputation rider)
    {
        var existing = await GetRiderByPhoneAsync(rider.PhoneNumber);
        if (existing is not null)
        {
            existing.RecordDelivery();
            _context.RiderReputations.Update(existing);
        }
        else
        {
            await _context.RiderReputations.AddAsync(rider);
        }
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Updates an existing rider reputation record.
    /// </summary>
    public virtual async Task UpdateRiderReputationAsync(RiderReputation rider)
    {
        ArgumentNullException.ThrowIfNull(rider);
        var entry = _context.Entry(rider);
        if (entry.State == EntityState.Detached)
            _context.RiderReputations.Update(rider);
        await _context.SaveChangesAsync();
    }

    // ── IVR Call Logs (Append-only) ───────────────────────────────────

    /// <summary>
    /// Adds an append-only IVR call log entry.
    /// </summary>
    public virtual async Task AddIvrCallLogAsync(IvrCallLog log)
    {
        await _context.IvrCallLogs.AddAsync(log);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Updates an IVR call log (e.g., to set DTMF entered or update result).
    /// </summary>
    public virtual async Task UpdateIvrCallLogAsync(IvrCallLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        var entry = _context.Entry(log);
        if (entry.State == EntityState.Detached)
            _context.IvrCallLogs.Update(log);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Returns all IVR call logs for a delivery record.
    /// </summary>
    public virtual async Task<IReadOnlyList<IvrCallLog>> GetIvrCallLogsByDeliveryAsync(Guid deliveryRecordId) =>
        await _context.IvrCallLogs
            .Where(l => l.DeliveryRecordId == deliveryRecordId)
            .OrderBy(l => l.CreatedAt)
            .ToListAsync();

    /// <summary>
    /// Finds an IVR call log by provider call SID.
    /// </summary>
    public virtual async Task<IvrCallLog?> GetIvrCallLogByCallSidAsync(string providerCallSid) =>
        await _context.IvrCallLogs
            .FirstOrDefaultAsync(l => l.ProviderCallSid == providerCallSid);

    /// <summary>
    /// Returns the most recent completed call for one leg, or null if that leg has not
    /// completed a call yet.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="GetIvrCallLogsByDeliveryAsync"/> because the delivery detail
    /// endpoint needs exactly one row and must not load the whole call history to get it. The
    /// ordering is by CreatedAt descending, with Id as the tie-break so two calls created in
    /// the same tick return a deterministic row rather than an arbitrary one.
    /// </remarks>
    public virtual async Task<IvrCallLog?> GetLatestIvrCallLogAsync(Guid deliveryRecordId, IvrCallLeg leg) =>
        await _context.IvrCallLogs
            .Where(l => l.DeliveryRecordId == deliveryRecordId && l.Leg == leg)
            .OrderByDescending(l => l.CreatedAt)
            .ThenByDescending(l => l.Id)
            .FirstOrDefaultAsync();

    // ── IVR Rate Limit Counters ───────────────────────────────────────

    /// <summary>
    /// Returns the current rate limit counter for a given window.
    /// </summary>
    public virtual async Task<IvrRateLimitCounter?> GetRateLimitCounterAsync(DateTime windowStart, IvrRateLimitWindow windowType) =>
        await _context.IvrRateLimitCounters
            .FirstOrDefaultAsync(c => c.WindowStart == windowStart && c.WindowType == windowType);

    /// <summary>
    /// Adds a new rate limit counter.
    /// </summary>
    public virtual async Task AddRateLimitCounterAsync(IvrRateLimitCounter counter)
    {
        await _context.IvrRateLimitCounters.AddAsync(counter);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Updates an existing rate limit counter.
    /// </summary>
    public virtual async Task UpdateRateLimitCounterAsync(IvrRateLimitCounter counter)
    {
        ArgumentNullException.ThrowIfNull(counter);
        var entry = _context.Entry(counter);
        if (entry.State == EntityState.Detached)
            _context.IvrRateLimitCounters.Update(counter);
        await _context.SaveChangesAsync();
    }

    // ── Telephony Cost Log (Append-only) ──────────────────────────────

    /// <summary>
    /// Adds a telephony cost log entry for an IVR call.
    /// </summary>
    public virtual async Task AddTelephonyCostLogAsync(TelephonyCostLog costLog)
    {
        await _context.TelephonyCostLogs.AddAsync(costLog);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Updates an existing telephony cost log (e.g., to set actual cost from provider).
    /// </summary>
    public virtual async Task UpdateTelephonyCostLogAsync(TelephonyCostLog costLog)
    {
        ArgumentNullException.ThrowIfNull(costLog);
        var entry = _context.Entry(costLog);
        if (entry.State == EntityState.Detached)
            _context.TelephonyCostLogs.Update(costLog);
        await _context.SaveChangesAsync();
    }

    /// <summary>
    /// Returns all telephony cost logs for a delivery record.
    /// </summary>
    public virtual async Task<IReadOnlyList<TelephonyCostLog>> GetTelephonyCostLogsByDeliveryAsync(Guid deliveryRecordId) =>
        await _context.TelephonyCostLogs
            .Where(c => c.DeliveryRecordId == deliveryRecordId)
            .OrderBy(c => c.CreatedAt)
            .ToListAsync();

    /// <summary>
    /// Returns all telephony cost logs with a date range.
    /// </summary>
    public virtual async Task<IReadOnlyList<TelephonyCostLog>> GetTelephonyCostLogsByDateRangeAsync(DateTime start, DateTime end) =>
        await _context.TelephonyCostLogs
            .Where(c => c.CreatedAt >= start && c.CreatedAt < end)
            .OrderByDescending(c => c.CreatedAt)
            .ToListAsync();

    /// <summary>
    /// Returns the total telephony cost within a date range.
    /// </summary>
    public virtual async Task<decimal> GetTotalTelephonyCostAsync(DateTime? start = null, DateTime? end = null)
    {
        var query = _context.TelephonyCostLogs.AsQueryable();

        if (start.HasValue)
            query = query.Where(c => c.CreatedAt >= start.Value);
        if (end.HasValue)
            query = query.Where(c => c.CreatedAt < end.Value);

        // Sum effective cost (actual if available, otherwise estimated)
        var logs = await query.ToListAsync();
        return logs.Sum(c => c.EffectiveCost);
    }

    /// <summary>
    /// Returns telephony cost breakdown by provider within a date range.
    /// </summary>
    public virtual async Task<IReadOnlyList<TelephonyCostByProviderResult>> GetTelephonyCostByProviderAsync(DateTime start, DateTime end)
    {
        var logs = await _context.TelephonyCostLogs
            .Where(c => c.CreatedAt >= start && c.CreatedAt < end)
            .ToListAsync();

        return logs
            .GroupBy(c => c.Provider)
            .Select(g => new TelephonyCostByProviderResult(
                g.Key,
                g.Count(),
                g.Sum(c => c.CallDurationMs),
                g.Sum(c => c.EffectiveCost)))
            .OrderByDescending(r => r.TotalCost)
            .ToList();
    }
}

/// <summary>
/// Telephony cost breakdown by provider.
/// </summary>
public record TelephonyCostByProviderResult(
    string Provider,
    int CallCount,
    int TotalDurationMs,
    decimal TotalCost);
