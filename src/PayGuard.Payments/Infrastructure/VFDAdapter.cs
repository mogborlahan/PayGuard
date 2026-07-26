using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Payments.Infrastructure;

/// <summary>
/// VFD Microfinance Bank Nigeria implementation of <see cref="IPaymentProviderAdapter"/> — backup
/// payment provider via VFD's digital banking API. Provides payments, transfers, and virtual accounts.
/// 
/// Requires VFD:SecretKey and VFD:ClientId configuration.
/// </summary>
public class VFDAdapter : IPaymentProviderAdapter
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<VFDAdapter> _logger;
    private readonly string _clientId;
    private readonly string _secretKey;
    private readonly bool _useMockMode;

    public string ProviderName => "vfd";
    public ProviderCapabilities Capabilities => ProviderCapabilities.All;

    public VFDAdapter(
        HttpClient httpClient,
        ILogger<VFDAdapter> logger,
        string clientId,
        string secretKey)
    {
        _httpClient = httpClient;
        _logger = logger;
        _clientId = clientId;
        _secretKey = secretKey;
        _useMockMode = string.IsNullOrEmpty(secretKey) || secretKey.Contains("test", StringComparison.OrdinalIgnoreCase);
    }

    // ── Payment Operations ────────────────────────────────────────

    public async Task<InitializeResult> InitializePaymentAsync(PaymentRequest request)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[VFD MOCK] Initializing payment {Ref}: {Amount} {Email}", request.Reference, request.Amount, request.Email);
            return new InitializeResult(true, null, "https://mock-vfd-checkout.com/" + request.Reference, request.Reference, $"VFD-MOCK-{Guid.NewGuid():N}");
        }

        try
        {
            var payload = new
            {
                amount = (long)(request.Amount * 100),
                currency = "NGN",
                txRef = request.Reference,
                email = request.Email,
                callbackUrl = request.CallbackUrl
            };

            var response = await _httpClient.PostAsJsonAsync("/api/v1/payments/initiate", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<VFDInitResponse>(json, JsonOptions);

            if (result is null || !result.Status)
                return new InitializeResult(false, result?.Message ?? "VFD initialization failed", null, null, null);

            return new InitializeResult(true, null, result.Data?.CheckoutUrl, result.Data?.TxRef, result.Data?.TransactionId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "VFD payment initialization failed for {Ref}", request.Reference);
            return new InitializeResult(false, $"VFD: {ex.Message}", null, null, null);
        }
    }

    public async Task<VerifyResult> VerifyPaymentAsync(string reference)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[VFD MOCK] Verifying payment {Ref}", reference);
            return new VerifyResult(true, null, "successful", 0, "NGN", null);
        }

        try
        {
            var response = await _httpClient.GetAsync($"/api/v1/payments/{Uri.EscapeDataString(reference)}/verify");
            if (!response.IsSuccessStatusCode)
                return new VerifyResult(false, $"VFD returned {response.StatusCode}", null, 0, "NGN", null);

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<VFDVerifyResponse>(json, JsonOptions);

            if (result is null || !result.Status)
                return new VerifyResult(false, result?.Message ?? "Verification failed", null, 0, "NGN", null);

            return new VerifyResult(
                result.Data?.Status == "successful",
                null,
                result.Data?.Status,
                result.Data?.Amount ?? 0,
                "NGN",
                result.Data?.Email);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "VFD payment verification failed for {Ref}", reference);
            return new VerifyResult(false, ex.Message, null, 0, "NGN", null);
        }
    }

    // ── Transfer/Payout Operations ────────────────────────────────

    public async Task<ResolveAccountResult> ResolveAccountAsync(string accountNumber, string bankCode)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[VFD MOCK] Resolving account {Acc}/{Bank}", accountNumber, bankCode);
            return new ResolveAccountResult(true, null, accountNumber, $"Mock Holder ({bankCode})", bankCode);
        }

        try
        {
            var payload = new { account_number = accountNumber, bank_code = bankCode };
            var response = await _httpClient.PostAsJsonAsync("/api/v1/accounts/resolve", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<VFDResolveAccountResponse>(json, JsonOptions);

            if (result is null || !result.Status)
                return new ResolveAccountResult(false, result?.Message ?? "Account resolution failed", null, null, null);

            return new ResolveAccountResult(true, null, result.Data?.AccountNumber, result.Data?.AccountName, bankCode);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "VFD account resolution failed for {Acc}/{Bank}", accountNumber, bankCode);
            return new ResolveAccountResult(false, ex.Message, null, null, null);
        }
    }

    public async Task<RecipientResult> CreateTransferRecipientAsync(string name, string accountNumber, string bankCode, string currency)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[VFD MOCK] Creating recipient: {Name}/{Acc}/{Bank}", name, accountNumber, bankCode);
            return new RecipientResult(true, null, $"VFD-RCP-MOCK-{Guid.NewGuid():N}");
        }

        try
        {
            var payload = new { name, account_number = accountNumber, bank_code = bankCode, currency = currency ?? "NGN" };
            var response = await _httpClient.PostAsJsonAsync("/api/v1/beneficiaries", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<VFDRecipientResponse>(json, JsonOptions);

            if (result is null || !result.Status)
                return new RecipientResult(false, result?.Message ?? "Recipient creation failed", null);

            return new RecipientResult(true, null, result.Data?.RecipientCode);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "VFD recipient creation failed for {Name}/{Acc}", name, accountNumber);
            return new RecipientResult(false, ex.Message, null);
        }
    }

    public async Task<TransferStatusResult> InitiateTransferAsync(TransferRequest request)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[VFD MOCK] Initiating transfer: {Ref} {AmountKobo} to {Recipient}", request.Reference, request.AmountKobo, request.Recipient);
            return new TransferStatusResult(true, null, $"VFD-TRF-MOCK-{Guid.NewGuid():N}", "successful", (request.AmountKobo / 100m).ToString("F2"), "NGN");
        }

        try
        {
            var payload = new
            {
                amount = request.AmountKobo,
                currency = "NGN",
                beneficiary_id = request.Recipient,
                reference = request.Reference,
                narration = request.Reason ?? "Transfer"
            };

            var response = await _httpClient.PostAsJsonAsync("/api/v1/transfers", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<VFDTransferResponse>(json, JsonOptions);

            if (result is null || !result.Status)
                return new TransferStatusResult(false, result?.Message ?? "Transfer initiation failed", null, null, null, null);

            return new TransferStatusResult(true, null, result.Data?.Reference, result.Data?.Status, ((result.Data?.Amount ?? 0) / 100m).ToString("F2"), "NGN");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "VFD transfer initiation failed for {Ref}", request.Reference);
            return new TransferStatusResult(false, ex.Message, null, null, null, null);
        }
    }

    public async Task<TransferStatusResult> VerifyTransferAsync(string transferReference)
    {
        if (_useMockMode)
            return new TransferStatusResult(true, null, transferReference, "successful", null, "NGN");

        try
        {
            var response = await _httpClient.GetAsync($"/api/v1/transfers/{Uri.EscapeDataString(transferReference)}/status");
            if (!response.IsSuccessStatusCode)
                return new TransferStatusResult(false, $"VFD returned {response.StatusCode}", null, null, null, null);

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<VFDTransferResponse>(json, JsonOptions);

            if (result is null || !result.Status)
                return new TransferStatusResult(false, result?.Message ?? "Transfer verification failed", null, null, null, null);

            return new TransferStatusResult(true, null, result.Data?.Reference, result.Data?.Status, ((result.Data?.Amount ?? 0) / 100m).ToString("F2"), "NGN");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "VFD transfer verification failed for {Ref}", transferReference);
            return new TransferStatusResult(false, ex.Message, null, null, null, null);
        }
    }

    // ── Webhook Handling ──────────────────────────────────────────

    public async Task<WebhookHandleResult> HandleWebhookAsync(string rawBody, string signatureHeader)
    {
        if (_useMockMode)
            return new WebhookHandleResult(true, null, "charge.success", $"VFD-MOCK-{Guid.NewGuid():N}", true);

        try
        {
            var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            var eventType = root.TryGetProperty("event", out var evt) ? evt.GetString() : "unknown";
            var data = root.TryGetProperty("data", out var d) ? d : default;
            var reference = data.TryGetProperty("txRef", out var refProp) ? refProp.GetString() : null;

            return new WebhookHandleResult(true, null, eventType, reference, true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "VFD webhook processing failed");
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
            var response = await _httpClient.GetAsync("/api/v1/health");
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

    // ── VFD API DTOs ──────────────────────────────────────────────

    private record VFDInitResponse(
        [property: JsonPropertyName("status")] bool Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] VFDInitData? Data);

    private record VFDInitData(
        [property: JsonPropertyName("txRef")] string? TxRef,
        [property: JsonPropertyName("transactionId")] string? TransactionId,
        [property: JsonPropertyName("checkoutUrl")] string? CheckoutUrl);

    private record VFDVerifyResponse(
        [property: JsonPropertyName("status")] bool Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] VFDVerifyData? Data);

    private record VFDVerifyData(
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("amount")] decimal? Amount,
        [property: JsonPropertyName("email")] string? Email);

    private record VFDResolveAccountResponse(
        [property: JsonPropertyName("status")] bool Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] VFDAccountData? Data);

    private record VFDAccountData(
        [property: JsonPropertyName("accountNumber")] string? AccountNumber,
        [property: JsonPropertyName("accountName")] string? AccountName);

    private record VFDRecipientResponse(
        [property: JsonPropertyName("status")] bool Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] VFDBeneficiaryData? Data);

    private record VFDBeneficiaryData(
        [property: JsonPropertyName("recipientCode")] string? RecipientCode);

    private record VFDTransferResponse(
        [property: JsonPropertyName("status")] bool Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] VFDTransferData? Data);

    private record VFDTransferData(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("reference")] string? Reference,
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("amount")] decimal Amount);
}
