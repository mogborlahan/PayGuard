using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;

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

public interface IPaystackClient
{
    Task<PaystackInitializeResponse?> InitializeAsync(PaystackInitializeRequest request);
    Task<PaystackVerifyResponse?> VerifyAsync(string reference);
    Task<PaystackAssignDvaResponse?> AssignDedicatedAccountAsync(PaystackAssignDvaRequest request);
    Task<PaystackDeactivateDvaResponse?> DeactivateDedicatedAccountAsync(int dedicatedAccountId);
}

public class PaystackClient : IPaystackClient
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<PaystackClient> _logger;

    public PaystackClient(HttpClient httpClient, ILogger<PaystackClient> logger)
    {
        _httpClient = httpClient;
        _logger = logger;
    }

    public async Task<PaystackInitializeResponse?> InitializeAsync(PaystackInitializeRequest request)
    {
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
}
