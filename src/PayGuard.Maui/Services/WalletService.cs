using PayGuard.Maui.Models;
using PayGuard.Shared.DTOs;

namespace PayGuard.Maui.Services;

public interface IWalletService
{
    Task<WalletResult?> GetBalanceAsync();
    Task<IReadOnlyList<WalletTransactionResult>> GetTransactionsAsync(int page = 1, int pageSize = 20);
    Task<WalletTransactionResult?> TransferAsync(TransferRequest request);
    Task<WalletTransactionResult?> WithdrawAsync(WithdrawRequest request);
}

public class WalletService : IWalletService
{
    private readonly ApiClient _api;
    public WalletService(ApiClient api) => _api = api;

    public async Task<WalletResult?> GetBalanceAsync()
        => await _api.GetAsync<WalletResult>("api/v1/wallet/balance");

    public async Task<IReadOnlyList<WalletTransactionResult>> GetTransactionsAsync(int page = 1, int pageSize = 20)
        => await _api.GetAsync<List<WalletTransactionResult>>($"api/v1/wallet/transactions?page={page}&pageSize={pageSize}") ?? [];

    public async Task<WalletTransactionResult?> TransferAsync(TransferRequest request)
        => await _api.PostAsync<WalletTransactionResult>("api/v1/wallet/transfer", request);

    public async Task<WalletTransactionResult?> WithdrawAsync(WithdrawRequest request)
        => await _api.PostAsync<WalletTransactionResult>("api/v1/wallet/withdraw", request);
}
