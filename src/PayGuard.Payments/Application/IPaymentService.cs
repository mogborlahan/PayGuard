using PayGuard.Payments.Domain;
using PayGuard.Shared.Extensions;

namespace PayGuard.Payments.Application;

/// <summary>Command to initialize a Paystack payment for an escrow transaction.</summary>
public record InitializePaymentCommand(
    Guid TransactionId,
    Guid UserId,
    decimal Amount,
    string Currency,
    string Email,
    string? CallbackUrl);

/// <summary>Command to verify a Paystack payment reference after completion.</summary>
public record VerifyPaymentCommand(string Reference, Guid UserId);

/// <summary>Payment details including Paystack transaction reference and status.</summary>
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

// ── Virtual Account Records ───────────────────────────────────────────
/// <summary>Command to assign a dedicated virtual account for a user.</summary>
public record AssignVirtualAccountCommand(
    Guid UserId,
    string Email,
    string FirstName,
    string LastName,
    string? Phone);

/// <summary>Details of a Paystack dedicated virtual account.</summary>
public record VirtualAccountResult(
    Guid Id,
    Guid UserId,
    string CustomerCode,
    string AccountNumber,
    string AccountName,
    string BankName,
    string BankSlug,
    bool IsActive,
    DateTime AssignedAt,
    DateTime? DeactivatedAt);

/// <summary>Result of processing a Paystack webhook event.</summary>
public record WebhookResult(
    string Event,
    string PaystackReference,
    bool Processed,
    string? Message,
    Guid? PaymentId,
    Guid? TransactionId,
    Guid? UserId,
    decimal? Amount,
    string? Currency,
    bool IsVirtualAccountFunding = false);

/// <summary>Service for payment processing via the Paystack gateway.</summary>
public interface IPaymentService
{
    Task<Result<PaymentResult>> InitializePaymentAsync(InitializePaymentCommand command);
    Task<Result<PaymentResult>> VerifyPaymentAsync(VerifyPaymentCommand command);
    Task<Result<PaymentResult>> GetPaymentAsync(Guid id);
    Task<Result<PaymentResult>> GetPaymentByTransactionAsync(Guid transactionId);
    Task<Result<IReadOnlyList<PaymentResult>>> GetPaymentsAsync(
        int page = 1, int pageSize = 50, PaymentStatus? status = null, string? search = null);

    /// <summary>
    /// Processes an incoming Paystack webhook event. Validates the event type,
    /// checks idempotency via Redis, and handles <c>charge.success</c> events
    /// by marking the payment as successful and funding the escrow transaction.
    /// </summary>
    Task<Result<WebhookResult>> HandleWebhookAsync(string rawBody, string paystackSignature);

    // ── Virtual Accounts ────────────────────────────────────────────────
    /// <summary>
    /// Assigns a dedicated virtual account for the user via Paystack.
    /// If the user already has an active virtual account, returns the existing one.
    /// </summary>
    Task<Result<VirtualAccountResult>> AssignVirtualAccountAsync(AssignVirtualAccountCommand command);

    /// <summary>
    /// Gets the currently active virtual account for the specified user.
    /// Returns failure if no active virtual account exists.
    /// </summary>
    Task<Result<VirtualAccountResult>> GetVirtualAccountAsync(Guid userId);

    /// <summary>
    /// Deactivates the user's current virtual account. The user can request
    /// a new assignment later.
    /// </summary>
    Task<Result> DeactivateVirtualAccountAsync(Guid userId);

    /// <summary>
    /// Returns all virtual accounts with optional active-only filter for admin reconciliation.
    /// </summary>
    Task<Result<IReadOnlyList<VirtualAccountResult>>> GetAllVirtualAccountsAsync(bool? activeOnly = null);
}
