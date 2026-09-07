namespace PayGuard.Escrow.Domain;

/// <summary>
/// Type of payment-provider operation recorded in the outbox (spec §9).
/// Each maps to a call on <c>IHoldCapablePaymentProviderAdapter</c>.
/// </summary>
public enum PaymentOpType
{
    /// <summary>Split a held escrow between buyer (refund) and seller (payout) — variable-percentage split ruling.</summary>
    CaptureSplit = 0,

    /// <summary>Refund an entire held escrow back to the buyer.</summary>
    Refund = 1,

    /// <summary>Auto-release a held escrow to the seller (no dispute within the window).</summary>
    TimeoutRelease = 2,

    /// <summary>Place a bond hold on a party at dispute-open.</summary>
    BondHold = 3,

    /// <summary>Capture a bond for slashing (frivolous dispute) — treasury and/or counterparty.</summary>
    BondCapture = 4,

    /// <summary>Release an unused bond back to the party that posted it.</summary>
    BondRelease = 5
}

/// <summary>
/// Lifecycle of a payment outbox operation (spec §9).
/// Pending → (attempt) Submitted/Confirmed on success; Failed after MaxAttempts.
/// </summary>
public enum PaymentOpStatus
{
    /// <summary>Queued, not yet executed by the background executor.</summary>
    Pending = 0,

    /// <summary>Submitted to the provider (in-flight).</summary>
    Submitted = 1,

    /// <summary>Confirmed by the provider; provider reference recorded.</summary>
    Confirmed = 2,

    /// <summary>Exhausted retries; needs mandatory-justification manual intervention (spec §15).</summary>
    Failed = 3
}

/// <summary>
/// Outbox row for a payment-provider call (spec §3.1/§9). Replaces the old chain-transaction
/// submitter: enqueue, retry with backoff, idempotency keys, explicit failure detection.
///
/// The platform's own account never holds funds — the operation is a release/refund/split
/// instruction against a bank-ledger/processor escrow. The executor (B3) polls Pending rows,
/// calls the hold-capable adapter, writes a <see cref="LedgerEntry"/>, and advances status.
/// </summary>
public class PendingPaymentOperation
{
    /// <summary>Unique operation id.</summary>
    public Guid Id { get; internal set; } = Guid.NewGuid();

    /// <summary>The escrow (transaction) this operation moves money for.</summary>
    public Guid TransactionId { get; internal set; }

    /// <summary>Dispute this operation results from, when applicable (split/refund/bond ops).</summary>
    public Guid? DisputeId { get; internal set; }

    /// <summary>Which hold-capable adapter operation to execute.</summary>
    public PaymentOpType OpType { get; internal set; }

    /// <summary>Serialized arguments needed by the executor (hold id, tokens, amounts, ...).</summary>
    public string PayloadJson { get; internal set; }

    /// <summary>Dedup key passed to the provider; must be unique per operation.</summary>
    public string IdempotencyKey { get; internal set; }

    /// <summary>Current lifecycle status.</summary>
    public PaymentOpStatus Status { get; internal set; }

    /// <summary>Provider reference after a successful call (e.g. bank ledger entry ref).</summary>
    public string? ProviderReference { get; internal set; }

    /// <summary>Number of execution attempts so far.</summary>
    public int AttemptCount { get; internal set; }

    /// <summary>Last error message, when an attempt failed.</summary>
    public string? LastError { get; internal set; }

    /// <summary>When the row was created.</summary>
    public DateTimeOffset CreatedAt { get; internal set; } = DateTimeOffset.UtcNow;

    /// <summary>When the operation was first submitted to the provider.</summary>
    public DateTimeOffset? SubmittedAt { get; internal set; }

    /// <summary>When the provider confirmed the operation.</summary>
    public DateTimeOffset? ConfirmedAt { get; internal set; }

    private PendingPaymentOperation()
    {
        PayloadJson = string.Empty;
        IdempotencyKey = string.Empty;
    }

    /// <summary>
    /// Creates a new queued payment operation.
    /// </summary>
    public PendingPaymentOperation(
        Guid transactionId,
        PaymentOpType opType,
        string payloadJson,
        string idempotencyKey,
        Guid? disputeId = null)
    {
        TransactionId = transactionId;
        OpType = opType;
        PayloadJson = payloadJson;
        DisputeId = disputeId;
        IdempotencyKey = string.IsNullOrWhiteSpace(idempotencyKey)
            ? throw new ArgumentException("Idempotency key is required", nameof(idempotencyKey))
            : idempotencyKey;
        Status = PaymentOpStatus.Pending;
    }

    /// <summary>
    /// Resets a failed operation back to Pending for retry (admin dashboard §11).
    /// Only allowed for Failed operations.
    /// </summary>
    public void ResetForRetry(string? idempotencyKeySuffix = null)
    {
        Status = PaymentOpStatus.Pending;
        AttemptCount = 0;
        LastError = null;
        SubmittedAt = null;
        ConfirmedAt = null;
        if (!string.IsNullOrEmpty(idempotencyKeySuffix))
            IdempotencyKey = $"{IdempotencyKey}-{idempotencyKeySuffix}";
    }
}
