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

/// <summary>
/// B4 tests: dispute resolution routes actual money movement through the payment outbox
/// (<see cref="PendingPaymentOperation"/>) rather than doing bookkeeping inline, and funding
/// places a non-custodial escrow hold so a later release/refund/split can reference it.
/// </summary>
public class EscrowServiceDisputeOutboxTests
{
    private readonly Mock<EscrowRepository> _repository;
    private readonly Mock<IDistributedLockService> _lockService;
    private readonly Mock<NotificationService> _notificationService;
    private readonly Mock<IEventBus> _eventBus;
    private readonly Mock<FraudDetectionService> _fraudDetection;
    private readonly Mock<IKycStatusCheck> _kycStatusCheck;
    private readonly Mock<IKillSwitchCheck> _killSwitchCheck;
    private readonly Mock<ISettlementService> _settlementService;
    private readonly Mock<EscrowRuleOverrideService> _ruleOverrideService;
    private readonly EscrowDbContext _dbContext;
    private readonly Mock<IHoldCapablePaymentProviderAdapter> _holdProvider;
    private readonly Mock<ILogger<EscrowService>> _logger;
    private readonly EscrowService _escrowService;

    public EscrowServiceDisputeOutboxTests()
    {
        var escrowOptions = new DbContextOptionsBuilder<EscrowDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _dbContext = new EscrowDbContext(escrowOptions);

        _repository = new Mock<EscrowRepository>(_dbContext);
        _lockService = new Mock<IDistributedLockService>();

        var notifOptions = new DbContextOptionsBuilder<NotificationDbContext>().Options;
        var notifCtx = new NotificationDbContext(notifOptions);
        var notifRepo = new NotificationRepository(notifCtx);
        var notifPrefRepo = new NotificationPreferenceRepository(notifCtx);
        var deviceTokenRepo = new DeviceTokenRepository(notifCtx);
        var pushService = new FirebasePushService(
            Options.Create(new FirebaseOptions()), deviceTokenRepo,
            Mock.Of<ILogger<FirebasePushService>>());
        _notificationService = new Mock<NotificationService>(notifRepo, notifPrefRepo, pushService, Mock.Of<ILogger<NotificationService>>());
        _eventBus = new Mock<IEventBus>();
        _fraudDetection = new Mock<FraudDetectionService>(Mock.Of<ILogger<FraudDetectionService>>());
        _kycStatusCheck = new Mock<IKycStatusCheck>();
        _killSwitchCheck = new Mock<IKillSwitchCheck>();
        _settlementService = new Mock<ISettlementService>();
        _ruleOverrideService = new Mock<EscrowRuleOverrideService>(_dbContext, Mock.Of<ILogger<EscrowRuleOverrideService>>());
        _holdProvider = new Mock<IHoldCapablePaymentProviderAdapter>();
        _logger = new Mock<ILogger<EscrowService>>();

        _lockService.Setup(x => x.AcquireLockAsync(
                It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IAsyncDisposable>());
        _fraudDetection.Setup(x => x.AnalyzeTransactionAsync(
                It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<decimal>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FraudCheckResult(0, "Low", [], "Allow"));
        _kycStatusCheck.Setup(x => x.IsIdentityVerifiedAsync(It.IsAny<Guid>())).ReturnsAsync(true);
        _kycStatusCheck.Setup(x => x.HasEscrowIdAsync(It.IsAny<Guid>())).ReturnsAsync(true);
        _killSwitchCheck.Setup(x => x.IsNewEscrowsHaltedAsync()).ReturnsAsync(false);
        _killSwitchCheck.Setup(x => x.IsDisbursementsHaltedAsync()).ReturnsAsync(false);
        _repository.Setup(x => x.GetLedgerEntriesAsync(It.IsAny<Guid>())).ReturnsAsync(new List<LedgerEntry>());
        _repository.Setup(x => x.AddLedgerEntryAsync(It.IsAny<LedgerEntry>())).Returns(Task.CompletedTask);
        _repository.Setup(x => x.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        _escrowService = new EscrowService(
            _repository.Object, _lockService.Object, _notificationService.Object, _eventBus.Object,
            _fraudDetection.Object, _kycStatusCheck.Object, _killSwitchCheck.Object,
            _settlementService.Object, _ruleOverrideService.Object, _dbContext, _logger.Object,
            _holdProvider.Object);
    }

    private Transaction CreateDisputedTransaction(Guid disputeId, string holdId = "HOLD-1")
    {
        var txn = new Transaction(Guid.NewGuid(), Guid.NewGuid(), 1000m, "USD", "Sample", 14);
        txn.MarkFunded();
        txn.MarkInProgress();
        txn.MarkDelivered();
        txn.OpenDispute(disputeId);
        txn.AttachEscrowHold(holdId, txn.BuyerId.ToString(), txn.SellerId.ToString());
        return txn;
    }

    // ── Bond lifecycle at dispute-open (spec §5/§9.1) ────────────────────

    [Fact]
    public async Task PlaceDisputeBondAsync_WithHoldCapableFunding_EnqueuesBondHoldOp()
    {
        var disputeId = Guid.NewGuid();
        var txn = CreateDisputedTransaction(disputeId, "HOLD-BOND");
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        // Deal $1000 (100_000 kobo), reputation 500 → multiplier 1.5, base 5% → 7_500 kobo.
        var result = await _escrowService.PlaceDisputeBondAsync(
            txn.Id, disputeId, txn.BuyerId, reputationScore: 500, completedDeals: 5, disputesRaisedLast30Days: 0);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(7_500L, result.Value);

        var op = Assert.Single(_dbContext.PendingPaymentOperations);
        Assert.Equal(PaymentOpType.BondHold, op.OpType);
        Assert.Equal(disputeId, op.DisputeId);
        Assert.Equal(txn.Id, op.TransactionId);
        Assert.Equal($"bond-hold-{disputeId:N}", op.IdempotencyKey);
        using var doc = System.Text.Json.JsonDocument.Parse(op.PayloadJson);
        var root = doc.RootElement;
        Assert.Equal(7_500L, root.GetProperty("amountMinor").GetInt64());
        Assert.Equal(txn.BuyerAccountToken, root.GetProperty("sourceAccountToken").GetString());
    }

    [Fact]
    public async Task PlaceDisputeBondAsync_IsIdempotentPerDispute()
    {
        var disputeId = Guid.NewGuid();
        var txn = CreateDisputedTransaction(disputeId, "HOLD-BOND");
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var first = await _escrowService.PlaceDisputeBondAsync(
            txn.Id, disputeId, txn.BuyerId, 500, 5, 0);
        var second = await _escrowService.PlaceDisputeBondAsync(
            txn.Id, disputeId, txn.BuyerId, 500, 5, 0);

        Assert.True(first.IsSuccess && second.IsSuccess);
        Assert.Single(_dbContext.PendingPaymentOperations);
        Assert.Equal(first.Value, second.Value);
    }

    [Fact]
    public async Task PlaceDisputeBondAsync_WithoutEscrowHold_SkipsWithZero()
    {
        var disputeId = Guid.NewGuid();
        var txn = new Transaction(Guid.NewGuid(), Guid.NewGuid(), 1000m, "USD", "Sample", 14);
        txn.MarkFunded();
        txn.MarkInProgress();
        txn.MarkDelivered();
        txn.OpenDispute(disputeId);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var result = await _escrowService.PlaceDisputeBondAsync(
            txn.Id, disputeId, txn.BuyerId, 500, 5, 0);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(0L, result.Value);
        Assert.Empty(_dbContext.PendingPaymentOperations);
    }

    // ── Funding places the non-custodial hold ─────────────────────────────

    [Fact]
    public async Task FundTransactionAsync_WithHoldCapableProvider_PlacesHoldAndRecordsHoldLedger()
    {
        var txn = new Transaction(Guid.NewGuid(), Guid.NewGuid(), 1000m, "USD", "Sample", 14);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _holdProvider.Setup(x => x.PlaceHoldAsync(
                It.IsAny<string>(), It.IsAny<long>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(new HoldResult(true, null, "HOLD-FUND-1", "MOCKHF-1", 100_000, "USD"));

        var result = await _escrowService.FundTransactionAsync(new FundTransactionCommand(txn.Id, txn.BuyerId));

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal("HOLD-FUND-1", txn.PaymentProviderHoldId);
        _holdProvider.Verify(x => x.PlaceHoldAsync(
            It.IsAny<string>(), 100_000, "USD", It.IsAny<string>()), Times.Once);
        // Funding entry + Hold entry.
        _repository.Verify(r => r.AddLedgerEntryAsync(
            It.Is<LedgerEntry>(e => e.EntryType == LedgerEntryType.Hold)), Times.Once);
    }

    // ── Resolve routes money movement through the outbox ─────────────────

    [Fact]
    public async Task ResolveDisputeForSellerAsync_WithHold_EnqueuesCaptureSplit()
    {
        var disputeId = Guid.NewGuid();
        var txn = CreateDisputedTransaction(disputeId, "HOLD-S");
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        var result = await _escrowService.ResolveDisputeForSellerAsync(
            new ResolveDisputeForSellerCommand(txn.Id, disputeId, Guid.NewGuid(), "SETTLE"));

        Assert.True(result.IsSuccess, result.Error);
        await _dbContext.SaveChangesAsync();
        var op = Assert.Single(_dbContext.PendingPaymentOperations);
        Assert.Equal(PaymentOpType.CaptureSplit, op.OpType);
        Assert.Equal(disputeId, op.DisputeId);
        Assert.Equal(txn.Id, op.TransactionId);
        Assert.Equal("HOLD-S", System.Text.Json.JsonDocument.Parse(op.PayloadJson).RootElement.GetProperty("holdId").GetString());
        Assert.Equal(0L, System.Text.Json.JsonDocument.Parse(op.PayloadJson).RootElement.GetProperty("buyerRefundMinor").GetInt64());
        Assert.Equal(100_000L, System.Text.Json.JsonDocument.Parse(op.PayloadJson).RootElement.GetProperty("sellerPayoutMinor").GetInt64());
    }

    [Fact]
    public async Task ResolveDisputeForBuyerAsync_WithHold_EnqueuesRefund()
    {
        var disputeId = Guid.NewGuid();
        var txn = CreateDisputedTransaction(disputeId, "HOLD-B");
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        var result = await _escrowService.ResolveDisputeForBuyerAsync(
            new ResolveDisputeForBuyerCommand(txn.Id, disputeId, Guid.NewGuid(), "Refund"));

        Assert.True(result.IsSuccess, result.Error);
        await _dbContext.SaveChangesAsync();
        var op = Assert.Single(_dbContext.PendingPaymentOperations);
        Assert.Equal(PaymentOpType.Refund, op.OpType);
        Assert.Equal(disputeId, op.DisputeId);
        var root = System.Text.Json.JsonDocument.Parse(op.PayloadJson).RootElement;
        Assert.Equal("HOLD-B", root.GetProperty("holdId").GetString());
        Assert.Equal(100_000L, root.GetProperty("amountMinor").GetInt64());
    }

    [Fact]
    public async Task ResolveDisputeSplitAsync_WithHold_EnqueuesVariableCaptureSplit()
    {
        var disputeId = Guid.NewGuid();
        var txn = CreateDisputedTransaction(disputeId, "HOLD-SPLIT");
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        // 30% buyer / 70% seller of 1000.00 = 300.00 refund, 700.00 payout.
        var result = await _escrowService.ResolveDisputeSplitAsync(txn.Id, disputeId, Guid.NewGuid(), 3000, 7000);

        Assert.True(result.IsSuccess, result.Error);
        await _dbContext.SaveChangesAsync();
        var op = Assert.Single(_dbContext.PendingPaymentOperations);
        Assert.Equal(PaymentOpType.CaptureSplit, op.OpType);
        var root = System.Text.Json.JsonDocument.Parse(op.PayloadJson).RootElement;
        Assert.Equal(30_000L, root.GetProperty("buyerRefundMinor").GetInt64());
        Assert.Equal(70_000L, root.GetProperty("sellerPayoutMinor").GetInt64());
    }

    [Fact]
    public async Task ResolveDisputeForSellerAsync_WithoutHold_DoesNotEnqueue()
    {
        var disputeId = Guid.NewGuid();
        var txn = new Transaction(Guid.NewGuid(), Guid.NewGuid(), 1000m, "USD", "Sample", 14);
        txn.MarkFunded();
        txn.MarkInProgress();
        txn.MarkDelivered();
        txn.OpenDispute(disputeId);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        var result = await _escrowService.ResolveDisputeForSellerAsync(
            new ResolveDisputeForSellerCommand(txn.Id, disputeId, Guid.NewGuid(), "SETTLE"));

        Assert.True(result.IsSuccess, result.Error);
        Assert.Empty(_dbContext.PendingPaymentOperations);
    }
}
