namespace PayGuard.Payments.Application;

public record InitializePaymentCommand(
    Guid TransactionId,
    Guid UserId,
    decimal Amount,
    string Currency,
    string Email,
    string? CallbackUrl);

public record VerifyPaymentCommand(
    string Reference,
    Guid UserId);

public record AssignVirtualAccountCommand(
    Guid UserId,
    string Email,
    string FirstName,
    string LastName,
    string? Phone);

public record PaymentResult(
    Guid Id,
    Guid TransactionId,
    Guid UserId,
    decimal Amount,
    string Currency,
    string Status,
    string? PaystackReference,
    string? PaystackAuthorizationUrl,
    string? PaystackAccessCode,
    DateTime? PaidAt,
    string? FailureReason);

public record VirtualAccountResult(
    Guid Id,
    Guid UserId,
    string? CustomerCode,
    string AccountNumber,
    string AccountName,
    string BankName,
    string BankSlug,
    bool IsActive,
    DateTime AssignedAt,
    DateTime? DeactivatedAt);

public record WebhookResult(
    string Event,
    string PaystackReference,
    bool Processed,
    string Message,
    Guid? PaymentId,
    Guid? TransactionId,
    Guid? UserId,
    decimal? Amount,
    string? Currency)
{
    public bool IsVirtualAccountFunding { get; init; }
}
