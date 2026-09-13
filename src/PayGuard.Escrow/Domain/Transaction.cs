using System.Security.Cryptography;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Domain;

public class Transaction : BaseEntity
{
    public string Reference { get; private set; }
    public Guid BuyerId { get; private set; }
    public Guid SellerId { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; }
    public string Description { get; private set; }
    public int TimelineDays { get; private set; }
    public TransactionStatus Status { get; private set; }
    public DateTime? FundedAt { get; private set; }
    public DateTime? DeliveredAt { get; private set; }
    public DateTime? ReleasedAt { get; private set; }
    public DateTime? CancelledAt { get; private set; }
    public DateTime? RefundedAt { get; private set; }
    public Guid? DisputeId { get; private set; }

    // Payout state tracking (§3, §4)
    public string? PayoutTransferRef { get; private set; }
    public DateTime? PayoutInitiatedAt { get; private set; }
    public DateTime? PayoutSettledAt { get; private set; }
    public string? PayoutFailedReason { get; private set; }

    // ── Non-custodial escrow hold (§1, §4.3) ─────────────────────────
    /// <summary>
    /// Processor/bank-ledger hold id created at funding (manual-capture hold). Funds sit in the
    /// provider's escrow, NOT the platform's account. Null when the active provider is not
    /// hold-capable (fallback to the legacy settlement flow).
    /// </summary>
    public string? PaymentProviderHoldId { get; private set; }

    /// <summary>Buyer's payment-source token used to place the escrow hold at funding.</summary>
    public string? BuyerAccountToken { get; private set; }

    /// <summary>Seller's bank-ledger token for the payout leg of a release/split.</summary>
    public string? SellerAccountToken { get; private set; }

    // ── Fee fields (from payment link at creation time) ──────────────
    /// <summary>Delivery fee charged to the buyer (no platform fee applied).</summary>
    public decimal DeliveryFee { get; private set; }
    /// <summary>Seller platform fee in basis points (100 = 1%).</summary>
    public int SellerFeeBps { get; private set; }
    /// <summary>Escrow amount (item value) — excludes delivery fee and fees.</summary>
    public decimal EscrowAmount { get; private set; }

    // ── Buyer Lock & Public ID Hardening (§2.3) ─────────────────────
    /// <summary>
    /// The internal account ID of the buyer locked at link-creation time.
    /// Mutable only while status IN (AwaitingFunding) — never once Funded or later.
    /// This is what gets checked at /pay/{token} access time, not the public ID.
    /// </summary>
    public Guid? LockedBuyerAccountId { get; private set; }

    // ── Reputation sponsorship (EscrowID_Hardening §17–§19, roadmap D-3) ──
    /// <summary>
    /// The trusted user whose reputation backs this transaction ("Reputation Sponsor").
    /// Null when the transaction is unsupported. NEVER a participant — the sponsor is
    /// a distinct role that must be surfaced separately from buyer/seller (§17).
    /// Set at creation only; immutable for the transaction's life (§14 historical
    /// validity: later revocation of the delegation never mutates this transaction).
    /// </summary>
    public Guid? SponsorUserId { get; private set; }

    /// <summary>
    /// The delegation that authorized the sponsorship (§18/§19). Immutable anchor for
    /// the authorization chain: who authorized, under what scope, until when, and
    /// whether it was later revoked/re-delegated.
    /// </summary>
    public Guid? DelegationId { get; private set; }

    /// <summary>
    /// The authenticated user who INITIATED the sponsored operation (the delegate, e.g.
    /// Alice) — distinct from the sponsor (Bob) and from the seller. Answers §19's
    /// "Who initiated the operation?" without conflating roles.
    /// </summary>
    public Guid? CreatedByUserId { get; private set; }

    private readonly List<TransactionEvent> _events = [];
    public IReadOnlyCollection<TransactionEvent> Events => _events.AsReadOnly();

    private Transaction()
    {
        Reference = string.Empty;
        Currency = string.Empty;
        Description = string.Empty;
    }

    public Transaction(
        Guid buyerId,
        Guid sellerId,
        decimal amount,
        string currency,
        string description,
        int timelineDays,
        decimal deliveryFee = 0,
        int sellerFeeBps = 100,
        decimal escrowAmount = 0,
        Guid? sponsorUserId = null,
        Guid? delegationId = null,
        Guid? createdByUserId = null)
    {
        Reference = GenerateReference();
        BuyerId = buyerId;
        SellerId = sellerId;
        Amount = amount;
        Currency = currency;
        Description = description;
        TimelineDays = timelineDays;
        DeliveryFee = deliveryFee;
        SellerFeeBps = sellerFeeBps;
        EscrowAmount = escrowAmount > 0 ? escrowAmount : amount;
        Status = TransactionStatus.AwaitingFunding;

        // Lock the buyer at creation time (§2.1 step 4)
        LockedBuyerAccountId = buyerId;

        // Reputation sponsorship (§17–§19, roadmap D-3): stamped once, at creation,
        // from the validated delegation. Creation-only by design — a later delegation
        // revocation must never mutate a transaction that was already created under
        // it (§14 historical validity, Test 16).
        SponsorUserId = sponsorUserId;
        DelegationId = delegationId;
        CreatedByUserId = createdByUserId;

        AddEvent(TransactionStatus.Created, TransactionStatus.AwaitingFunding, buyerId);
    }

    /// <summary>
    /// Reassigns the locked buyer — allowed only while status is AwaitingFunding (§2.3).
    /// Every reassignment should be accompanied by an audit log entry (handled by caller).
    /// </summary>
    public void ReassignBuyer(Guid newBuyerId)
    {
        if (Status != TransactionStatus.AwaitingFunding)
            throw new InvalidOperationException(
                $"Cannot reassign buyer: transaction is in {Status} status. " +
                "Reassignment is only allowed while AwaitingFunding.");

        var oldBuyerId = LockedBuyerAccountId;
        LockedBuyerAccountId = newBuyerId;
        UpdatedAt = DateTime.UtcNow;

        AddEvent(TransactionStatus.AwaitingFunding, TransactionStatus.AwaitingFunding, newBuyerId,
            $"Buyer reassigned from {oldBuyerId:N} to {newBuyerId:N}");
    }

    /// <summary>
    /// Returns true if the given user ID matches the locked buyer and the transaction is still mutable.
    /// </summary>
    public bool IsLockedBuyer(Guid userId) =>
        LockedBuyerAccountId.HasValue && LockedBuyerAccountId.Value == userId;

    // ── State machine (EscrowID_Hardening spec §21) ─────────────────────

    /// <summary>
    /// Allowed status transitions — the union of the F# engine's legal transitions
    /// (PayGuard.EscrowEngine Workflows.fs) and the governed admin-override paths
    /// (RuleOverrideService) the service layer relies on. The F# engine remains the
    /// service-layer authority; this map is the domain-level backstop that makes an
    /// illegal transition unrepresentable even when a caller skips the engine check.
    ///
    /// Enforced invariants: (1) terminal states (PayoutSettled, PayoutFailed,
    /// Cancelled) have no outgoing transitions and can never be corrupted; (2) a
    /// state may never transition to itself (the "REDEEMED -> REDEEMED" class of
    /// replay); (3) payout tracking only follows its defined successors.
    /// MarkPayoutSettled/MarkPayoutFailed are deliberately idempotent — webhook
    /// double-delivery must not fail a confirm — but every other illegal
    /// transition throws.
    /// </summary>
    private static readonly IReadOnlyDictionary<TransactionStatus, TransactionStatus[]> AllowedTransitions =
        new Dictionary<TransactionStatus, TransactionStatus[]>
        {
            [TransactionStatus.Created] = [TransactionStatus.AwaitingFunding, TransactionStatus.Funded],
            [TransactionStatus.AwaitingFunding] =
            [
                TransactionStatus.Funded, TransactionStatus.InProgress, TransactionStatus.Disputed,
                TransactionStatus.Cancelled, TransactionStatus.Refunded, TransactionStatus.Released
            ],
            [TransactionStatus.Funded] =
            [
                TransactionStatus.InProgress, TransactionStatus.Disputed,
                TransactionStatus.Refunded, TransactionStatus.Released, TransactionStatus.Cancelled
            ],
            [TransactionStatus.InProgress] =
            [
                TransactionStatus.Delivered, TransactionStatus.Disputed,
                TransactionStatus.Refunded, TransactionStatus.Released, TransactionStatus.Cancelled
            ],
            [TransactionStatus.Delivered] =
            [
                TransactionStatus.Released, TransactionStatus.Disputed,
                TransactionStatus.Refunded, TransactionStatus.Cancelled
            ],
            [TransactionStatus.Disputed] =
            [
                TransactionStatus.UnderReview, TransactionStatus.Released,
                TransactionStatus.Refunded, TransactionStatus.Cancelled
            ],
            [TransactionStatus.UnderReview] =
                [TransactionStatus.Released, TransactionStatus.Refunded, TransactionStatus.Cancelled],
            [TransactionStatus.Released] =
                [TransactionStatus.PayoutInitiated, TransactionStatus.Refunded],
            [TransactionStatus.Refunded] =
                [TransactionStatus.PayoutInitiated],
            [TransactionStatus.PayoutInitiated] =
                [TransactionStatus.PayoutSettled, TransactionStatus.PayoutFailed],
            // Terminal states — no outgoing transitions (§21).
            [TransactionStatus.PayoutSettled] = [],
            [TransactionStatus.PayoutFailed] = [],
            [TransactionStatus.Cancelled] = [],
        };

    /// <summary>
    /// Throws unless the current status may legally transition to <paramref name="target"/>
    /// (spec §21 — transitions MUST be validated; illegal transitions are domain-level
    /// programming errors and are unrepresentable).
    /// </summary>
    private void EnsureCanTransition(TransactionStatus target,
        [System.Runtime.CompilerServices.CallerMemberName] string operation = "")
    {
        if (!AllowedTransitions.TryGetValue(Status, out var allowed) || !allowed.Contains(target))
            throw new InvalidOperationException(
                $"Illegal transaction state transition {Status} -> {target} via {operation} " +
                "(spec §21): terminal states are immutable and self/duplicate transitions are rejected.");
    }

    public void MarkFunded()
    {
        EnsureCanTransition(TransactionStatus.Funded);
        Status = TransactionStatus.Funded;
        FundedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
        AddEvent(TransactionStatus.AwaitingFunding, TransactionStatus.Funded, BuyerId);
    }

    /// <summary>
    /// Records the processor escrow hold created at funding (non-custodial money movement).
    /// Idempotent — re-attaching the same hold is a no-op.
    /// </summary>
    public void AttachEscrowHold(string holdId, string? buyerToken, string? sellerToken)
    {
        if (PaymentProviderHoldId == holdId)
            return;
        PaymentProviderHoldId = holdId;
        BuyerAccountToken = buyerToken;
        SellerAccountToken = sellerToken;
        UpdatedAt = DateTime.UtcNow;
    }

    public void MarkInProgress()
    {
        EnsureCanTransition(TransactionStatus.InProgress);
        Status = TransactionStatus.InProgress;
        UpdatedAt = DateTime.UtcNow;
        AddEvent(TransactionStatus.Funded, TransactionStatus.InProgress, SellerId);
    }

    public void MarkDelivered()
    {
        EnsureCanTransition(TransactionStatus.Delivered);
        Status = TransactionStatus.Delivered;
        DeliveredAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
        AddEvent(TransactionStatus.InProgress, TransactionStatus.Delivered, BuyerId);
    }

    public void MarkReleased(string settlementRef)
    {
        EnsureCanTransition(TransactionStatus.Released);
        AddEvent(Status, TransactionStatus.Released, SellerId, settlementRef);
        Status = TransactionStatus.Released;
        ReleasedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    public void MarkPayoutInitiated(string transferRef)
    {
        EnsureCanTransition(TransactionStatus.PayoutInitiated);
        var previousStatus = Status;
        PayoutTransferRef = transferRef;
        PayoutInitiatedAt = DateTime.UtcNow;
        Status = TransactionStatus.PayoutInitiated;
        UpdatedAt = DateTime.UtcNow;
        AddEvent(previousStatus, TransactionStatus.PayoutInitiated, SellerId, transferRef);
    }

    public void MarkPayoutSettled()
    {
        // Idempotent webhook confirm: Paystack may deliver the same event twice —
        // a repeated confirm of an already-settled payout is a no-op, not an error.
        if (Status == TransactionStatus.PayoutSettled) return;
        EnsureCanTransition(TransactionStatus.PayoutSettled);
        PayoutSettledAt = DateTime.UtcNow;
        Status = TransactionStatus.PayoutSettled;
        UpdatedAt = DateTime.UtcNow;
        AddEvent(TransactionStatus.PayoutInitiated, TransactionStatus.PayoutSettled, SellerId);
    }

    public void MarkPayoutFailed(string reason)
    {
        // Idempotent webhook confirm (see MarkPayoutSettled).
        if (Status == TransactionStatus.PayoutFailed) return;
        EnsureCanTransition(TransactionStatus.PayoutFailed);
        PayoutFailedReason = reason;
        Status = TransactionStatus.PayoutFailed;
        UpdatedAt = DateTime.UtcNow;
        AddEvent(TransactionStatus.PayoutInitiated, TransactionStatus.PayoutFailed, SellerId, reason);
    }

    public void MarkRefunded(string reason)
    {
        EnsureCanTransition(TransactionStatus.Refunded);
        AddEvent(Status, TransactionStatus.Refunded, BuyerId, reason);
        Status = TransactionStatus.Refunded;
        RefundedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    public void MarkCancelled(string reason)
    {
        EnsureCanTransition(TransactionStatus.Cancelled);
        var previousStatus = Status;
        Status = TransactionStatus.Cancelled;
        CancelledAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
        AddEvent(previousStatus, TransactionStatus.Cancelled, BuyerId, reason);
    }

    public void SetFraudOnLastEvent(int? score, string? level, string? action)
    {
        var lastEvent = _events.LastOrDefault();
        if (lastEvent is not null)
        {
            lastEvent.SetFraudResult(score, level, action);
        }
    }

    public void OpenDispute(Guid disputeId)
    {
        EnsureCanTransition(TransactionStatus.Disputed);
        var previousStatus = Status;
        DisputeId = disputeId;
        Status = TransactionStatus.Disputed;
        UpdatedAt = DateTime.UtcNow;
        AddEvent(previousStatus, TransactionStatus.Disputed, BuyerId);
    }

    public void MarkUnderReview()
    {
        EnsureCanTransition(TransactionStatus.UnderReview);
        Status = TransactionStatus.UnderReview;
        UpdatedAt = DateTime.UtcNow;
        AddEvent(TransactionStatus.Disputed, TransactionStatus.UnderReview, BuyerId);
    }

    private void AddEvent(TransactionStatus from, TransactionStatus to, Guid actorId, string? reason = null,
        int? fraudScore = null, string? fraudLevel = null, string? fraudAction = null)
    {
        _events.Add(new TransactionEvent(Id, from, to, actorId, reason, fraudScore, fraudLevel, fraudAction));
    }

    /// <summary>
    /// Generates a unique transaction reference, e.g. PG-250805-0930-A7K3QZ.
    /// The Reference column has a UNIQUE index and a 20-char limit.
    ///
    /// Entropy: minute-level timestamp + 6 random base36 chars ≈ 2.2 billion
    /// combinations per minute (the previous 4-digit suffix was only 9,000 per
    /// second, which could collide when two transactions were created in the
    /// same second — a real unique-index violation risk under load).
    /// </summary>
    private static string GenerateReference()
    {
        var timestamp = DateTime.UtcNow.ToString("yyMMddHHmm");
        Span<char> random = stackalloc char[6];
        for (int i = 0; i < random.Length; i++)
        {
            random[i] = ReferenceAlphabet[RandomNumberGenerator.GetInt32(ReferenceAlphabet.Length)];
        }
        return $"PG-{timestamp}-{new string(random)}";
    }

    /// <summary>
    /// Base36 alphabet (0-9, A-Z) — no visual-ambiguity characters excluded
    /// since references are machine-consumed; keeps the suffix compact.
    /// </summary>
    private const string ReferenceAlphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
}
