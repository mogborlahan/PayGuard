using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Payments.Infrastructure;

/// <summary>
/// Standalone mock implementation of <see cref="IPaymentProviderAdapter"/> for development and testing.
/// Extracted from the mock mode that was previously baked into <see cref="PaystackClient"/>.
/// All operations auto-succeed with synthetic data — no real API calls are made.
/// 
/// Register as one of the providers in <see cref="ProviderRegistry"/> and toggle via
/// the SystemConfiguration: payment.adapter.mock_enabled = true
/// </summary>
public class MockPaymentAdapter : IPaymentProviderAdapter
{
    private readonly ILogger<MockPaymentAdapter> _logger;

    public string ProviderName => "mock";
    public ProviderCapabilities Capabilities => ProviderCapabilities.All;

    public MockPaymentAdapter(ILogger<MockPaymentAdapter> logger)
    {
        _logger = logger;
    }

    public Task<InitializeResult> InitializePaymentAsync(PaymentRequest request)
    {
        _logger.LogInformation("[MOCK PAYMENT] Initializing: Ref={Ref}, Amount={Amount}, Email={Email}",
            request.Reference, request.Amount, request.Email);

        var accessCode = Guid.NewGuid().ToString("N")[..12];
        return Task.FromResult(new InitializeResult(
            true, null,
            $"https://mock-checkout.payguard.local/{accessCode}",
            accessCode,
            $"MOCK-PSTK-{Guid.NewGuid():N}"));
    }

    public Task<VerifyResult> VerifyPaymentAsync(string reference)
    {
        _logger.LogInformation("[MOCK PAYMENT] Verifying: Ref={Ref}", reference);

        return Task.FromResult(new VerifyResult(
            true, null, "success", 50000m, "NGN", "mock-buyer@test.com"));
    }

    public Task<ResolveAccountResult> ResolveAccountAsync(string accountNumber, string bankCode)
    {
        _logger.LogInformation("[MOCK PAYMENT] Resolving account: {Acc}/{Bank}", accountNumber, bankCode);

        return Task.FromResult(new ResolveAccountResult(
            true, null, accountNumber, $"Mock Account Holder ({bankCode})", bankCode));
    }

    public Task<RecipientResult> CreateTransferRecipientAsync(string name, string accountNumber, string bankCode, string currency)
    {
        _logger.LogInformation("[MOCK PAYMENT] Creating recipient: {Name}/{Acc}/{Bank}", name, accountNumber, bankCode);

        return Task.FromResult(new RecipientResult(
            true, null, $"MOCK-RCP-{Guid.NewGuid():N}"));
    }

    public Task<TransferStatusResult> InitiateTransferAsync(TransferRequest request)
    {
        _logger.LogInformation("[MOCK PAYMENT] Initiating transfer: Ref={Ref}, Amount={AmountKobo}, Recipient={Recipient}",
            request.Reference, request.AmountKobo, request.Recipient);

        return Task.FromResult(new TransferStatusResult(
            true, null, $"MOCK-TRF-{Guid.NewGuid():N}", "success",
            (request.AmountKobo / 100m).ToString("F2"), "NGN"));
    }

    public Task<TransferStatusResult> VerifyTransferAsync(string transferReference)
    {
        return Task.FromResult(new TransferStatusResult(
            true, null, transferReference, "success", null, "NGN"));
    }

    public Task<WebhookHandleResult> HandleWebhookAsync(string rawBody, string signatureHeader)
    {
        _logger.LogInformation("[MOCK PAYMENT] Processing webhook");

        return Task.FromResult(new WebhookHandleResult(
            true, null, "charge.success", $"MOCK-REF-{Guid.NewGuid():N}", true));
    }

    public Task<ProviderHealthStatus> GetHealthStatusAsync()
    {
        return Task.FromResult(new ProviderHealthStatus(
            "mock", true, 0, 0, DateTime.UtcNow));
    }
}
