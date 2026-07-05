using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;

namespace PayGuard.Escrow.Domain;

public class Transaction : BaseEntity, IAggregateRoot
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
        int timelineDays)
    {
        Reference = GenerateReference();
        BuyerId = buyerId;
        SellerId = sellerId;
        Amount = amount;
        Currency = currency;
        Description = description;
        TimelineDays = timelineDays;
        Status = TransactionStatus.AwaitingFunding;

        AddEvent(TransactionStatus.Created, TransactionStatus.AwaitingFunding, buyerId);
    }

    public void MarkFunded()
    {
        Status = TransactionStatus.Funded;
        FundedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
        AddEvent(TransactionStatus.AwaitingFunding, TransactionStatus.Funded, BuyerId);
    }

    public void MarkInProgress()
    {
        Status = TransactionStatus.InProgress;
        UpdatedAt = DateTime.UtcNow;
        AddEvent(TransactionStatus.Funded, TransactionStatus.InProgress, SellerId);
    }

    public void MarkDelivered()
    {
        Status = TransactionStatus.Delivered;
        DeliveredAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
        AddEvent(TransactionStatus.InProgress, TransactionStatus.Delivered, BuyerId);
    }

    public void MarkReleased(string settlementRef)
    {
        AddEvent(Status, TransactionStatus.Released, SellerId, settlementRef);
        Status = TransactionStatus.Released;
        ReleasedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    public void MarkRefunded(string reason)
    {
        AddEvent(Status, TransactionStatus.Refunded, BuyerId, reason);
        Status = TransactionStatus.Refunded;
        RefundedAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    public void MarkCancelled(string reason)
    {
        Status = TransactionStatus.Cancelled;
        CancelledAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
        AddEvent(Status, TransactionStatus.Cancelled, BuyerId, reason);
    }

    /// <summary>Attaches fraud detection results to the most recent event in the transaction's event list.</summary>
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
        DisputeId = disputeId;
        Status = TransactionStatus.Disputed;
        UpdatedAt = DateTime.UtcNow;
        AddEvent(Status, TransactionStatus.Disputed, BuyerId);
    }

    public void MarkUnderReview()
    {
        Status = TransactionStatus.UnderReview;
        UpdatedAt = DateTime.UtcNow;
        AddEvent(TransactionStatus.Disputed, TransactionStatus.UnderReview, BuyerId);
    }

    private void AddEvent(TransactionStatus from, TransactionStatus to, Guid actorId, string? reason = null,
        int? fraudScore = null, string? fraudLevel = null, string? fraudAction = null)
    {
        _events.Add(new TransactionEvent(Id, from, to, actorId, reason, fraudScore, fraudLevel, fraudAction));
    }

    private static string GenerateReference()
    {
        var timestamp = DateTime.UtcNow.ToString("yyMMddHHmmss");
        var random = Random.Shared.Next(1000, 9999);
        return $"PG-{timestamp}-{random}";
    }
}
