using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Payments.Infrastructure;

/// <summary>
/// Mono implementation of <see cref="IPaymentProviderAdapter"/> — backup provider for financial
/// data and payments via Mono's API (mono.co). Used as a secondary/fallback payment provider
/// alongside Paystack and Flutterwave.
/// 
/// API docs: https://docs.mono.co/reference
/// Requires Mono:SecretKey configuration.
/// </summary>
public class MonoAdapter : IPaymentProviderAdapter
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<MonoAdapter> _logger;
    private readonly string _secretKey;
    private readonly bool _useMockMode;

    public string ProviderName => "mono";
    public ProviderCapabilities Capabilities => ProviderCapabilities.Payments | ProviderCapabilities.Transfers;

    public MonoAdapter(
        HttpClient httpClient,
        ILogger<MonoAdapter> logger,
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
            _logger.LogInformation("[MONO MOCK] Initializing payment {Ref}: {Amount} {Email}", request.Reference, request.Amount, request.Email);
            return new InitializeResult(true, null, "https://mock-mono-checkout.com/" + request.Reference, request.Reference, $"MONO-MOCK-{Guid.NewGuid():N}");
        }

        try
        {
            var payload = new
            {
                amount = new { value = (long)(request.Amount * 100), currency = "NGN" },
                reference = request.Reference,
                redirect_url = request.CallbackUrl,
                customer = new { email = request.Email }
            };

            var response = await _httpClient.PostAsJsonAsync("/v1/payments/initiate", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<MonoInitResponse>(json, JsonOptions);

            if (result?.Status != "successful" || result.Data is null)
                return new InitializeResult(false, result?.Message ?? "Mono initialization failed", null, null, null);

            return new InitializeResult(true, null, result.Data.CheckoutUrl, result.Data.Id, result.Data.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Mono payment initialization failed for {Ref}", request.Reference);
            return new InitializeResult(false, $"Mono: {ex.Message}", null, null, null);
        }
    }

    public async Task<VerifyResult> VerifyPaymentAsync(string reference)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[MONO MOCK] Verifying payment {Ref}", reference);
            return new VerifyResult(true, null, "successful", 0, "NGN", null);
        }

        try
        {
            var response = await _httpClient.GetAsync($"/v1/payments/{Uri.EscapeDataString(reference)}/verify");
            if (!response.IsSuccessStatusCode)
                return new VerifyResult(false, $"Mono returned {response.StatusCode}", null, 0, "NGN", null);

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<MonoVerifyResponse>(json, JsonOptions);

            if (result?.Status != "successful" || result.Data is null)
                return new VerifyResult(false, result?.Message ?? "Verification failed", null, 0, "NGN", null);

            return new VerifyResult(
                result.Data.Amount is not null,
                null,
                result.Data.Status,
                result.Data.Amount?.Value ?? 0,
                result.Data.Amount?.Currency ?? "NGN",
                null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Mono payment verification failed for {Ref}", reference);
            return new VerifyResult(false, ex.Message, null, 0, "NGN", null);
        }
    }

    // ── Transfer/Payout Operations ────────────────────────────────

    public async Task<ResolveAccountResult> ResolveAccountAsync(string accountNumber, string bankCode)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[MONO MOCK] Resolving account {Acc}/{Bank}", accountNumber, bankCode);
            return new ResolveAccountResult(true, null, accountNumber, $"Mock Holder ({bankCode})", bankCode);
        }

        try
        {
            var payload = new { account_number = accountNumber, bank_code = bankCode };
            var response = await _httpClient.PostAsJsonAsync("/v1/accounts/resolve", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<MonoResolveAccountResponse>(json, JsonOptions);

            if (result?.Status != "successful" || result.Data is null)
                return new ResolveAccountResult(false, result?.Message ?? "Account resolution failed", null, null, null);

            return new ResolveAccountResult(true, null, result.Data.AccountNumber, result.Data.AccountName, bankCode);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Mono account resolution failed for {Acc}/{Bank}", accountNumber, bankCode);
            return new ResolveAccountResult(false, ex.Message, null, null, null);
        }
    }

    public async Task<RecipientResult> CreateTransferRecipientAsync(string name, string accountNumber, string bankCode, string currency)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[MONO MOCK] Creating recipient: {Name}/{Acc}/{Bank}", name, accountNumber, bankCode);
            return new RecipientResult(true, null, $"MONO-RCP-MOCK-{Guid.NewGuid():N}");
        }

        try
        {
            var payload = new
            {
                type = "bank",
                name,
                account_number = accountNumber,
                bank_code = bankCode,
                currency = currency ?? "NGN"
            };

            var response = await _httpClient.PostAsJsonAsync("/v1/beneficiaries", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<MonoRecipientResponse>(json, JsonOptions);

            if (result?.Status != "successful" || result.Data is null)
                return new RecipientResult(false, result?.Message ?? "Recipient creation failed", null);

            return new RecipientResult(true, null, result.Data.BeneficiaryCode ?? result.Data.Id);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Mono recipient creation failed for {Name}/{Acc}", name, accountNumber);
            return new RecipientResult(false, ex.Message, null);
        }
    }

    public async Task<TransferStatusResult> InitiateTransferAsync(TransferRequest request)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[MONO MOCK] Initiating transfer: {Ref} {AmountKobo} to {Recipient}", request.Reference, request.AmountKobo, request.Recipient);
            return new TransferStatusResult(true, null, $"MONO-TRF-MOCK-{Guid.NewGuid():N}", "successful", (request.AmountKobo / 100m).ToString("F2"), "NGN");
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
            var result = JsonSerializer.Deserialize<MonoTransferResponse>(json, JsonOptions);

            if (result?.Status != "successful" || result.Data is null)
                return new TransferStatusResult(false, result?.Message ?? "Transfer initiation failed", null, null, null, null);

            return new TransferStatusResult(true, null, result.Data.Reference, result.Data.Status, result.Data.Amount?.ToString("F2") ?? null, "NGN");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Mono transfer initiation failed for {Ref}", request.Reference);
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
                return new TransferStatusResult(false, $"Mono returned {response.StatusCode}", null, null, null, null);

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<MonoTransferResponse>(json, JsonOptions);

            if (result?.Status != "successful" || result.Data is null)
                return new TransferStatusResult(false, result?.Message ?? "Transfer verification failed", null, null, null, null);

            return new TransferStatusResult(true, null, result.Data.Reference, result.Data.Status, result.Data.Amount?.ToString("F2") ?? null, "NGN");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Mono transfer verification failed for {Ref}", transferReference);
            return new TransferStatusResult(false, ex.Message, null, null, null, null);
        }
    }

    // ── Webhook Handling ──────────────────────────────────────────

    public async Task<WebhookHandleResult> HandleWebhookAsync(string rawBody, string signatureHeader)
    {
        if (_useMockMode)
            return new WebhookHandleResult(true, null, "charge.success", $"MONO-MOCK-{Guid.NewGuid():N}", true);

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
            _logger.LogError(ex, "Mono webhook processing failed");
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

    // ── Mono API DTOs ────────────────────────────────────────────

    private record MonoInitResponse(
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] MonoInitData? Data);

    private record MonoInitData(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("checkout_url")] string? CheckoutUrl);

    private record MonoVerifyResponse(
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] MonoVerifyData? Data);

    private record MonoVerifyData(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("amount")] MonoAmount? Amount);

    private record MonoAmount(
        [property: JsonPropertyName("value")] decimal Value,
        [property: JsonPropertyName("currency")] string? Currency);

    private record MonoResolveAccountResponse(
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] MonoAccountData? Data);

    private record MonoAccountData(
        [property: JsonPropertyName("account_number")] string? AccountNumber,
        [property: JsonPropertyName("account_name")] string? AccountName);

    private record MonoRecipientResponse(
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] MonoBeneficiaryData? Data);

    private record MonoBeneficiaryData(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("beneficiary_code")] string? BeneficiaryCode);

    private record MonoTransferResponse(
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] MonoTransferData? Data);

    private record MonoTransferData(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("reference")] string? Reference,
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("amount")] decimal? Amount);
}
