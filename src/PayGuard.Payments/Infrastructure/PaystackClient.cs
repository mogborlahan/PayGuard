using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using PayGuard.Payments.Application;

namespace PayGuard.Payments.Infrastructure;

public record PaystackInitializeRequest(decimal Amount, string Email, string Reference, string? CallbackUrl);
public record PaystackInitializeResponse(bool Status, string Message, PaystackInitializeData? Data);
public record PaystackInitializeData(string AuthorizationUrl, string AccessCode, string Reference);
public record PaystackVerifyResponse(bool Status, string Message, PaystackVerifyData? Data);
public record PaystackVerifyData(string Reference, string Status, decimal Amount, string Currency, PaystackCustomer? Customer);
public record PaystackCustomer(string Email);

// ── Dedicated Virtual Account DTOs ──────────────────────────────────────
public record PaystackAssignDvaRequest(
    string Email,
    string FirstName,
    string LastName,
    string? Phone,
    string? PreferredBank,
    string Country);

public record PaystackAssignDvaResponse(bool Status, string Message, PaystackAssignDvaData? Data);
public record PaystackAssignDvaData(
    int Id,
    string AccountName,
    string AccountNumber,
    PaystackAssignedBank? Bank,
    PaystackAssignedCustomer? Customer);
public record PaystackAssignedBank(int Id, string Name, string Slug);
public record PaystackAssignedCustomer(int Id, string CustomerCode, string Email);

public record PaystackDeactivateDvaResponse(bool Status, string Message);

// ── Transfer API DTOs ────────────────────────────────────────────────
public record PaystackResolveAccountRequest(string AccountNumber, string BankCode);
public record PaystackResolveAccountResponse(bool Status, string Message, PaystackResolvedAccountData? Data);
public record PaystackResolvedAccountData(string AccountNumber, string AccountName, string BankId);

public record PaystackRecipientRequest(
    string Type,
    string Name,
    string AccountNumber,
    string BankCode,
    string Currency,
    string? Description = null);

public record PaystackRecipientResponse(bool Status, string Message, PaystackRecipientData? Data);
public record PaystackRecipientData(
    string RecipientCode,
    bool Active,
    string Name,
    string Currency,
    string? Description,
    string Type,
    PaystackRecipientDetails? Details);
public record PaystackRecipientDetails(
    string AccountNumber,
    string AccountName,
    string BankCode,
    string BankName);

public record PaystackTransferRequest(
    string Source,
    decimal Amount,
    string Recipient,
    string Reference,
    string? Reason = null);

public record PaystackTransferResponse(bool Status, string Message, PaystackTransferData? Data);
public record PaystackTransferData(
    int Id,
    string Reference,
    string RecipientCode,
    string Amount,
    string Currency,
    string Status,
    string? Reason,
    DateTime CreatedAt);

public class PaystackClient : IPaystackClient
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<PaystackClient> _logger;
    private readonly bool _useMockMode;

    public PaystackClient(HttpClient httpClient, ILogger<PaystackClient> logger)
    {
        _httpClient = httpClient;
        _logger = logger;

        // Enable mock mode based on configuration — determined by whether a real secret key exists.
        // The DependencyInjection for Payments sets up the HttpClient with the real secret key.
        // Mock mode kicks in when the base address is not set (e.g., no Paystack:SecretKey).
        _useMockMode = httpClient.BaseAddress is null;

        if (_useMockMode)
        {
            _logger.LogInformation("PaystackClient running in MOCK mode — test transactions will auto-approve");
        }
    }

    // ── Mock helpers ──────────────────────────────────────────────

    private bool IsMockPaymentReference(string reference) =>
        _useMockMode || reference.StartsWith("MOCK-", StringComparison.OrdinalIgnoreCase) ||
        reference.StartsWith("TEST-", StringComparison.OrdinalIgnoreCase) ||
        reference.StartsWith("PG-", StringComparison.OrdinalIgnoreCase);

    private PaystackInitializeResponse GetMockInitializeResponse(PaystackInitializeRequest request)
    {
        _logger.LogInformation("[MOCK] Paystack initialize: Ref={Ref}, Amount={Amount}, Email={Email}",
            request.Reference, request.Amount, request.Email);
        return new PaystackInitializeResponse(
            Status: true,
            Message: "Mock initialization successful",
            Data: new PaystackInitializeData(
                AuthorizationUrl: $"https://mock-paystack.com/pay/{request.Reference}",
                AccessCode: $"MOCK-{request.Reference}",
                Reference: request.Reference));
    }

    private PaystackVerifyResponse GetMockVerifyResponse(string reference)
    {
        _logger.LogInformation("[MOCK] Paystack verify: Ref={Ref} -> auto-approved", reference);
        return new PaystackVerifyResponse(
            Status: true,
            Message: "Verification successful",
            Data: new PaystackVerifyData(
                Reference: reference,
                Status: "success",
                Amount: 0,
                Currency: "NGN",
                Customer: new PaystackCustomer("mock@test.com")));
    }

    private PaystackResolveAccountResponse GetMockResolveAccountResponse(string accountNumber, string bankCode)
    {
        _logger.LogInformation("[MOCK] Paystack resolve account: {Acc}/{Bank} -> auto-resolved", accountNumber, bankCode);
        return new PaystackResolveAccountResponse(
            Status: true,
            Message: "Account resolved successfully",
            Data: new PaystackResolvedAccountData(
                AccountNumber: accountNumber,
                AccountName: "MOCK ACCOUNT HOLDER",
                BankId: bankCode));
    }

    private PaystackRecipientResponse GetMockRecipientResponse(PaystackRecipientRequest request)
    {
        return new PaystackRecipientResponse(
            Status: true,
            Message: "Recipient created successfully",
            Data: new PaystackRecipientData(
                RecipientCode: $"MOCK-RCP-{Guid.NewGuid():N}"[..20],
                Active: true,
                Name: request.Name,
                Currency: request.Currency,
                Description: request.Description,
                Type: request.Type,
                Details: new PaystackRecipientDetails(
                    AccountNumber: request.AccountNumber,
                    AccountName: request.Name,
                    BankCode: request.BankCode,
                    BankName: "Mock Bank")));
    }

    private PaystackTransferResponse GetMockTransferResponse(PaystackTransferRequest request)
    {
        return new PaystackTransferResponse(
            Status: true,
            Message: "Transfer queued successfully",
            Data: new PaystackTransferData(
                Id: RandomNumberGenerator.GetInt32(100000, 999999),
                Reference: request.Reference,
                RecipientCode: request.Recipient,
                Amount: request.Amount.ToString("F0"),
                Currency: "NGN",
                Status: "success",
                Reason: request.Reason,
                CreatedAt: DateTime.UtcNow));
    }

    // ── Payment Operations ────────────────────────────────────────

    public async Task<PaystackInitializeResponse?> InitializeAsync(PaystackInitializeRequest request)
    {
        // Mock mode: auto-approve any reference
        if (IsMockPaymentReference(request.Reference))
            return await Task.FromResult(GetMockInitializeResponse(request));

        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                amount = (long)(request.Amount * 100),
                email = request.Email,
                reference = request.Reference,
                callback_url = request.CallbackUrl
            });

            var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var response = await _httpClient.PostAsync("/transaction/initialize", content);
            var json = await response.Content.ReadAsStringAsync();

            return JsonSerializer.Deserialize<PaystackInitializeResponse>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Paystack initialize failed for reference {Reference}", request.Reference);
            return null;
        }
    }

    public async Task<PaystackVerifyResponse?> VerifyAsync(string reference)
    {
        // Mock mode: auto-approve
        if (IsMockPaymentReference(reference))
            return await Task.FromResult(GetMockVerifyResponse(reference));

        try
        {
            var response = await _httpClient.GetAsync($"/transaction/verify/{reference}");
            var json = await response.Content.ReadAsStringAsync();

            return JsonSerializer.Deserialize<PaystackVerifyResponse>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Paystack verify failed for reference {Reference}", reference);
            return null;
        }
    }

    public async Task<PaystackAssignDvaResponse?> AssignDedicatedAccountAsync(PaystackAssignDvaRequest request)
    {
        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                email = request.Email,
                first_name = request.FirstName,
                last_name = request.LastName,
                phone = request.Phone ?? string.Empty,
                preferred_bank = request.PreferredBank,
                country = request.Country
            });

            var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var response = await _httpClient.PostAsync("/dedicated_account/assign", content);
            var json = await response.Content.ReadAsStringAsync();

            var result = JsonSerializer.Deserialize<PaystackAssignDvaResponse>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (result is null || !result.Status)
            {
                _logger.LogWarning(
                    "Paystack DVA assign failed for {Email}: {Message}",
                    request.Email, result?.Message ?? "Null response");
            }
            else
            {
                _logger.LogInformation(
                    "Paystack DVA assigned for {Email}: {Bank} - {AccountNumber}",
                    request.Email, result.Data?.Bank?.Name, result.Data?.AccountNumber);
            }

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Paystack DVA assign failed for {Email}", request.Email);
            return null;
        }
    }

    public async Task<PaystackDeactivateDvaResponse?> DeactivateDedicatedAccountAsync(int dedicatedAccountId)
    {
        try
        {
            var response = await _httpClient.DeleteAsync($"/dedicated_account/{dedicatedAccountId}");
            var json = await response.Content.ReadAsStringAsync();

            var result = JsonSerializer.Deserialize<PaystackDeactivateDvaResponse>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (result is null || !result.Status)
            {
                _logger.LogWarning(
                    "Paystack DVA deactivation failed for ID {Id}: {Message}",
                    dedicatedAccountId, result?.Message ?? "Null response");
            }
            else
            {
                _logger.LogInformation(
                    "Paystack DVA deactivated for ID {Id}", dedicatedAccountId);
            }

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Paystack DVA deactivation failed for ID {Id}", dedicatedAccountId);
            return null;
        }
    }

    // ── Transfer API (Payout Settlement) ──────────────────────────────

    public async Task<PaystackResolveAccountResponse?> ResolveAccountAsync(string accountNumber, string bankCode)
    {
        // Mock mode: auto-resolve
        if (_useMockMode)
            return await Task.FromResult(GetMockResolveAccountResponse(accountNumber, bankCode));

        try
        {
            var response = await _httpClient.GetAsync($"/bank/resolve?account_number={accountNumber}&bank_code={bankCode}");
            var json = await response.Content.ReadAsStringAsync();

            return JsonSerializer.Deserialize<PaystackResolveAccountResponse>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Paystack resolve account failed for {AccountNumber} at bank {BankCode}", accountNumber, bankCode);
            return null;
        }
    }

    public async Task<PaystackRecipientResponse?> CreateTransferRecipientAsync(PaystackRecipientRequest request)
    {
        // Mock mode: auto-create
        if (_useMockMode)
            return await Task.FromResult(GetMockRecipientResponse(request));

        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                type = request.Type,
                name = request.Name,
                account_number = request.AccountNumber,
                bank_code = request.BankCode,
                currency = request.Currency,
                description = request.Description
            });

            var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var response = await _httpClient.PostAsync("/transferrecipient", content);
            var json = await response.Content.ReadAsStringAsync();

            var result = JsonSerializer.Deserialize<PaystackRecipientResponse>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (result is not null && result.Status)
                _logger.LogInformation(
                    "Paystack transfer recipient created: {RecipientCode} for {Name}",
                    result.Data?.RecipientCode, request.Name);
            else
                _logger.LogWarning(
                    "Paystack create transfer recipient failed: {Message}",
                    result?.Message ?? "Null response");

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Paystack create transfer recipient failed for {Name}", request.Name);
            return null;
        }
    }

    public async Task<PaystackTransferResponse?> InitiateTransferAsync(PaystackTransferRequest request)
    {
        // Mock mode: auto-initiate
        if (_useMockMode)
            return await Task.FromResult(GetMockTransferResponse(request));

        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                source = request.Source,
                amount = (long)request.Amount,
                recipient = request.Recipient,
                reference = request.Reference,
                reason = request.Reason
            });

            var content = new StringContent(payload, Encoding.UTF8, "application/json");
            var response = await _httpClient.PostAsync("/transfer", content);
            var json = await response.Content.ReadAsStringAsync();

            var result = JsonSerializer.Deserialize<PaystackTransferResponse>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (result is not null && result.Status)
                _logger.LogInformation(
                    "Paystack transfer initiated: Ref={Reference}, Amount={Amount}, Status={Status}",
                    request.Reference, request.Amount, result.Data?.Status);
            else
                _logger.LogWarning(
                    "Paystack transfer initiation failed: {Message}",
                    result?.Message ?? "Null response");

            return result;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Paystack transfer initiation failed for reference {Reference}", request.Reference);
            return null;
        }
    }

    public async Task<PaystackTransferResponse?> VerifyTransferAsync(string transferReference)
    {
        // Mock mode: auto-verify
        if (_useMockMode)
            return await Task.FromResult(new PaystackTransferResponse(
                Status: true,
                Message: "Transfer verified successfully",
                Data: new PaystackTransferData(
                    Id: RandomNumberGenerator.GetInt32(100000, 999999),
                    Reference: transferReference,
                    RecipientCode: "MOCK-RCP-000000",
                    Amount: "0",
                    Currency: "NGN",
                    Status: "success",
                    Reason: null,
                    CreatedAt: DateTime.UtcNow)));

        try
        {
            var response = await _httpClient.GetAsync($"/transfer/verify/{transferReference}");
            var json = await response.Content.ReadAsStringAsync();

            return JsonSerializer.Deserialize<PaystackTransferResponse>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Paystack transfer verification failed for reference {Reference}", transferReference);
            return null;
        }
    }
}
