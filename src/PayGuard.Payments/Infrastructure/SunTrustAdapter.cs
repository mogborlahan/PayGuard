using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Payments.Infrastructure;

/// <summary>
/// SunTrust Bank Nigeria implementation of <see cref="IPaymentProviderAdapter"/> — backup payment
/// provider via SunTrust's corporate banking API. Provides payments and transfers.
/// 
/// Requires SunTrust:SecretKey and SunTrust:ClientId configuration.
/// </summary>
public class SunTrustAdapter : IPaymentProviderAdapter
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<SunTrustAdapter> _logger;
    private readonly string _clientId;
    private readonly string _secretKey;
    private readonly bool _useMockMode;

    public string ProviderName => "suntrust";
    public ProviderCapabilities Capabilities => ProviderCapabilities.Payments | ProviderCapabilities.Transfers;

    public SunTrustAdapter(
        HttpClient httpClient,
        ILogger<SunTrustAdapter> logger,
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
            _logger.LogInformation("[SUNTRUST MOCK] Initializing payment {Ref}: {Amount} {Email}", request.Reference, request.Amount, request.Email);
            return new InitializeResult(true, null, "https://mock-suntrust-checkout.com/" + request.Reference, request.Reference, $"SUNTRUST-MOCK-{Guid.NewGuid():N}");
        }

        try
        {
            var payload = new
            {
                amount = (long)(request.Amount * 100),
                currency = "NGN",
                transactionRef = request.Reference,
                customerEmail = request.Email,
                callbackUrl = request.CallbackUrl
            };

            var response = await _httpClient.PostAsJsonAsync("/api/v1/payments/initialize", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<SunTrustInitResponse>(json, JsonOptions);

            if (result is null || !result.Success)
                return new InitializeResult(false, result?.Message ?? "SunTrust initialization failed", null, null, null);

            return new InitializeResult(true, null, result.Data?.CheckoutUrl, result.Data?.TransactionRef, result.Data?.TransactionId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SunTrust payment initialization failed for {Ref}", request.Reference);
            return new InitializeResult(false, $"SunTrust: {ex.Message}", null, null, null);
        }
    }

    public async Task<VerifyResult> VerifyPaymentAsync(string reference)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[SUNTRUST MOCK] Verifying payment {Ref}", reference);
            return new VerifyResult(true, null, "successful", 0, "NGN", null);
        }

        try
        {
            var response = await _httpClient.GetAsync($"/api/v1/payments/{Uri.EscapeDataString(reference)}/verify");
            if (!response.IsSuccessStatusCode)
                return new VerifyResult(false, $"SunTrust returned {response.StatusCode}", null, 0, "NGN", null);

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<SunTrustVerifyResponse>(json, JsonOptions);

            if (result is null || !result.Success)
                return new VerifyResult(false, result?.Message ?? "Verification failed", null, 0, "NGN", null);

            return new VerifyResult(
                result.Data?.Status == "successful",
                null,
                result.Data?.Status,
                result.Data?.Amount ?? 0,
                "NGN",
                result.Data?.CustomerEmail);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SunTrust payment verification failed for {Ref}", reference);
            return new VerifyResult(false, ex.Message, null, 0, "NGN", null);
        }
    }

    // ── Transfer/Payout Operations ────────────────────────────────

    public async Task<ResolveAccountResult> ResolveAccountAsync(string accountNumber, string bankCode)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[SUNTRUST MOCK] Resolving account {Acc}/{Bank}", accountNumber, bankCode);
            return new ResolveAccountResult(true, null, accountNumber, $"Mock Holder ({bankCode})", bankCode);
        }

        try
        {
            var payload = new { accountNumber, bankCode };
            var response = await _httpClient.PostAsJsonAsync("/api/v1/accounts/resolve", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<SunTrustResolveAccountResponse>(json, JsonOptions);

            if (result is null || !result.Success)
                return new ResolveAccountResult(false, result?.Message ?? "Account resolution failed", null, null, null);

            return new ResolveAccountResult(true, null, result.Data?.AccountNumber, result.Data?.AccountName, bankCode);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SunTrust account resolution failed for {Acc}/{Bank}", accountNumber, bankCode);
            return new ResolveAccountResult(false, ex.Message, null, null, null);
        }
    }

    public async Task<RecipientResult> CreateTransferRecipientAsync(string name, string accountNumber, string bankCode, string currency)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[SUNTRUST MOCK] Creating recipient: {Name}/{Acc}/{Bank}", name, accountNumber, bankCode);
            return new RecipientResult(true, null, $"SUNTRUST-RCP-MOCK-{Guid.NewGuid():N}");
        }

        try
        {
            var payload = new { name, accountNumber, bankCode, currency = currency ?? "NGN" };
            var response = await _httpClient.PostAsJsonAsync("/api/v1/beneficiaries", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<SunTrustRecipientResponse>(json, JsonOptions);

            if (result is null || !result.Success)
                return new RecipientResult(false, result?.Message ?? "Recipient creation failed", null);

            return new RecipientResult(true, null, result.Data?.RecipientCode);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SunTrust recipient creation failed for {Name}/{Acc}", name, accountNumber);
            return new RecipientResult(false, ex.Message, null);
        }
    }

    public async Task<TransferStatusResult> InitiateTransferAsync(TransferRequest request)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[SUNTRUST MOCK] Initiating transfer: {Ref} {AmountKobo} to {Recipient}", request.Reference, request.AmountKobo, request.Recipient);
            return new TransferStatusResult(true, null, $"SUNTRUST-TRF-MOCK-{Guid.NewGuid():N}", "successful", (request.AmountKobo / 100m).ToString("F2"), "NGN");
        }

        try
        {
            var payload = new
            {
                amount = request.AmountKobo,
                currency = "NGN",
                beneficiaryId = request.Recipient,
                transactionRef = request.Reference,
                reason = request.Reason ?? "Transfer"
            };

            var response = await _httpClient.PostAsJsonAsync("/api/v1/transfers", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<SunTrustTransferResponse>(json, JsonOptions);

            if (result is null || !result.Success)
                return new TransferStatusResult(false, result?.Message ?? "Transfer initiation failed", null, null, null, null);

            return new TransferStatusResult(true, null, result.Data?.TransactionRef, result.Data?.Status, ((result.Data?.Amount ?? 0) / 100m).ToString("F2"), "NGN");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SunTrust transfer initiation failed for {Ref}", request.Reference);
            return new TransferStatusResult(false, ex.Message, null, null, null, null);
        }
    }

    public async Task<TransferStatusResult> VerifyTransferAsync(string transferReference)
    {
        if (_useMockMode)
            return new TransferStatusResult(true, null, transferReference, "successful", null, "NGN");

        try
        {
            var response = await _httpClient.GetAsync($"/api/v1/transfers/{Uri.EscapeDataString(transferReference)}");
            if (!response.IsSuccessStatusCode)
                return new TransferStatusResult(false, $"SunTrust returned {response.StatusCode}", null, null, null, null);

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<SunTrustTransferResponse>(json, JsonOptions);

            if (result is null || !result.Success)
                return new TransferStatusResult(false, result?.Message ?? "Transfer verification failed", null, null, null, null);

            return new TransferStatusResult(true, null, result.Data?.TransactionRef, result.Data?.Status, ((result.Data?.Amount ?? 0) / 100m).ToString("F2"), "NGN");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SunTrust transfer verification failed for {Ref}", transferReference);
            return new TransferStatusResult(false, ex.Message, null, null, null, null);
        }
    }

    // ── Webhook Handling ──────────────────────────────────────────

    public async Task<WebhookHandleResult> HandleWebhookAsync(string rawBody, string signatureHeader)
    {
        if (_useMockMode)
            return new WebhookHandleResult(true, null, "charge.success", $"SUNTRUST-MOCK-{Guid.NewGuid():N}", true);

        try
        {
            var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            var eventType = root.TryGetProperty("event", out var evt) ? evt.GetString() : "unknown";
            var reference = root.TryGetProperty("transactionRef", out var refProp) ? refProp.GetString() : null;

            return new WebhookHandleResult(true, null, eventType, reference, true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "SunTrust webhook processing failed");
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
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    // ── SunTrust API DTOs ────────────────────────────────────────

    private record SunTrustInitResponse(
        [property: JsonPropertyName("success")] bool Success,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] SunTrustInitData? Data);

    private record SunTrustInitData(
        [property: JsonPropertyName("transactionId")] string? TransactionId,
        [property: JsonPropertyName("transactionRef")] string? TransactionRef,
        [property: JsonPropertyName("checkoutUrl")] string? CheckoutUrl);

    private record SunTrustVerifyResponse(
        [property: JsonPropertyName("success")] bool Success,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] SunTrustVerifyData? Data);

    private record SunTrustVerifyData(
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("amount")] decimal? Amount,
        [property: JsonPropertyName("customerEmail")] string? CustomerEmail);

    private record SunTrustResolveAccountResponse(
        [property: JsonPropertyName("success")] bool Success,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] SunTrustAccountData? Data);

    private record SunTrustAccountData(
        [property: JsonPropertyName("accountNumber")] string? AccountNumber,
        [property: JsonPropertyName("accountName")] string? AccountName);

    private record SunTrustRecipientResponse(
        [property: JsonPropertyName("success")] bool Success,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] SunTrustBeneficiaryData? Data);

    private record SunTrustBeneficiaryData(
        [property: JsonPropertyName("recipientCode")] string? RecipientCode);

    private record SunTrustTransferResponse(
        [property: JsonPropertyName("success")] bool Success,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] SunTrustTransferData? Data);

    private record SunTrustTransferData(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("transactionRef")] string? TransactionRef,
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("amount")] decimal Amount);
}
