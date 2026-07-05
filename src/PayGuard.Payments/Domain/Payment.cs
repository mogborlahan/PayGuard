using PayGuard.Shared.Abstractions;

namespace PayGuard.Payments.Domain;

public class Payment : BaseEntity, IAggregateRoot
{
    public Guid TransactionId { get; private set; }
    public Guid UserId { get; private set; }
    public decimal Amount { get; private set; }
    public string Currency { get; private set; }
    public PaymentStatus Status { get; private set; }
    public string? PaystackReference { get; private set; }
    public string? PaystackAccessCode { get; private set; }
    public string? PaystackAuthorizationUrl { get; private set; }
    public DateTime? PaidAt { get; private set; }
    public string? FailureReason { get; private set; }

    private Payment()
    {
        Currency = string.Empty;
    }

    public Payment(Guid transactionId, Guid userId, decimal amount, string currency, string email)
    {
        TransactionId = transactionId;
        UserId = userId;
        Amount = amount;
        Currency = currency.ToUpperInvariant();
        Status = PaymentStatus.Pending;
    }

    public void Initialize(string reference, string accessCode, string authorizationUrl)
    {
        PaystackReference = reference;
        PaystackAccessCode = accessCode;
        PaystackAuthorizationUrl = authorizationUrl;
        UpdatedAt = DateTime.UtcNow;
    }

    public void MarkSuccess()
    {
        Status = PaymentStatus.Success;
        PaidAt = DateTime.UtcNow;
        UpdatedAt = DateTime.UtcNow;
    }

    public void MarkFailed(string? reason = null)
    {
        Status = PaymentStatus.Failed;
        FailureReason = reason;
        UpdatedAt = DateTime.UtcNow;
    }
}
