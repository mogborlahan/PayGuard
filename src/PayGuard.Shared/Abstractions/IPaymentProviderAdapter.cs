using PayGuard.Shared.Extensions;

namespace PayGuard.Shared.Abstractions;

/// <summary>
/// Capabilities that a payment provider supports.
/// Used for routing decisions — never route a payment to a provider that can't handle it.
/// </summary>
[Flags]
public enum ProviderCapabilities
{
    None = 0,
    Payments = 1,
    Transfers = 2,
    VirtualAccounts = 4,
    All = Payments | Transfers | VirtualAccounts
}

/// <summary>
/// The current routing mode for payment provider selection (§6.3).
/// Configurable via the SuperAdmin configuration system.
/// </summary>
public enum RoutingMode
{
    SingleActive = 0,
    ManualFailover = 1,
    AutomaticFailover = 2,
    UserChoice = 3
}

/// <summary>
/// Provider-agnostic payment initialization request.
/// </summary>
public record PaymentRequest(
    decimal Amount,
    string Email,
    string Reference,
    string? CallbackUrl);

/// <summary>
/// Provider-agnostic payment initialization result.
/// </summary>
public record InitializeResult(
    bool Success,
    string? ErrorMessage,
    string? AuthorizationUrl,
    string? AccessCode,
    string? ProviderReference);

/// <summary>
/// Provider-agnostic payment verification result.
/// </summary>
public record VerifyResult(
    bool Success,
    string? ErrorMessage,
    string? Status,
    decimal Amount,
    string Currency,
    string? CustomerEmail);

/// <summary>
/// Provider-agnostic account resolution result.
/// </summary>
public record ResolveAccountResult(
    bool Success,
    string? ErrorMessage,
    string? AccountNumber,
    string? AccountName,
    string? BankId);

/// <summary>
/// Provider-agnostic transfer recipient creation result.
/// </summary>
public record RecipientResult(
    bool Success,
    string? ErrorMessage,
    string? RecipientCode);

/// <summary>
/// Provider-agnostic transfer initiation request.
/// Idempotency key is required — prevents duplicate transfers.
/// </summary>
public record TransferRequest(
    string Source,
    long AmountKobo,
    string Recipient,
    string Reference,
    string? Reason);

/// <summary>
/// Provider-agnostic transfer result.
/// </summary>
public record TransferStatusResult(
    bool Success,
    string? ErrorMessage,
    string? TransferReference,
    string? Status,
    string? Amount,
    string? Currency);

/// <summary>
/// Provider-agnostic webhook handling result.
/// </summary>
public record WebhookHandleResult(
    bool Success,
    string? ErrorMessage,
    string? EventType,
    string? Reference,
    bool Processed);

/// <summary>
/// Provider health status — computed, read-only.
/// Used by automatic failover routing decisions.
/// </summary>
public record ProviderHealthStatus(
    string ProviderName,
    bool IsHealthy,
    int ConsecutiveFailures,
    double ErrorRate,
    DateTime LastChecked);

/// <summary>
/// Multi-BaaS payment provider abstraction (§6.2).
/// Each concrete provider (Paystack, Flutterwave, etc.) implements this interface once.
/// EscrowService/PaymentService call the interface, never a specific provider's SDK directly.
/// A transaction's provider_id is immutable once set — failover affects only new transactions.
/// </summary>
public interface IPaymentProviderAdapter
{
    /// <summary>Unique name identifying this provider (e.g., "paystack", "flutterwave").</summary>
    string ProviderName { get; }

    /// <summary>Capabilities this provider supports (used for routing decisions).</summary>
    ProviderCapabilities Capabilities { get; }

    // ── Payment Operations ────────────────────────────────────────

    /// <summary>Initializes a payment with the provider.</summary>
    Task<InitializeResult> InitializePaymentAsync(PaymentRequest request);

    /// <summary>Verifies the status of a payment by provider reference.</summary>
    Task<VerifyResult> VerifyPaymentAsync(string reference);

    // ── Transfer/Payout Operations ────────────────────────────────

    /// <summary>Resolves a bank account number to verify ownership.</summary>
    Task<ResolveAccountResult> ResolveAccountAsync(string accountNumber, string bankCode);

    /// <summary>Creates a transfer recipient for future payouts.</summary>
    Task<RecipientResult> CreateTransferRecipientAsync(string name, string accountNumber, string bankCode, string currency);

    /// <summary>Initiates a transfer (payout). Idempotency key is required.</summary>
    Task<TransferStatusResult> InitiateTransferAsync(TransferRequest request);

    /// <summary>Verifies the status of a previously initiated transfer.</summary>
    Task<TransferStatusResult> VerifyTransferAsync(string transferReference);

    // ── Webhook Handling ──────────────────────────────────────────

    /// <summary>Validates and processes a webhook from this provider.</summary>
    Task<WebhookHandleResult> HandleWebhookAsync(string rawBody, string signatureHeader);

    // ── Health ─────────────────────────────────────────────────────

    /// <summary>Returns the current health status of this provider.</summary>
    Task<ProviderHealthStatus> GetHealthStatusAsync();
}
