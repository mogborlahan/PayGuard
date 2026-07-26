using System.Net.Http.Json;
using PayGuard.Maui.Models;
using PayGuard.Shared.DTOs;

namespace PayGuard.Maui.Services;

public interface IEscrowService
{
    Task<TransactionResult?> CreateAsync(CreateTransactionRequest request);
    Task<IReadOnlyList<TransactionResult>> ListAsync();
    Task<TransactionDetailResult?> GetDetailAsync(Guid id);
    Task<TransactionResult?> FundAsync(Guid id);
    Task<TransactionResult?> StartDeliveryAsync(Guid id);
    Task<TransactionResult?> ConfirmDeliveryAsync(Guid id);
    Task<TransactionResult?> ReleaseAsync(Guid id, ReleaseFundsRequest request);
    Task<TransactionResult?> CancelAsync(Guid id, CancelTransactionRequest request);
    Task<TransactionResult?> DisputeAsync(Guid id);
    Task<IReadOnlyList<EventResult>> GetEventsAsync(Guid id);
}

public class EscrowService : IEscrowService
{
    private readonly ApiClient _api;
    public EscrowService(ApiClient api) => _api = api;

    public async Task<TransactionResult?> CreateAsync(CreateTransactionRequest request)
        => await _api.PostAsync<TransactionResult>("api/v1/transactions", request);

    public async Task<IReadOnlyList<TransactionResult>> ListAsync()
        => await _api.GetAsync<List<TransactionResult>>("api/v1/transactions") ?? [];

    public async Task<TransactionDetailResult?> GetDetailAsync(Guid id)
        => await _api.GetAsync<TransactionDetailResult>($"api/v1/transactions/{id}");

    public async Task<TransactionResult?> FundAsync(Guid id)
        => await _api.PostAsync<TransactionResult>($"api/v1/transactions/{id}/fund");

    public async Task<TransactionResult?> StartDeliveryAsync(Guid id)
        => await _api.PostAsync<TransactionResult>($"api/v1/transactions/{id}/start-delivery");

    public async Task<TransactionResult?> ConfirmDeliveryAsync(Guid id)
        => await _api.PostAsync<TransactionResult>($"api/v1/transactions/{id}/confirm-delivery");

    public async Task<TransactionResult?> ReleaseAsync(Guid id, ReleaseFundsRequest request)
        => await _api.PostAsync<TransactionResult>($"api/v1/transactions/{id}/release", request);

    public async Task<TransactionResult?> CancelAsync(Guid id, CancelTransactionRequest request)
        => await _api.PostAsync<TransactionResult>($"api/v1/transactions/{id}/cancel", request);

    public async Task<TransactionResult?> DisputeAsync(Guid id)
        => await _api.PostAsync<TransactionResult>($"api/v1/transactions/{id}/dispute");

    public async Task<IReadOnlyList<EventResult>> GetEventsAsync(Guid id)
        => await _api.GetAsync<List<EventResult>>($"api/v1/transactions/{id}/events") ?? [];
}
