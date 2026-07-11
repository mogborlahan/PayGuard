using System.Net.Http.Json;
using PayGuard.Maui.Models;
using PayGuard.Shared.DTOs;

namespace PayGuard.Maui.Services;

public interface IPaymentLinkService
{
    Task<PaymentLinkResult?> CreateAsync(CreatePaymentLinkRequest request);
    Task<IReadOnlyList<PaymentLinkListItemResult>> ListAsync(string? status = null);
    Task<PaymentLinkAnalyticsResult?> GetAnalyticsAsync();
    Task<bool> DeleteAsync(Guid id);
    Task<bool> ExtendAsync(Guid id, ExtendPaymentLinkRequest request);
    Task<PaymentLinkResult?> GetByTokenAsync(string token);
}

public class PaymentLinkService : IPaymentLinkService
{
    private readonly ApiClient _api;
    public PaymentLinkService(ApiClient api) => _api = api;

    public async Task<PaymentLinkResult?> CreateAsync(CreatePaymentLinkRequest request)
        => await _api.PostAsync<PaymentLinkResult>("api/v1/payment-links", request);

    public async Task<IReadOnlyList<PaymentLinkListItemResult>> ListAsync(string? status = null)
    {
        var url = "api/v1/payment-links";
        if (!string.IsNullOrEmpty(status)) url += $"?status={status}";
        return await _api.GetAsync<List<PaymentLinkListItemResult>>(url) ?? [];
    }

    public async Task<PaymentLinkAnalyticsResult?> GetAnalyticsAsync()
        => await _api.GetAsync<PaymentLinkAnalyticsResult>("api/v1/payment-links/analytics");

    public async Task<bool> DeleteAsync(Guid id)
    {
        try { await _api.DeleteAsync<object>($"api/v1/payment-links/{id}"); return true; }
        catch { return false; }
    }

    public async Task<bool> ExtendAsync(Guid id, ExtendPaymentLinkRequest request)
    {
        try
        {
            using var httpReq = new HttpRequestMessage(HttpMethod.Patch, $"api/v1/payment-links/{id}/extend")
            {
                Content = System.Net.Http.Json.JsonContent.Create(request)
            };
            // ApiClient doesn't have PatchAsync, so we use raw send
            await _api.PostAsync<object>($"api/v1/payment-links/{id}/extend", request);
            return true;
        }
        catch { return false; }
    }

    public async Task<PaymentLinkResult?> GetByTokenAsync(string token)
        => await _api.GetAsync<PaymentLinkResult>($"api/v1/payment-links/{token}");
}
