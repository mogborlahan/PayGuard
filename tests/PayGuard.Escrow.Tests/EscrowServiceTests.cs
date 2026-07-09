using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;
using PayGuard.Shared.Extensions;

namespace PayGuard.Escrow.Tests;

public class EscrowServiceTests
{
    private readonly Mock<EscrowRepository> _repository;
    private readonly Mock<IDistributedLockService> _lockService;
    private readonly Mock<NotificationService> _notificationService;
    private readonly Mock<IEventBus> _eventBus;
    private readonly Mock<FraudDetectionService> _fraudDetection;
    private readonly Mock<ILogger<EscrowService>> _logger;
    private readonly EscrowService _escrowService;
    public EscrowServiceTests()
    {
        var escrowOptions = new DbContextOptionsBuilder<EscrowDbContext>().Options;
        var escrowCtx = new EscrowDbContext(escrowOptions);
        _repository = new Mock<EscrowRepository>(escrowCtx);
        _lockService = new Mock<IDistributedLockService>();

        var notifOptions = new DbContextOptionsBuilder<NotificationDbContext>().Options;
        var notifCtx = new NotificationDbContext(notifOptions);
        var notifRepo = new NotificationRepository(notifCtx);
        var notifPrefRepo = new NotificationPreferenceRepository(notifCtx);
        var deviceTokenRepo = new DeviceTokenRepository(notifCtx);
        var pushService = new FirebasePushService(
            Options.Create(new FirebaseOptions()),
            deviceTokenRepo,
            Mock.Of<ILogger<FirebasePushService>>());
        _notificationService = new Mock<NotificationService>(notifRepo, notifPrefRepo, pushService, Mock.Of<ILogger<NotificationService>>());
        _eventBus = new Mock<IEventBus>();
        _fraudDetection = new Mock<FraudDetectionService>(Mock.Of<ILogger<FraudDetectionService>>());
        _logger = new Mock<ILogger<EscrowService>>();

        _lockService.Setup(x => x.AcquireLockAsync(
                It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IAsyncDisposable>());

        // Default fraud detection returns Low risk (non-blocking) so existing tests pass
        _fraudDetection.Setup(x => x.AnalyzeTransactionAsync(
                It.IsAny<decimal>(), It.IsAny<string>(),
                It.IsAny<int>(), It.IsAny<decimal>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FraudCheckResult(0, "Low", [], "Allow"));

        _escrowService = new EscrowService(
            _repository.Object,
            _lockService.Object,
            _notificationService.Object,
            _eventBus.Object,
            _fraudDetection.Object,
            _logger.Object);
    }

    // ── Create Transaction ─────────────────────────────────────────────────

    [Fact]
    public async Task CreateTransactionAsync_WithSameBuyerAndSeller_ReturnsFailure()
    {
        var command = new CreateTransactionCommand(
            Guid.NewGuid(), Guid.NewGuid(), 100m, "USD", "Test", 7);

        // Force same IDs for this test
        var sameId = Guid.NewGuid();
        var badCommand = new CreateTransactionCommand(sameId, sameId, 100m, "USD", "Test", 7);

        var result = await _escrowService.CreateTransactionAsync(badCommand);

        Assert.True(result.IsFailure);
        Assert.Equal("Buyer and seller must be different", result.Error);
    }

    [Fact]
    public async Task CreateTransactionAsync_WithZeroAmount_ReturnsFailure()
    {
        var command = new CreateTransactionCommand(
            Guid.NewGuid(), Guid.NewGuid(), 0m, "USD", "Test", 7);

        var result = await _escrowService.CreateTransactionAsync(command);

        Assert.True(result.IsFailure);
        Assert.Equal("Amount must be greater than zero", result.Error);
    }

    [Fact]
    public async Task CreateTransactionAsync_WhenValid_CreatesAndPublishesEvent()
    {
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var command = new CreateTransactionCommand(buyerId, sellerId, 500m, "USD", "Test escrow", 14);

        _repository.Setup(r => r.AddAsync(It.IsAny<Transaction>()))
            .Returns(Task.CompletedTask);

        var result = await _escrowService.CreateTransactionAsync(command);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(500m, result.Value.Amount);
        Assert.Equal("Test escrow", result.Value.Description);

        _repository.Verify(r => r.AddAsync(It.IsAny<Transaction>()), Times.Once);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<TransactionEventMessage>(m => m.EventType == "created"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── Get Transaction ────────────────────────────────────────────────────

    [Fact]
    public async Task GetTransactionAsync_WhenNotFound_ReturnsFailure()
    {
        _repository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync((Transaction?)null);

        var result = await _escrowService.GetTransactionAsync(Guid.NewGuid());

        Assert.True(result.IsFailure);
        Assert.Equal("Transaction not found", result.Error);
    }

    [Fact]
    public async Task GetTransactionAsync_WhenFound_ReturnsDetail()
    {
        var txn = CreateSampleTransaction();
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var result = await _escrowService.GetTransactionAsync(txn.Id);

        Assert.True(result.IsSuccess);
        Assert.Equal(txn.Id, result.Value!.Id);
        Assert.Equal(txn.Reference, result.Value.Reference);
    }

    // ── Fund Transaction ───────────────────────────────────────────────────

    [Fact]
    public async Task FundTransactionAsync_WhenBuyerMismatch_ReturnsFailure()
    {
        var txn = CreateSampleTransaction();
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var command = new FundTransactionCommand(txn.Id, Guid.NewGuid());
        var result = await _escrowService.FundTransactionAsync(command);

        Assert.True(result.IsFailure);
        Assert.Contains("Only the buyer", result.Error);
    }

    [Fact]
    public async Task FundTransactionAsync_WhenValid_FundsAndPublishesEvent()
    {
        var txn = CreateSampleTransaction();
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        var command = new FundTransactionCommand(txn.Id, txn.BuyerId);
        var result = await _escrowService.FundTransactionAsync(command);

        Assert.True(result.IsSuccess);
        _repository.Verify(r => r.UpdateAsync(It.IsAny<Transaction>()), Times.Once);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<TransactionEventMessage>(m => m.EventType == "funded"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── Start Delivery ─────────────────────────────────────────────────────

    [Fact]
    public async Task StartDeliveryAsync_WhenSellerMismatch_ReturnsFailure()
    {
        var txn = CreateSampleTransaction(TransactionStatus.Funded);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var command = new StartDeliveryCommand(txn.Id, Guid.NewGuid());
        var result = await _escrowService.StartDeliveryAsync(command);

        Assert.True(result.IsFailure);
        Assert.Contains("Only the seller", result.Error);
    }

    [Fact]
    public async Task StartDeliveryAsync_WhenValid_StartsDeliveryAndPublishesEvent()
    {
        var txn = CreateSampleTransaction(TransactionStatus.Funded);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        var command = new StartDeliveryCommand(txn.Id, txn.SellerId);
        var result = await _escrowService.StartDeliveryAsync(command);

        Assert.True(result.IsSuccess);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<TransactionEventMessage>(m => m.EventType == "in_progress"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── Confirm Delivery ───────────────────────────────────────────────────

    [Fact]
    public async Task ConfirmDeliveryAsync_WhenBuyerMismatch_ReturnsFailure()
    {
        var txn = CreateSampleTransaction(TransactionStatus.InProgress);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var command = new ConfirmDeliveryCommand(txn.Id, Guid.NewGuid());
        var result = await _escrowService.ConfirmDeliveryAsync(command);

        Assert.True(result.IsFailure);
        Assert.Contains("Only the buyer", result.Error);
    }

    [Fact]
    public async Task ConfirmDeliveryAsync_WhenValid_ConfirmsAndPublishesEvent()
    {
        var txn = CreateSampleTransaction(TransactionStatus.InProgress);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        var command = new ConfirmDeliveryCommand(txn.Id, txn.BuyerId);
        var result = await _escrowService.ConfirmDeliveryAsync(command);

        Assert.True(result.IsSuccess);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<TransactionEventMessage>(m => m.EventType == "delivered"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── Release Funds ──────────────────────────────────────────────────────

    [Fact]
    public async Task ReleaseFundsAsync_WhenSellerMismatch_ReturnsFailure()
    {
        var txn = CreateSampleTransaction(TransactionStatus.Delivered);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var command = new ReleaseFundsCommand(txn.Id, Guid.NewGuid(), "SETTLE-001");
        var result = await _escrowService.ReleaseFundsAsync(command);

        Assert.True(result.IsFailure);
        Assert.Contains("Only the seller", result.Error);
    }

    [Fact]
    public async Task ReleaseFundsAsync_WhenValid_ReleasesAndPublishesEvent()
    {
        var txn = CreateSampleTransaction(TransactionStatus.Delivered);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        var command = new ReleaseFundsCommand(txn.Id, txn.SellerId, "SETTLE-001");
        var result = await _escrowService.ReleaseFundsAsync(command);

        Assert.True(result.IsSuccess);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<TransactionEventMessage>(m => m.EventType == "released"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── Cancel Transaction ─────────────────────────────────────────────────

    [Fact]
    public async Task CancelTransactionAsync_WhenFunded_RefundsAndPublishesRefundedEvent()
    {
        var txn = CreateSampleTransaction(TransactionStatus.Funded);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        var command = new CancelTransactionCommand(txn.Id, txn.BuyerId, "Changed mind after funding");
        var result = await _escrowService.CancelTransactionAsync(command);

        Assert.True(result.IsSuccess);
        // When a funded transaction is cancelled, it should actually refund
        // and publish a "refunded" event, not "cancelled"
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<TransactionEventMessage>(m => m.EventType == "refunded"),
            It.IsAny<CancellationToken>()), Times.Once);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<TransactionEventMessage>(m => m.EventType == "cancelled"),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CancelTransactionAsync_WhenBuyerMismatch_ReturnsFailure()
    {
        var txn = CreateSampleTransaction(TransactionStatus.AwaitingFunding);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var command = new CancelTransactionCommand(txn.Id, Guid.NewGuid(), "Changed mind");
        var result = await _escrowService.CancelTransactionAsync(command);

        Assert.True(result.IsFailure);
        Assert.Contains("Only the buyer", result.Error);
    }

    [Fact]
    public async Task CancelTransactionAsync_WhenValid_CancelsAndPublishesEvent()
    {
        var txn = CreateSampleTransaction(TransactionStatus.AwaitingFunding);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        var command = new CancelTransactionCommand(txn.Id, txn.BuyerId, "Changed mind");
        var result = await _escrowService.CancelTransactionAsync(command);

        Assert.True(result.IsSuccess);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<TransactionEventMessage>(m => m.EventType == "cancelled"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── Refund Transaction ─────────────────────────────────────────────────

    [Fact]
    public async Task RefundTransactionAsync_WhenBuyerMismatch_ReturnsFailure()
    {
        var txn = CreateSampleTransaction(TransactionStatus.Funded);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var command = new RefundTransactionCommand(txn.Id, Guid.NewGuid(), "Not satisfied");
        var result = await _escrowService.RefundTransactionAsync(command);

        Assert.True(result.IsFailure);
        Assert.Contains("Only the buyer", result.Error);
    }

    [Fact]
    public async Task RefundTransactionAsync_WhenValid_RefundsAndPublishesEvent()
    {
        var txn = CreateSampleTransaction(TransactionStatus.Funded);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        var command = new RefundTransactionCommand(txn.Id, txn.BuyerId, "Not satisfied");
        var result = await _escrowService.RefundTransactionAsync(command);

        Assert.True(result.IsSuccess);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<TransactionEventMessage>(m => m.EventType == "refunded"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── Admin Operations ───────────────────────────────────────────────────

    [Fact]
    public async Task AdminReleaseFundsAsync_ReleasesWithoutActorCheck()
    {
        var txn = CreateSampleTransaction(TransactionStatus.Delivered);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        var result = await _escrowService.AdminReleaseFundsAsync(txn.Id, "ADMIN-SETTLE");

        Assert.True(result.IsSuccess);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<TransactionEventMessage>(m => m.EventType == "released"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AdminCancelTransactionAsync_CancelsWithoutActorCheck()
    {
        var txn = CreateSampleTransaction(TransactionStatus.AwaitingFunding);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        var result = await _escrowService.AdminCancelTransactionAsync(txn.Id, "Admin override");

        Assert.True(result.IsSuccess);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<TransactionEventMessage>(m => m.EventType == "cancelled"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AdminRefundTransactionAsync_RefundsWithoutActorCheck()
    {
        var txn = CreateSampleTransaction(TransactionStatus.Funded);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        var result = await _escrowService.AdminRefundTransactionAsync(txn.Id, "Admin refund");

        Assert.True(result.IsSuccess);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<TransactionEventMessage>(m => m.EventType == "refunded"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── Dispute Operations ─────────────────────────────────────────────────

    [Fact]
    public async Task DisputeTransactionAsync_ByNonParticipant_ReturnsFailure()
    {
        var txn = CreateSampleTransaction(TransactionStatus.Delivered);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var command = new DisputeTransactionCommand(txn.Id, Guid.NewGuid(), Guid.NewGuid());
        var result = await _escrowService.DisputeTransactionAsync(command);

        Assert.True(result.IsFailure);
        Assert.Contains("Only the buyer or seller", result.Error);
    }

    [Fact]
    public async Task DisputeTransactionAsync_WhenValid_DisputesAndPublishesEvent()
    {
        var txn = CreateSampleTransaction(TransactionStatus.Delivered);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        var disputeId = Guid.NewGuid();
        var command = new DisputeTransactionCommand(txn.Id, txn.BuyerId, disputeId);
        var result = await _escrowService.DisputeTransactionAsync(command);

        Assert.True(result.IsSuccess);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<TransactionEventMessage>(m => m.EventType == "disputed"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── Resolve Dispute ────────────────────────────────────────────────────

    [Fact]
    public async Task ResolveDisputeForSellerAsync_WithWrongDisputeId_ReturnsFailure()
    {
        var txn = CreateSampleTransaction(TransactionStatus.Disputed);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var command = new ResolveDisputeForSellerCommand(
            txn.Id, Guid.NewGuid(), Guid.NewGuid(), "SETTLE");
        var result = await _escrowService.ResolveDisputeForSellerAsync(command);

        Assert.True(result.IsFailure);
        Assert.Contains("Dispute does not belong", result.Error);
    }

    [Fact]
    public async Task ResolveDisputeForSellerAsync_WhenValid_ResolvesAndPublishesEvent()
    {
        var disputeId = Guid.NewGuid();
        var txn = CreateSampleTransaction(TransactionStatus.Disputed, disputeId);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        var command = new ResolveDisputeForSellerCommand(
            txn.Id, disputeId, Guid.NewGuid(), "SETTLE-RESOLVE");
        var result = await _escrowService.ResolveDisputeForSellerAsync(command);

        Assert.True(result.IsSuccess);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<TransactionEventMessage>(m => m.EventType == "released"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ResolveDisputeForBuyerAsync_WhenValid_ResolvesAndPublishesEvent()
    {
        var disputeId = Guid.NewGuid();
        var txn = CreateSampleTransaction(TransactionStatus.Disputed, disputeId);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        var command = new ResolveDisputeForBuyerCommand(
            txn.Id, disputeId, Guid.NewGuid(), "Refund after review");
        var result = await _escrowService.ResolveDisputeForBuyerAsync(command);

        Assert.True(result.IsSuccess);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<TransactionEventMessage>(m => m.EventType == "refunded"),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── User Transactions ──────────────────────────────────────────────────

    [Fact]
    public async Task GetUserTransactionsAsync_ReturnsUsersTransactions()
    {
        var userId = Guid.NewGuid();
        var txns = new List<Transaction>
        {
            CreateSampleTransaction(buyerId: userId),
            CreateSampleTransaction(sellerId: userId)
        };

        _repository.Setup(r => r.GetByUserAsync(userId)).ReturnsAsync(txns);

        var result = await _escrowService.GetUserTransactionsAsync(userId);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value!.Count);
    }

    // ── All Transactions (Admin) ───────────────────────────────────────────

    [Fact]
    public async Task GetAllTransactionsAsync_AppliesPagingAndFiltering()
    {
        var txns = new List<Transaction> { CreateSampleTransaction() };
        _repository.Setup(r => r.GetAllAsync(0, 50, null, null)).ReturnsAsync(txns);

        var result = await _escrowService.GetAllTransactionsAsync();

        Assert.True(result.IsSuccess);
        Assert.Single(result.Value!);
    }

    // ── Helpers ────────────────────────────────────────────────────────────

    private static Transaction CreateSampleTransaction(
        TransactionStatus status = TransactionStatus.AwaitingFunding,
        Guid? disputeId = null,
        Guid? buyerId = null,
        Guid? sellerId = null)
    {
        var buyer = buyerId ?? Guid.NewGuid();
        var seller = sellerId ?? Guid.NewGuid();

        var txn = new Transaction(buyer, seller, 1000m, "USD", "Sample escrow", 14);

        // Move through states to reach the desired status
        if (status == TransactionStatus.AwaitingFunding) { /* default */ }
        else if (status == TransactionStatus.Funded) txn.MarkFunded();
        else if (status == TransactionStatus.InProgress) { txn.MarkFunded(); txn.MarkInProgress(); }
        else if (status == TransactionStatus.Delivered) { txn.MarkFunded(); txn.MarkInProgress(); txn.MarkDelivered(); }
        else if (status == TransactionStatus.Disputed)
        {
            txn.MarkFunded();
            txn.MarkInProgress();
            txn.MarkDelivered();
            txn.OpenDispute(disputeId ?? Guid.NewGuid());
        }
        else if (status == TransactionStatus.Released)
        {
            txn.MarkFunded();
            txn.MarkInProgress();
            txn.MarkDelivered();
            txn.MarkReleased("SETTLE-001");
        }
        else if (status == TransactionStatus.Refunded)
        {
            txn.MarkFunded();
            txn.MarkRefunded("Buyer request");
        }
        else if (status == TransactionStatus.Cancelled)
        {
            txn.MarkCancelled("Buyer changed mind");
        }

        return txn;
    }
}
