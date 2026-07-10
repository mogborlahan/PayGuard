using PayGuard.Shared.Extensions;

namespace PayGuard.Wallet.Application;

public interface IWalletService
{
    Task<Result<WalletResult>> GetWalletAsync(Guid userId);
    Task<Result<WalletResult>> CreditAsync(CreditWalletCommand command);
    Task<Result<WalletResult>> DebitAsync(DebitWalletCommand command);
    Task<Result<WalletResult>> TransferAsync(TransferCommand command);
    Task<Result> EnsureWalletExistsAsync(Guid userId, string currency);
    Task<Result<WalletResult>> WithdrawAsync(WithdrawCommand command);
    Task<Result<IReadOnlyList<WalletTransactionResult>>> GetTransactionsAsync(Guid userId, int page = 1, int pageSize = 20);
    Task<Result<WalletResult>> FreezeWalletAsync(Guid userId);
    Task<Result<WalletResult>> UnfreezeWalletAsync(Guid userId);
    Task<Result<WalletResult>> CloseWalletAsync(Guid userId);
}
