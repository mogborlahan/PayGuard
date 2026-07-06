using Moq;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;
using PayGuard.Shared.Extensions;
using PayGuard.Wallet.Application;
using PayGuard.Wallet.Domain;
using PayGuard.Wallet.Infrastructure;

namespace PayGuard.Wallet.Tests;

public class WalletServiceTests
{
    private readonly Mock<IWalletRepository> _repository;
    private readonly Mock<IDistributedLockService> _lockService;
    private readonly WalletService _walletService;
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid OtherUserId = Guid.NewGuid();
    private const string Currency = "NGN";

    public WalletServiceTests()
    {
        _repository = new Mock<IWalletRepository>();
        _lockService = new Mock<IDistributedLockService>();
        _lockService.Setup(x => x.AcquireLockAsync(
                It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IAsyncDisposable>());

        _walletService = new WalletService(_repository.Object, _lockService.Object);
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    private static Domain.Wallet MakeWallet(Guid? userId = null, decimal balance = 0m)
    {
        var id = userId ?? UserId;
        var wallet = new Domain.Wallet(id, Currency);
        if (balance > 0)
        {
            wallet.Credit(balance, "INIT", "Initial balance");
        }
        return wallet;
    }

    // ── GetWalletAsync ─────────────────────────────────────────────────────

    [Fact]
    public async Task GetWallet_WhenNotFound_ReturnsFailure()
    {
        _repository.Setup(r => r.GetByUserIdAsync(UserId))
            .ReturnsAsync((Domain.Wallet?)null);

        var result = await _walletService.GetWalletAsync(UserId);

        Assert.True(result.IsFailure);
        Assert.Contains("not found", result.Error);
    }

    [Fact]
    public async Task GetWallet_WhenFound_ReturnsMappedResult()
    {
        var wallet = MakeWallet();
        _repository.Setup(r => r.GetByUserIdAsync(UserId))
            .ReturnsAsync(wallet);

        var result = await _walletService.GetWalletAsync(UserId);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(wallet.Id, result.Value.Id);
        Assert.Equal(Currency, result.Value.Currency);
        Assert.Equal("Active", result.Value.Status);
    }

    // ── CreditAsync ────────────────────────────────────────────────────────

    [Fact]
    public async Task Credit_WhenLockNotAcquired_ReturnsFailure()
    {
        _lockService.Setup(x => x.AcquireLockAsync(
                It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((IAsyncDisposable?)null);

        var result = await _walletService.CreditAsync(
            new CreditWalletCommand(UserId, 1000m, Currency, "REF-001", "Test credit"));

        Assert.True(result.IsFailure);
        Assert.Contains("high concurrency", result.Error);

        _lockService.Setup(x => x.AcquireLockAsync(
                It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IAsyncDisposable>());
    }

    [Fact]
    public async Task Credit_WhenNoWallet_CreatesAndCredits()
    {
        // Capture arguments at call time to avoid Moq reference-state gotcha
        var addedWallets = new List<Domain.Wallet>();
        var updatedWallets = new List<Domain.Wallet>();

        _repository.Setup(r => r.GetByUserIdAsync(UserId))
            .ReturnsAsync((Domain.Wallet?)null);
        _repository.Setup(r => r.AddAsync(It.IsAny<Domain.Wallet>()))
            .Callback<Domain.Wallet>(w => addedWallets.Add(w))
            .Returns(Task.CompletedTask);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Domain.Wallet>()))
            .Callback<Domain.Wallet>(w => updatedWallets.Add(w))
            .Returns(Task.CompletedTask);

        var result = await _walletService.CreditAsync(
            new CreditWalletCommand(UserId, 1000m, Currency, "REF-CR-001", "Test credit"));

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(1000m, result.Value.Balance);
        Assert.Single(addedWallets);
        Assert.Equal(UserId, addedWallets[0].UserId);
        Assert.Single(updatedWallets);
        Assert.Equal(1000m, updatedWallets[0].Balance);
    }

    [Fact]
    public async Task Credit_WhenWalletExists_CreditsExisting()
    {
        var wallet = MakeWallet(balance: 500m);
        _repository.Setup(r => r.GetByUserIdAsync(UserId)).ReturnsAsync(wallet);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Domain.Wallet>()))
            .Returns(Task.CompletedTask);

        var result = await _walletService.CreditAsync(
            new CreditWalletCommand(UserId, 1000m, Currency, "REF-CR-002", "Additional credit"));

        Assert.True(result.IsSuccess);
        Assert.Equal(1500m, result.Value!.Balance);
        _repository.Verify(r => r.UpdateAsync(It.Is<Domain.Wallet>(w =>
            w.Balance == 1500m)), Times.Once);
    }

    // ── DebitAsync ────────────────────────────────────────────────────────

    [Fact]
    public async Task Debit_WhenWalletNotFound_ReturnsFailure()
    {
        _repository.Setup(r => r.GetByUserIdAsync(UserId))
            .ReturnsAsync((Domain.Wallet?)null);

        var result = await _walletService.DebitAsync(
            new DebitWalletCommand(UserId, 100m, Currency, "REF-DR-001", "Test debit"));

        Assert.True(result.IsFailure);
        Assert.Contains("Wallet not found", result.Error);
    }

    [Fact]
    public async Task Debit_WhenInsufficientFunds_ReturnsFailure()
    {
        var wallet = MakeWallet(balance: 50m);
        _repository.Setup(r => r.GetByUserIdAsync(UserId)).ReturnsAsync(wallet);

        var result = await _walletService.DebitAsync(
            new DebitWalletCommand(UserId, 100m, Currency, "REF-DR-002", "Overdraft"));

        Assert.True(result.IsFailure);
        Assert.Contains("Insufficient", result.Error);
    }

    [Fact]
    public async Task Debit_WhenSufficientFunds_DebitsSuccessfully()
    {
        var wallet = MakeWallet(balance: 1000m);
        _repository.Setup(r => r.GetByUserIdAsync(UserId)).ReturnsAsync(wallet);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Domain.Wallet>()))
            .Returns(Task.CompletedTask);

        var result = await _walletService.DebitAsync(
            new DebitWalletCommand(UserId, 400m, Currency, "REF-DR-003", "Payment"));

        Assert.True(result.IsSuccess);
        Assert.Equal(600m, result.Value!.Balance);
        _repository.Verify(r => r.UpdateAsync(It.Is<Domain.Wallet>(w =>
            w.Balance == 600m)), Times.Once);
    }

    // ── TransferAsync ──────────────────────────────────────────────────────

    [Fact]
    public async Task Transfer_WhenNegativeAmount_ReturnsFailure()
    {
        var result = await _walletService.TransferAsync(
            new TransferCommand(UserId, OtherUserId, -100m, Currency, null));

        Assert.True(result.IsFailure);
        Assert.Contains("greater than zero", result.Error);
    }

    [Fact]
    public async Task Transfer_WhenSameWallet_ReturnsFailure()
    {
        var result = await _walletService.TransferAsync(
            new TransferCommand(UserId, UserId, 100m, Currency, null));

        Assert.True(result.IsFailure);
        Assert.Contains("same wallet", result.Error);
    }

    [Fact]
    public async Task Transfer_WhenInsufficientFunds_ReturnsFailure()
    {
        var fromWallet = MakeWallet(balance: 30m);
        _repository.Setup(r => r.GetByUserIdAsync(UserId)).ReturnsAsync(fromWallet);
        _repository.Setup(r => r.GetByUserIdAsync(OtherUserId))
            .ReturnsAsync(MakeWallet(OtherUserId, balance: 0m));

        var result = await _walletService.TransferAsync(
            new TransferCommand(UserId, OtherUserId, 100m, Currency, "Test"));

        Assert.True(result.IsFailure);
        Assert.Contains("Insufficient", result.Error);
    }

    [Fact]
    public async Task Transfer_WhenValid_TransfersSuccessfully()
    {
        var fromWallet = MakeWallet(balance: 2000m);
        var toWallet = MakeWallet(OtherUserId, balance: 500m);

        _repository.Setup(r => r.GetByUserIdAsync(UserId)).ReturnsAsync(fromWallet);
        _repository.Setup(r => r.GetByUserIdAsync(OtherUserId)).ReturnsAsync(toWallet);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Domain.Wallet>()))
            .Returns(Task.CompletedTask);

        var result = await _walletService.TransferAsync(
            new TransferCommand(UserId, OtherUserId, 1000m, Currency, "Payment for goods"));

        Assert.True(result.IsSuccess);
        Assert.Equal(1000m, result.Value!.Balance);

        _repository.Verify(r => r.UpdateAsync(It.Is<Domain.Wallet>(w =>
            w.UserId == UserId && w.Balance == 1000m)), Times.Once);
        _repository.Verify(r => r.UpdateAsync(It.Is<Domain.Wallet>(w =>
            w.UserId == OtherUserId && w.Balance == 1500m)), Times.Once);
    }

    // ── Freeze / Unfreeze ──────────────────────────────────────────────────

    [Fact]
    public async Task Freeze_WhenWalletNotFound_ReturnsFailure()
    {
        _repository.Setup(r => r.GetByUserIdAsync(UserId))
            .ReturnsAsync((Domain.Wallet?)null);

        var result = await _walletService.FreezeWalletAsync(UserId);

        Assert.True(result.IsFailure);
        Assert.Contains("not found", result.Error);
    }

    [Fact]
    public async Task Freeze_WhenAlreadyFrozen_ReturnsFailure()
    {
        var wallet = MakeWallet();
        wallet.Freeze();
        _repository.Setup(r => r.GetByUserIdAsync(UserId)).ReturnsAsync(wallet);

        var result = await _walletService.FreezeWalletAsync(UserId);

        Assert.True(result.IsFailure);
        Assert.Contains("already frozen", result.Error);
    }

    [Fact]
    public async Task Freeze_WhenActive_FreezesSuccessfully()
    {
        var wallet = MakeWallet();
        _repository.Setup(r => r.GetByUserIdAsync(UserId)).ReturnsAsync(wallet);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Domain.Wallet>()))
            .Returns(Task.CompletedTask);

        var result = await _walletService.FreezeWalletAsync(UserId);

        Assert.True(result.IsSuccess);
        Assert.Equal("Frozen", result.Value!.Status);
        _repository.Verify(r => r.UpdateAsync(It.Is<Domain.Wallet>(w =>
            w.Status == WalletStatus.Frozen)), Times.Once);
    }

    [Fact]
    public async Task Unfreeze_WhenNotFrozen_ReturnsFailure()
    {
        var wallet = MakeWallet();
        _repository.Setup(r => r.GetByUserIdAsync(UserId)).ReturnsAsync(wallet);

        var result = await _walletService.UnfreezeWalletAsync(UserId);

        Assert.True(result.IsFailure);
        Assert.Contains("not currently frozen", result.Error);
    }

    [Fact]
    public async Task Unfreeze_WhenFrozen_UnfreezesSuccessfully()
    {
        var wallet = MakeWallet();
        wallet.Freeze();
        _repository.Setup(r => r.GetByUserIdAsync(UserId)).ReturnsAsync(wallet);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Domain.Wallet>()))
            .Returns(Task.CompletedTask);

        var result = await _walletService.UnfreezeWalletAsync(UserId);

        Assert.True(result.IsSuccess);
        Assert.Equal("Active", result.Value!.Status);
        _repository.Verify(r => r.UpdateAsync(It.Is<Domain.Wallet>(w =>
            w.Status == WalletStatus.Active)), Times.Once);
    }

    // ── WithdrawAsync ──────────────────────────────────────────────────────

    [Fact]
    public async Task Withdraw_WhenInsufficientFunds_ReturnsFailure()
    {
        var wallet = MakeWallet(balance: 50m);
        _repository.Setup(r => r.GetByUserIdAsync(UserId)).ReturnsAsync(wallet);

        var result = await _walletService.WithdrawAsync(
            new WithdrawCommand(UserId, 100m, Currency, "Test withdrawal"));

        Assert.True(result.IsFailure);
        Assert.Contains("Insufficient", result.Error);
    }

    [Fact]
    public async Task Withdraw_WhenSufficient_DebitsSuccessfully()
    {
        var wallet = MakeWallet(balance: 5000m);
        _repository.Setup(r => r.GetByUserIdAsync(UserId)).ReturnsAsync(wallet);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Domain.Wallet>()))
            .Returns(Task.CompletedTask);

        var result = await _walletService.WithdrawAsync(
            new WithdrawCommand(UserId, 2000m, Currency, "ATM withdrawal"));

        Assert.True(result.IsSuccess);
        Assert.Equal(3000m, result.Value!.Balance);
    }

    // ── EnsureWalletExistsAsync ────────────────────────────────────────────

    [Fact]
    public async Task EnsureWallet_WhenAlreadyExists_DoesNotCreateNew()
    {
        _repository.Setup(r => r.GetByUserIdAsync(UserId))
            .ReturnsAsync(MakeWallet());

        var result = await _walletService.EnsureWalletExistsAsync(UserId, Currency);

        Assert.True(result.IsSuccess);
        _repository.Verify(r => r.AddAsync(It.IsAny<Domain.Wallet>()), Times.Never);
    }

    [Fact]
    public async Task EnsureWallet_WhenNotExists_CreatesNew()
    {
        _repository.Setup(r => r.GetByUserIdAsync(UserId))
            .ReturnsAsync((Domain.Wallet?)null);
        _repository.Setup(r => r.AddAsync(It.IsAny<Domain.Wallet>()))
            .Returns(Task.CompletedTask);

        var result = await _walletService.EnsureWalletExistsAsync(UserId, Currency);

        Assert.True(result.IsSuccess);
        _repository.Verify(r => r.AddAsync(It.Is<Domain.Wallet>(w =>
            w.UserId == UserId && w.Balance == 0m)), Times.Once);
    }

    // ── GetTransactionsAsync ───────────────────────────────────────────────

    [Fact]
    public async Task GetTransactions_WhenWalletNotFound_ReturnsFailure()
    {
        _repository.Setup(r => r.GetByUserIdAsync(UserId))
            .ReturnsAsync((Domain.Wallet?)null);

        var result = await _walletService.GetTransactionsAsync(UserId);

        Assert.True(result.IsFailure);
        Assert.Contains("not found", result.Error);
    }

    [Fact]
    public async Task GetTransactions_WhenWalletFound_ReturnsTransactions()
    {
        var wallet = MakeWallet(balance: 1000m);
        _repository.Setup(r => r.GetByUserIdAsync(UserId)).ReturnsAsync(wallet);
        _repository.Setup(r => r.GetTransactionsAsync(wallet.Id, 0, 20))
            .ReturnsAsync(new List<WalletTransaction>());

        var result = await _walletService.GetTransactionsAsync(UserId);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
    }
}
