namespace PayGuard.Shared.Enums;

public enum TransactionStatus
{
    Created = 0,
    AwaitingFunding = 1,
    Funded = 2,
    InProgress = 3,
    Delivered = 4,
    Disputed = 5,
    UnderReview = 6,
    Released = 7,
    Refunded = 8,
    Cancelled = 9
}
