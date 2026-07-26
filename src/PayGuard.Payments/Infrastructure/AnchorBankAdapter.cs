using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Payments.Infrastructure;

/// <summary>
/// Anchor (anchorbank.com) implementation of <see cref="IPaymentProviderAdapter"/> — backup payment
/// provider via Anchor's banking-as-a-service API. Provides payments, transfers, and virtual accounts.
/// 
/// API docs: https://docs.anchor.com/reference
/// Requires Anchor:SecretKey configuration.
/// </summary>
public class AnchorBankAdapter : IPaymentProviderAdapter
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<AnchorBankAdapter> _logger;
    private readonly string _secretKey;
    private readonly bool _useMockMode;

    public string ProviderName => "anchor";
    public ProviderCapabilities Capabilities => ProviderCapabilities.All;

    public AnchorBankAdapter(
        HttpClient httpClient,
        ILogger<AnchorBankAdapter> logger,
        string secretKey)
    {
        _httpClient = httpClient;
        _logger = logger;
        _secretKey = secretKey;
        _useMockMode = string.IsNullOrEmpty(secretKey) || secretKey.Contains("test", StringComparison.OrdinalIgnoreCase);
    }

    // ── Payment Operations ────────────────────────────────────────

    public async Task<InitializeResult> InitializePaymentAsync(PaymentRequest request)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[ANCHOR MOCK] Initializing payment {Ref}: {Amount} {Email}", request.Reference, request.Amount, request.Email);
            return new InitializeResult(true, null, "https://mock-anchor-checkout.com/" + request.Reference, request.Reference, $"ANCHOR-MOCK-{Guid.NewGuid():N}");
        }

        try
        {
            var payload = new
            {
                amount = (long)(request.Amount * 100),
                currency = "NGN",
                reference = request.Reference,
                redirect_url = request.CallbackUrl,
                description = $"Payment {request.Reference}"
            };

            var response = await _httpClient.PostAsJsonAsync("/v1/checkout/sessions", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<AnchorInitResponse>(json, JsonOptions);

            if (result?.Data is null)
                return new InitializeResult(false, result?.Message ?? "Anchor initialization failed", null, null, null);

            return new InitializeResult(true, null, result.Data.CheckoutUrl, result.Data.SessionId, result.Data.SessionId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Anchor payment initialization failed for {Ref}", request.Reference);
            return new InitializeResult(false, $"Anchor: {ex.Message}", null, null, null);
        }
    }

    public async Task<VerifyResult> VerifyPaymentAsync(string reference)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[ANCHOR MOCK] Verifying payment {Ref}", reference);
            return new VerifyResult(true, null, "successful", 0, "NGN", null);
        }

        try
        {
            var response = await _httpClient.GetAsync($"/v1/checkout/sessions/{Uri.EscapeDataString(reference)}");
            if (!response.IsSuccessStatusCode)
                return new VerifyResult(false, $"Anchor returned {response.StatusCode}", null, 0, "NGN", null);

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<AnchorVerifyResponse>(json, JsonOptions);

            if (result?.Data is null)
                return new VerifyResult(false, result?.Message ?? "Verification failed", null, 0, "NGN", null);

            return new VerifyResult(
                result.Data.Status == "completed" || result.Data.Status == "successful",
                null,
                result.Data.Status,
                result.Data.Amount ?? 0,
                result.Data.Currency ?? "NGN",
                result.Data.Customer?.Email);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Anchor payment verification failed for {Ref}", reference);
            return new VerifyResult(false, ex.Message, null, 0, "NGN", null);
        }
    }

    // ── Transfer/Payout Operations ────────────────────────────────

    public async Task<ResolveAccountResult> ResolveAccountAsync(string accountNumber, string bankCode)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[ANCHOR MOCK] Resolving account {Acc}/{Bank}", accountNumber, bankCode);
            return new ResolveAccountResult(true, null, accountNumber, $"Mock Holder ({bankCode})", bankCode);
        }

        try
        {
            var payload = new { account_number = accountNumber, bank_code = bankCode };
            var response = await _httpClient.PostAsJsonAsync("/v1/accounts/resolve", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<AnchorResolveAccountResponse>(json, JsonOptions);

            if (result?.Data is null)
                return new ResolveAccountResult(false, result?.Message ?? "Account resolution failed", null, null, null);

            return new ResolveAccountResult(true, null, result.Data.AccountNumber, result.Data.AccountName, bankCode);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Anchor account resolution failed for {Acc}/{Bank}", accountNumber, bankCode);
            return new ResolveAccountResult(false, ex.Message, null, null, null);
        }
    }

    public async Task<RecipientResult> CreateTransferRecipientAsync(string name, string accountNumber, string bankCode, string currency)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[ANCHOR MOCK] Creating recipient: {Name}/{Acc}/{Bank}", name, accountNumber, bankCode);
            return new RecipientResult(true, null, $"ANCHOR-RCP-MOCK-{Guid.NewGuid():N}");
        }

        try
        {
            var payload = new
            {
                name,
                account_number = accountNumber,
                bank_code = bankCode,
                currency = currency ?? "NGN"
            };

            var response = await _httpClient.PostAsJsonAsync("/v1/beneficiaries", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<AnchorRecipientResponse>(json, JsonOptions);

            if (result?.Data is null)
                return new RecipientResult(false, result?.Message ?? "Recipient creation failed", null);

            return new RecipientResult(true, null, result.Data.RecipientCode);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Anchor recipient creation failed for {Name}/{Acc}", name, accountNumber);
            return new RecipientResult(false, ex.Message, null);
        }
    }

    public async Task<TransferStatusResult> InitiateTransferAsync(TransferRequest request)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[ANCHOR MOCK] Initiating transfer: {Ref} {AmountKobo} to {Recipient}", request.Reference, request.AmountKobo, request.Recipient);
            return new TransferStatusResult(true, null, $"ANCHOR-TRF-MOCK-{Guid.NewGuid():N}", "successful", (request.AmountKobo / 100m).ToString("F2"), "NGN");
        }

        try
        {
            var payload = new
            {
                amount = request.AmountKobo,
                currency = "NGN",
                beneficiary_id = request.Recipient,
                reference = request.Reference,
                reason = request.Reason ?? "Transfer"
            };

            var response = await _httpClient.PostAsJsonAsync("/v1/transfers", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<AnchorTransferResponse>(json, JsonOptions);

            if (result?.Data is null)
                return new TransferStatusResult(false, result?.Message ?? "Transfer initiation failed", null, null, null, null);

            return new TransferStatusResult(true, null, result.Data.Reference, result.Data.Status, (result.Data.Amount / 100m).ToString("F2"), "NGN");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Anchor transfer initiation failed for {Ref}", request.Reference);
            return new TransferStatusResult(false, ex.Message, null, null, null, null);
        }
    }

    public async Task<TransferStatusResult> VerifyTransferAsync(string transferReference)
    {
        if (_useMockMode)
            return new TransferStatusResult(true, null, transferReference, "successful", null, "NGN");

        try
        {
            var response = await _httpClient.GetAsync($"/v1/transfers/{Uri.EscapeDataString(transferReference)}");
            if (!response.IsSuccessStatusCode)
                return new TransferStatusResult(false, $"Anchor returned {response.StatusCode}", null, null, null, null);

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<AnchorTransferResponse>(json, JsonOptions);

            if (result?.Data is null)
                return new TransferStatusResult(false, result?.Message ?? "Transfer verification failed", null, null, null, null);

            return new TransferStatusResult(true, null, result.Data.Reference, result.Data.Status, (result.Data.Amount / 100m).ToString("F2"), "NGN");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Anchor transfer verification failed for {Ref}", transferReference);
            return new TransferStatusResult(false, ex.Message, null, null, null, null);
        }
    }

    // ── Webhook Handling ──────────────────────────────────────────

    public async Task<WebhookHandleResult> HandleWebhookAsync(string rawBody, string signatureHeader)
    {
        if (_useMockMode)
            return new WebhookHandleResult(true, null, "charge.success", $"ANCHOR-MOCK-{Guid.NewGuid():N}", true);

        try
        {
            var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            var eventType = root.TryGetProperty("event", out var evt) ? evt.GetString() : "unknown";
            var data = root.TryGetProperty("data", out var d) ? d : default;
            var reference = data.TryGetProperty("reference", out var refProp) ? refProp.GetString() : null;

            return new WebhookHandleResult(true, null, eventType, reference, true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Anchor webhook processing failed");
            return new WebhookHandleResult(false, ex.Message, null, null, false);
        }
    }

    // ── Health ─────────────────────────────────────────────────────

    public async Task<ProviderHealthStatus> GetHealthStatusAsync()
    {
        if (_useMockMode)
            return new ProviderHealthStatus(ProviderName, true, 0, 0, DateTime.UtcNow);

        try
        {
            var response = await _httpClient.GetAsync("/v1/health");
            return new ProviderHealthStatus(ProviderName, response.IsSuccessStatusCode, 0, response.IsSuccessStatusCode ? 0 : 1.0, DateTime.UtcNow);
        }
        catch
        {
            return new ProviderHealthStatus(ProviderName, false, 1, 1.0, DateTime.UtcNow);
        }
    }

    // ── JSON Options ──────────────────────────────────────────────

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    // ── Anchor API DTOs ──────────────────────────────────────────

    private record AnchorInitResponse(
        [property: JsonPropertyName("status")] bool Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] AnchorInitData? Data);

    private record AnchorInitData(
        [property: JsonPropertyName("session_id")] string? SessionId,
        [property: JsonPropertyName("checkout_url")] string? CheckoutUrl);

    private record AnchorVerifyResponse(
        [property: JsonPropertyName("status")] bool Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] AnchorVerifyData? Data);

    private record AnchorVerifyData(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("amount")] decimal? Amount,
        [property: JsonPropertyName("currency")] string? Currency,
        [property: JsonPropertyName("customer")] AnchorCustomer? Customer);

    private record AnchorCustomer(
        [property: JsonPropertyName("email")] string? Email);

    private record AnchorResolveAccountResponse(
        [property: JsonPropertyName("status")] bool Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] AnchorAccountData? Data);

    private record AnchorAccountData(
        [property: JsonPropertyName("account_number")] string? AccountNumber,
        [property: JsonPropertyName("account_name")] string? AccountName);

    private record AnchorRecipientResponse(
        [property: JsonPropertyName("status")] bool Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] AnchorBeneficiaryData? Data);

    private record AnchorBeneficiaryData(
        [property: JsonPropertyName("recipient_code")] string? RecipientCode);

    private record AnchorTransferResponse(
        [property: JsonPropertyName("status")] bool Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] AnchorTransferData? Data);

    private record AnchorTransferData(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("reference")] string? Reference,
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("amount")] decimal Amount);
}
