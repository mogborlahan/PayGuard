using PayGuard.Shared.Abstractions;

namespace PayGuard.Escrow.Domain;

/// <summary>
/// Append-only financial ledger entry (§3, §17.2).
/// Records every money movement event — funding, release, refund, payout initiation,
/// payout settlement, payout failure — as an immutable audit trail.
/// 
/// Non-negotiable rules:
/// - NEVER update or delete a LedgerEntry once created (append-only enforced at the DB level)
/// - Every entry references a transaction and records the exact amount in kobo (bigint)
/// - The EntryType classifies what kind of financial event occurred
/// - The balance column records the running balance for the transaction at this entry point
/// </summary>
public class LedgerEntry : BaseEntity
{
    /// <summary>The transaction this ledger entry belongs to.</summary>
    public Guid TransactionId { get; private set; }

    /// <summary>The type of financial event.</summary>
    public LedgerEntryType EntryType { get; private set; }

    /// <summary>Amount in kobo (bigint). Positive for credits, negative for debits.</summary>
    public long AmountKobo { get; private set; }

    /// <summary>Running balance for this transaction in kobo after this entry.</summary>
    public long BalanceKobo { get; private set; }

    /// <summary>The user who triggered this entry (buyer, seller, or admin).</summary>
    public Guid ActorId { get; private set; }

    /// <summary>Reference to external transfer (Paystack transfer ref, etc.). Null for non-payout entries.</summary>
    public string? ExternalReference { get; private set; }

    /// <summary>
    /// De-duplication key for the payment-provider call that produced this entry (spec §3.2).
    /// Guarantees a provider operation is never recorded twice in the ledger, even if the
    /// outbox executor retries. Unique when set; NULL entries (legacy) are permitted to repeat.
    /// </summary>
    public string? IdempotencyKey { get; private set; }

    /// <summary>Human-readable reason for this entry.</summary>
    public string? Reason { get; private set; }

    private LedgerEntry() { }

    /// <summary>
    /// Creates a new append-only ledger entry.
    /// </summary>
    public LedgerEntry(
        Guid transactionId,
        LedgerEntryType entryType,
        long amountKobo,
        long balanceKobo,
        Guid actorId,
        string? externalReference = null,
        string? reason = null,
        string? idempotencyKey = null)
    {
        TransactionId = transactionId;
        EntryType = entryType;
        AmountKobo = amountKobo;
        BalanceKobo = balanceKobo;
        ActorId = actorId;
        ExternalReference = externalReference;
        Reason = reason;
        IdempotencyKey = idempotencyKey;
    }
}

/// <summary>
/// Types of financial ledger entries. Append-only — new types may be added but existing ones never change.
/// </summary>
public enum LedgerEntryType
{
    /// <summary>Buyer funded the escrow (money entered the system).</summary>
    Funding = 0,

    /// <summary>Funds released to seller (payout initiated).</summary>
    Release = 1,

    /// <summary>Funds refunded to buyer.</summary>
    Refund = 2,

    /// <summary>Payout transfer succeeded (Paystack confirmed).</summary>
    PayoutSettled = 3,

    /// <summary>Payout transfer failed (Paystack reported failure).</summary>
    PayoutFailed = 4,

    /// <summary>Platform fee collected.</summary>
    Fee = 5,

    /// <summary>Manual adjustment by admin.</summary>
    Adjustment = 6,

    /// <summary>Funds reserved with the processor/bank escrow at deal-funding (manual-capture hold).</summary>
    Hold = 7,

    /// <summary>Held funds split between buyer (refund) and seller (payout) — executes a variable-percentage split ruling.</summary>
    CaptureSplit = 8,

    /// <summary>Held funds auto-released to the seller after the dispute window closes with no dispute raised.</summary>
    TimeoutRelease = 9,

    /// <summary>Small bond hold placed on a party at dispute-open (frivolous-dispute deterrent).</summary>
    BondHold = 10,

    /// <summary>Bond captured for slashing (frivolous dispute) — routed to treasury and/or counterparty.</summary>
    BondCapture = 11,

    /// <summary>Unused bond released back to the party that posted it.</summary>
    BondRelease = 12
}
