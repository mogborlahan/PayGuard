namespace PayGuard.Payments.Domain;

public enum PaymentLinkStatus
{
    Active = 0,
    Used = 1,
    Expired = 2,
    Cancelled = 3
}
