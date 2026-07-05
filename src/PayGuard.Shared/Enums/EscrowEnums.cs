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

public enum DisputeStatus
{
    Open = 0,
    UnderReview = 1,
    Resolved = 2,
    Dismissed = 3
}
