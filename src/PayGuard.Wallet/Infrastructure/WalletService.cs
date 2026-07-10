using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;
using PayGuard.Shared.Extensions;
using PayGuard.Wallet.Application;
using PayGuard.Wallet.Domain;

namespace PayGuard.Wallet.Infrastructure;

public class WalletService : IWalletService
{
    private readonly IWalletRepository _repository;
    private readonly IDistributedLockService _lockService;

    public WalletService(IWalletRepository repository, IDistributedLockService lockService)
    {
        _repository = repository;
        _lockService = lockService;
    }

    private static string LockKey(Guid userId) => $"wallet:user:{userId:N}";
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(10);

    public async Task<Result<WalletResult>> GetWalletAsync(Guid userId)
    {
        var wallet = await _repository.GetByUserIdAsync(userId);
        if (wallet is null)
            return Result.Failure<WalletResult>("Wallet not found");

        return Result.Success(Map(wallet));
    }

    public virtual async Task<Result<WalletResult>> CreditAsync(CreditWalletCommand command)
    {
        await using var handle = await _lockService.AcquireLockAsync(LockKey(command.UserId), LockTimeout);
        if (handle is null)
            return Result.Failure<WalletResult>("Unable to process wallet operation right now due to high concurrency. Please try again.");

        var wallet = await GetOrCreateWallet(command.UserId, command.Currency);

        if (wallet.IsFailure)
            return Result.Failure<WalletResult>(wallet.Error!);

        var w = wallet.Value!;
        w.Credit(command.Amount, command.Reference, command.Description);
        await _repository.UpdateAsync(w);

        return Result.Success(Map(w));
    }

    public async Task<Result<WalletResult>> DebitAsync(DebitWalletCommand command)
    {
        await using var handle = await _lockService.AcquireLockAsync(LockKey(command.UserId), LockTimeout);
        if (handle is null)
            return Result.Failure<WalletResult>("Unable to process wallet operation right now due to high concurrency. Please try again.");

        var wallet = await _repository.GetByUserIdAsync(command.UserId);
        if (wallet is null)
            return Result.Failure<WalletResult>("Wallet not found");

        if (!string.Equals(wallet.Currency, command.Currency, StringComparison.OrdinalIgnoreCase))
            return Result.Failure<WalletResult>("Currency mismatch");

        try
        {
            wallet.Debit(command.Amount, command.Reference, command.Description);
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<WalletResult>(ex.Message);
        }

        await _repository.UpdateAsync(wallet);
        return Result.Success(Map(wallet));
    }

    public async Task<Result<WalletResult>> TransferAsync(TransferCommand command)
    {
        if (command.Amount <= 0)
            return Result.Failure<WalletResult>("Amount must be greater than zero");

        if (command.FromUserId == command.ToUserId)
            return Result.Failure<WalletResult>("Cannot transfer to the same wallet");

        // Lock both wallets, ordering by user ID to prevent deadlocks
        var (firstId, secondId) = command.FromUserId == command.ToUserId
            ? (command.FromUserId, Guid.Empty)
            : command.FromUserId.CompareTo(command.ToUserId) < 0
                ? (command.FromUserId, command.ToUserId)
                : (command.ToUserId, command.FromUserId);

        await using var firstHandle = await _lockService.AcquireLockAsync(LockKey(firstId), LockTimeout);
        if (firstHandle is null)
            return Result.Failure<WalletResult>("Unable to process transfer right now due to high concurrency. Please try again.");

        await using var secondHandle = secondId != Guid.Empty
            ? await _lockService.AcquireLockAsync(LockKey(secondId), LockTimeout)
            : null;

        if (secondHandle is null && secondId != Guid.Empty)
            return Result.Failure<WalletResult>("Unable to process transfer right now due to high concurrency. Please try again.");

        var fromWallet = await _repository.GetByUserIdAsync(command.FromUserId);
        if (fromWallet is null)
            return Result.Failure<WalletResult>("Sender wallet not found");

        if (fromWallet.Status != WalletStatus.Active)
            return Result.Failure<WalletResult>("Sender wallet is not active");

        if (!string.Equals(fromWallet.Currency, command.Currency, StringComparison.OrdinalIgnoreCase))
            return Result.Failure<WalletResult>("Sender currency mismatch");

        var toWallet = await _repository.GetByUserIdAsync(command.ToUserId);
        if (toWallet is null)
        {
            var created = await GetOrCreateWallet(command.ToUserId, command.Currency);
            if (created.IsFailure)
                return Result.Failure<WalletResult>(created.Error!);
            toWallet = created.Value!;
        }

        if (toWallet.Status != WalletStatus.Active)
            return Result.Failure<WalletResult>("Recipient wallet is not active");

        if (!string.Equals(toWallet.Currency, command.Currency, StringComparison.OrdinalIgnoreCase))
            return Result.Failure<WalletResult>("Recipient currency mismatch");

        try
        {
            var debitRef = $"TRF-{Guid.NewGuid():N}"[..20];
            fromWallet.Debit(command.Amount, debitRef, command.Description ?? $"Transfer to {command.ToUserId}");

            var creditRef = $"TRF-{Guid.NewGuid():N}"[..20];
            toWallet!.Credit(command.Amount, creditRef, command.Description ?? $"Transfer from {command.FromUserId}");
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<WalletResult>(ex.Message);
        }

        await _repository.UpdateAsync(fromWallet);
        await _repository.UpdateAsync(toWallet);

        return Result.Success(Map(fromWallet));
    }

    public async Task<Result> EnsureWalletExistsAsync(Guid userId, string currency)
    {
        var existing = await _repository.GetByUserIdAsync(userId);
        if (existing is not null)
            return Result.Success();

        var wallet = new Domain.Wallet(userId, currency);
        await _repository.AddAsync(wallet);
        return Result.Success();
    }

    public async Task<Result<WalletResult>> WithdrawAsync(WithdrawCommand command)
    {
        // Withdrawal uses the existing Debit flow but with user-facing semantics.
        // The wallet is debited immediately; actual Paystack transfer payout is
        // handled asynchronously (to be integrated with Paystack Transfer API).
        return await DebitAsync(new DebitWalletCommand(
            command.UserId,
            command.Amount,
            command.Currency,
            $"WTH-{Guid.NewGuid():N}"[..20],
            command.Description ?? "Wallet withdrawal"));
    }

    public async Task<Result<IReadOnlyList<WalletTransactionResult>>> GetTransactionsAsync(
        Guid userId, int page = 1, int pageSize = 20)
    {
        var wallet = await _repository.GetByUserIdAsync(userId);
        if (wallet is null)
            return Result.Failure<IReadOnlyList<WalletTransactionResult>>("Wallet not found");

        var skip = (page - 1) * pageSize;
        var transactions = await _repository.GetTransactionsAsync(wallet.Id, skip, pageSize);

        return Result.Success<IReadOnlyList<WalletTransactionResult>>(
            transactions.Select(MapTransaction).ToList());
    }

    public async Task<Result<WalletResult>> FreezeWalletAsync(Guid userId)
    {
        await using var handle = await _lockService.AcquireLockAsync(LockKey(userId), LockTimeout);
        if (handle is null)
            return Result.Failure<WalletResult>("Unable to process wallet operation right now due to high concurrency. Please try again.");

        var wallet = await _repository.GetByUserIdAsync(userId);
        if (wallet is null)
            return Result.Failure<WalletResult>("Wallet not found");

        if (wallet.Status == WalletStatus.Frozen)
            return Result.Failure<WalletResult>("Wallet is already frozen");

        if (wallet.Status == WalletStatus.Closed)
            return Result.Failure<WalletResult>("Cannot freeze a closed wallet");

        wallet.Freeze();
        await _repository.UpdateAsync(wallet);
        return Result.Success(Map(wallet));
    }

    public async Task<Result<WalletResult>> UnfreezeWalletAsync(Guid userId)
    {
        await using var handle = await _lockService.AcquireLockAsync(LockKey(userId), LockTimeout);
        if (handle is null)
            return Result.Failure<WalletResult>("Unable to process wallet operation right now due to high concurrency. Please try again.");

        var wallet = await _repository.GetByUserIdAsync(userId);
        if (wallet is null)
            return Result.Failure<WalletResult>("Wallet not found");

        if (wallet.Status != WalletStatus.Frozen)
            return Result.Failure<WalletResult>("Wallet is not currently frozen");

        wallet.Unfreeze();
        await _repository.UpdateAsync(wallet);
        return Result.Success(Map(wallet));
    }

    public async Task<Result<WalletResult>> CloseWalletAsync(Guid userId)
    {
        await using var handle = await _lockService.AcquireLockAsync(LockKey(userId), LockTimeout);
        if (handle is null)
            return Result.Failure<WalletResult>("Unable to process wallet operation right now due to high concurrency. Please try again.");

        var wallet = await _repository.GetByUserIdAsync(userId);
        if (wallet is null)
            return Result.Failure<WalletResult>("Wallet not found");

        if (wallet.Status == WalletStatus.Closed)
            return Result.Failure<WalletResult>("Wallet is already closed");

        try
        {
            wallet.Close();
        }
        catch (InvalidOperationException ex)
        {
            return Result.Failure<WalletResult>(ex.Message);
        }

        await _repository.UpdateAsync(wallet);
        return Result.Success(Map(wallet));
    }

    private async Task<Result<Domain.Wallet>> GetOrCreateWallet(Guid userId, string currency)
    {
        var existing = await _repository.GetByUserIdAsync(userId);
        if (existing is not null)
            return Result.Success(existing);

        var wallet = new Domain.Wallet(userId, currency);
        await _repository.AddAsync(wallet);
        return Result.Success(wallet);
    }

    private static WalletResult Map(Domain.Wallet w) => new(
        w.Id, w.Balance, w.Currency, w.Status.ToString(), w.CreatedAt);

    private static WalletTransactionResult MapTransaction(WalletTransaction t) => new(
        t.Id, t.Type.ToString(), t.Amount, t.BalanceBefore, t.BalanceAfter,
        t.Reference, t.Description, t.CreatedAt);
}
