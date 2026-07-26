using PayGuard.Payments.Infrastructure;

namespace PayGuard.Payments.Application;

public interface IPaystackClient
{
    Task<PaystackInitializeResponse?> InitializeAsync(PaystackInitializeRequest request);
    Task<PaystackVerifyResponse?> VerifyAsync(string reference);
    Task<PaystackAssignDvaResponse?> AssignDedicatedAccountAsync(PaystackAssignDvaRequest request);
    Task<PaystackDeactivateDvaResponse?> DeactivateDedicatedAccountAsync(int dedicatedAccountId);

    // ── Transfer API (Payout Settlement) ──────────────────────────
    Task<PaystackResolveAccountResponse?> ResolveAccountAsync(string accountNumber, string bankCode);
    Task<PaystackRecipientResponse?> CreateTransferRecipientAsync(PaystackRecipientRequest request);
    Task<PaystackTransferResponse?> InitiateTransferAsync(PaystackTransferRequest request);
    Task<PaystackTransferResponse?> VerifyTransferAsync(string transferReference);
}
