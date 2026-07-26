using PayGuard.Shared.Abstractions;

namespace PayGuard.Escrow.Domain;

/// <summary>
/// Audit trail for every buyer reassignment on a transaction (§2.3, §7).
/// Append-only — never modified after creation.
/// </summary>
public class BuyerReassignment : BaseEntity
{
    /// <summary>The transaction whose buyer was reassigned.</summary>
    public Guid TransactionId { get; private set; }

    /// <summary>The previous buyer's internal account ID.</summary>
    public Guid OldBuyerAccountId { get; private set; }

    /// <summary>The new buyer's internal account ID.</summary>
    public Guid NewBuyerAccountId { get; private set; }

    /// <summary>The admin or system actor who performed the reassignment.</summary>
    public Guid ActorId { get; private set; }

    /// <summary>Reason for reassignment.</summary>
    public string? Reason { get; private set; }

    private BuyerReassignment() { }

    public BuyerReassignment(
        Guid transactionId,
        Guid oldBuyerAccountId,
        Guid newBuyerAccountId,
        Guid actorId,
        string? reason = null)
    {
        TransactionId = transactionId;
        OldBuyerAccountId = oldBuyerAccountId;
        NewBuyerAccountId = newBuyerAccountId;
        ActorId = actorId;
        Reason = reason;
    }
}
