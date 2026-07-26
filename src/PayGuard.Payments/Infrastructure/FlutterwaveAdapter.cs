using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Payments.Infrastructure;

/// <summary>
/// Flutterwave implementation of <see cref="IPaymentProviderAdapter"/> (§6.2 backup provider).
/// Supports payments, transfers, and virtual accounts via the Flutterwave Rave API v3.
/// 
/// API docs: https://developer.flutterwave.com/reference
/// Requires Flutterwave:SecretKey configuration.
/// 
/// This adapter follows the same patterns as <see cref="PaystackAdapter"/> and can be
/// registered as a backup provider in the <see cref="ProviderRegistry"/> for automatic failover.
/// </summary>
public class FlutterwaveAdapter : IPaymentProviderAdapter
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<FlutterwaveAdapter> _logger;
    private readonly string _secretKey;
    private readonly bool _useMockMode;

    public string ProviderName => "flutterwave";
    public ProviderCapabilities Capabilities => ProviderCapabilities.Payments | ProviderCapabilities.Transfers | ProviderCapabilities.VirtualAccounts;

    public FlutterwaveAdapter(
        HttpClient httpClient,
        ILogger<FlutterwaveAdapter> logger,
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
            _logger.LogInformation("[FLUTTERWAVE MOCK] Initializing payment {Ref}: {Amount} {Email}", request.Reference, request.Amount, request.Email);
            return new InitializeResult(true, null, "https://mock-flutterwave-checkout.com/" + request.Reference, request.Reference, $"FLW-MOCK-{Guid.NewGuid():N}");
        }

        try
        {
            var payload = new
            {
                tx_ref = request.Reference,
                amount = request.Amount,
                currency = "NGN",
                redirect_url = request.CallbackUrl,
                customer = new { email = request.Email }
            };

            var response = await _httpClient.PostAsJsonAsync("/v3/payments", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<FlutterwaveInitializeResponse>(json, JsonOptions);

            if (result?.Status != "success" || result.Data is null)
                return new InitializeResult(false, result?.Message ?? "Flutterwave initialization failed", null, null, null);

            return new InitializeResult(true, null, result.Data.Link, result.Data.TxRef, result.Data.Id?.ToString());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Flutterwave payment initialization failed for {Ref}", request.Reference);
            return new InitializeResult(false, $"Flutterwave: {ex.Message}", null, null, null);
        }
    }

    public async Task<VerifyResult> VerifyPaymentAsync(string reference)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[FLUTTERWAVE MOCK] Verifying payment {Ref}", reference);
            return new VerifyResult(true, null, "successful", 0, "NGN", null);
        }

        try
        {
            var response = await _httpClient.GetAsync($"/v3/transactions/{Uri.EscapeDataString(reference)}/verify");
            if (!response.IsSuccessStatusCode)
                return new VerifyResult(false, $"Flutterwave returned {response.StatusCode}", null, 0, "NGN", null);

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<FlutterwaveVerifyResponse>(json, JsonOptions);

            if (result?.Status != "success" || result.Data is null)
                return new VerifyResult(false, result?.Message ?? "Verification failed", null, 0, "NGN", null);

            return new VerifyResult(
                result.Data.Status == "successful",
                null,
                result.Data.Status,
                result.Data.Amount,
                result.Data.Currency ?? "NGN",
                result.Data.Customer?.Email);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Flutterwave payment verification failed for {Ref}", reference);
            return new VerifyResult(false, ex.Message, null, 0, "NGN", null);
        }
    }

    // ── Transfer/Payout Operations ────────────────────────────────

    public async Task<ResolveAccountResult> ResolveAccountAsync(string accountNumber, string bankCode)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[FLUTTERWAVE MOCK] Resolving account {Acc}/{Bank}", accountNumber, bankCode);
            return new ResolveAccountResult(true, null, accountNumber, $"Mock Holder ({bankCode})", bankCode);
        }

        try
        {
            var payload = new { account_number = accountNumber, account_bank = bankCode };
            var response = await _httpClient.PostAsJsonAsync("/v3/accounts/resolve", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<FlutterwaveResolveAccountResponse>(json, JsonOptions);

            if (result?.Status != "success" || result.Data is null)
                return new ResolveAccountResult(false, result?.Message ?? "Account resolution failed", null, null, null);

            return new ResolveAccountResult(true, null, result.Data.AccountNumber, result.Data.AccountName, bankCode);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Flutterwave account resolution failed for {Acc}/{Bank}", accountNumber, bankCode);
            return new ResolveAccountResult(false, ex.Message, null, null, null);
        }
    }

    public async Task<RecipientResult> CreateTransferRecipientAsync(string name, string accountNumber, string bankCode, string currency)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[FLUTTERWAVE MOCK] Creating recipient: {Name}/{Acc}/{Bank}", name, accountNumber, bankCode);
            return new RecipientResult(true, null, $"FLW-RCP-MOCK-{Guid.NewGuid():N}");
        }

        try
        {
            var payload = new
            {
                type = "mobile_money_gh" == currency ? "mobile_money" : "bank",
                name,
                account_number = accountNumber,
                bank_code = bankCode,
                currency = currency ?? "NGN"
            };

            var response = await _httpClient.PostAsJsonAsync("/v3/beneficiaries", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<FlutterwaveRecipientResponse>(json, JsonOptions);

            if (result?.Status != "success" || result.Data is null)
                return new RecipientResult(false, result?.Message ?? "Recipient creation failed", null);

            return new RecipientResult(true, null, result.Data.BeneficiaryCode ?? result.Data.Id?.ToString());
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Flutterwave recipient creation failed for {Name}/{Acc}", name, accountNumber);
            return new RecipientResult(false, ex.Message, null);
        }
    }

    public async Task<TransferStatusResult> InitiateTransferAsync(TransferRequest request)
    {
        if (_useMockMode)
        {
            _logger.LogInformation("[FLUTTERWAVE MOCK] Initiating transfer: {Ref} {AmountKobo} to {Recipient}", request.Reference, request.AmountKobo, request.Recipient);
            return new TransferStatusResult(true, null, $"FLW-TRF-MOCK-{Guid.NewGuid():N}", "successful", (request.AmountKobo / 100m).ToString("F2"), "NGN");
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

            var response = await _httpClient.PostAsJsonAsync("/v3/transfers", payload);
            response.EnsureSuccessStatusCode();

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<FlutterwaveTransferResponse>(json, JsonOptions);

            if (result?.Status != "success" || result.Data is null)
                return new TransferStatusResult(false, result?.Message ?? "Transfer initiation failed", null, null, null, null);

            return new TransferStatusResult(true, null, result.Data.Id?.ToString(), result.Data.Status, (result.Data.Amount / 100m).ToString("F2"), "NGN");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Flutterwave transfer initiation failed for {Ref}", request.Reference);
            return new TransferStatusResult(false, ex.Message, null, null, null, null);
        }
    }

    public async Task<TransferStatusResult> VerifyTransferAsync(string transferReference)
    {
        if (_useMockMode)
        {
            return new TransferStatusResult(true, null, transferReference, "successful", null, "NGN");
        }

        try
        {
            var response = await _httpClient.GetAsync($"/v3/transfers/{Uri.EscapeDataString(transferReference)}");
            if (!response.IsSuccessStatusCode)
                return new TransferStatusResult(false, $"Flutterwave returned {response.StatusCode}", null, null, null, null);

            var json = await response.Content.ReadAsStringAsync();
            var result = JsonSerializer.Deserialize<FlutterwaveTransferResponse>(json, JsonOptions);

            if (result?.Status != "success" || result.Data is null)
                return new TransferStatusResult(false, result?.Message ?? "Transfer verification failed", null, null, null, null);

            return new TransferStatusResult(true, null, result.Data.Id?.ToString(), result.Data.Status, (result.Data.Amount / 100m).ToString("F2"), "NGN");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Flutterwave transfer verification failed for {Ref}", transferReference);
            return new TransferStatusResult(false, ex.Message, null, null, null, null);
        }
    }

    // ── Webhook Handling ──────────────────────────────────────────

    public async Task<WebhookHandleResult> HandleWebhookAsync(string rawBody, string signatureHeader)
    {
        // Flutterwave uses a hash-based signature: SHA256 HMAC of raw body
        if (_useMockMode)
        {
            return new WebhookHandleResult(true, null, "mock.charge.success", $"FLW-MOCK-{Guid.NewGuid():N}", true);
        }

        try
        {
            var doc = JsonDocument.Parse(rawBody);
            var root = doc.RootElement;
            var eventType = root.TryGetProperty("event", out var evt) ? evt.GetString() : "unknown";
            var data = root.TryGetProperty("data", out var d) ? d : default;
            var reference = data.TryGetProperty("tx_ref", out var refProp) ? refProp.GetString()
                : data.TryGetProperty("reference", out var refProp2) ? refProp2.GetString()
                : null;

            return new WebhookHandleResult(true, null, eventType, reference, true);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Flutterwave webhook processing failed");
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
            // Ping Flutterwave's API health endpoint
            var response = await _httpClient.GetAsync("/v3/ping");
            return new ProviderHealthStatus(
                ProviderName,
                response.IsSuccessStatusCode,
                0,
                response.IsSuccessStatusCode ? 0 : 1.0,
                DateTime.UtcNow);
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

    // ── Flutterwave API DTOs ──────────────────────────────────────

    private record FlutterwaveInitializeResponse(
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] FlutterwaveInitData? Data);

    private record FlutterwaveInitData(
        [property: JsonPropertyName("id")] int? Id,
        [property: JsonPropertyName("tx_ref")] string? TxRef,
        [property: JsonPropertyName("link")] string? Link);

    private record FlutterwaveVerifyResponse(
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] FlutterwaveVerifyData? Data);

    private record FlutterwaveVerifyData(
        [property: JsonPropertyName("id")] int? Id,
        [property: JsonPropertyName("tx_ref")] string? TxRef,
        [property: JsonPropertyName("amount")] decimal Amount,
        [property: JsonPropertyName("currency")] string? Currency,
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("customer")] FlutterwaveCustomer? Customer);

    private record FlutterwaveCustomer(
        [property: JsonPropertyName("email")] string? Email);

    private record FlutterwaveResolveAccountResponse(
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] FlutterwaveAccountData? Data);

    private record FlutterwaveAccountData(
        [property: JsonPropertyName("account_number")] string? AccountNumber,
        [property: JsonPropertyName("account_name")] string? AccountName);

    private record FlutterwaveRecipientResponse(
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] FlutterwaveBeneficiaryData? Data);

    private record FlutterwaveBeneficiaryData(
        [property: JsonPropertyName("id")] int? Id,
        [property: JsonPropertyName("beneficiary_code")] string? BeneficiaryCode);

    private record FlutterwaveTransferResponse(
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("message")] string? Message,
        [property: JsonPropertyName("data")] FlutterwaveTransferData? Data);

    private record FlutterwaveTransferData(
        [property: JsonPropertyName("id")] int? Id,
        [property: JsonPropertyName("amount")] decimal Amount,
        [property: JsonPropertyName("currency")] string? Currency,
        [property: JsonPropertyName("status")] string? Status,
        [property: JsonPropertyName("reference")] string? Reference);
}
