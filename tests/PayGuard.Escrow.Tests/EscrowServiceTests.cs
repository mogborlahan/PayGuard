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
    private readonly Mock<IKycStatusCheck> _kycStatusCheck;
    private readonly Mock<IKillSwitchCheck> _killSwitchCheck;
    private readonly Mock<ISettlementService> _settlementService;
    private readonly Mock<EscrowRuleOverrideService> _ruleOverrideService;
    private readonly EscrowDbContext _dbContext;
    private readonly Mock<ILogger<EscrowService>> _logger;
    private readonly EscrowService _escrowService;
    public EscrowServiceTests()
    {
        var escrowOptions = new DbContextOptionsBuilder<EscrowDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        var escrowCtx = new EscrowDbContext(escrowOptions);
        _dbContext = escrowCtx;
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
        _kycStatusCheck = new Mock<IKycStatusCheck>();
        _killSwitchCheck = new Mock<IKillSwitchCheck>();
        _settlementService = new Mock<ISettlementService>();
        _ruleOverrideService = new Mock<EscrowRuleOverrideService>(
            escrowCtx,
            Mock.Of<ILogger<EscrowRuleOverrideService>>());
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

        // Default KYC: both buyer and seller are verified (non-blocking)
        _kycStatusCheck.Setup(x => x.IsIdentityVerifiedAsync(It.IsAny<Guid>()))
            .ReturnsAsync(true);

        // Default EscrowID: both buyer and seller have EscrowID assigned
        _kycStatusCheck.Setup(x => x.HasEscrowIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync(true);

        // Default kill switch: all operations allowed (non-blocking)
        _killSwitchCheck.Setup(x => x.IsNewEscrowsHaltedAsync())
            .ReturnsAsync(false);
        _killSwitchCheck.Setup(x => x.IsDisbursementsHaltedAsync())
            .ReturnsAsync(false);

        // Default settlement: payout succeeds
        // Note: ISettlementService.InitiatePayoutAsync takes decimal amountKobo,
        // so It.IsAny<decimal>() must be used (not long) to match at runtime.
        _settlementService.Setup(x => x.InitiatePayoutAsync(
                It.IsAny<Guid>(), It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(Result.Success(new SettlementResult("TFR-REF-001", "pending", "50000", "NGN", null, null)));

        // Default seller payout: succeeds with no fee deducted (FeeKobo = 0) so
        // release-path tests that don't exercise fee logic keep their prior behavior.
        _settlementService.Setup(x => x.InitiateSellerPayoutAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(Result.Success(new SettlementResult(
                "TFR-REF-001", "pending", "50000", "NGN", null, null, FeeKobo: 0, SellerFeeBps: 100)));

        // Default ledger entries: empty list (no existing entries)
        _repository.Setup(x => x.GetLedgerEntriesAsync(It.IsAny<Guid>()))
            .ReturnsAsync(new List<LedgerEntry>());

        _escrowService = new EscrowService(
            _repository.Object,
            _lockService.Object,
            _notificationService.Object,
            _eventBus.Object,
            _fraudDetection.Object,
            _kycStatusCheck.Object,
            _killSwitchCheck.Object,
            _settlementService.Object,
            _ruleOverrideService.Object,
            _dbContext,
            _logger.Object,
            null);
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

    /// <summary>
    /// D-3: sponsorship metadata flows from the validated delegation (command) into
    /// the persisted Transaction entity AND the returned result — the transaction is
    /// truthfully labeled "Reputation Sponsor ≠ participant" (spec §17).
    /// </summary>
    [Fact]
    public async Task CreateTransactionAsync_WithSponsorship_StampsAndSurfacesMetadata()
    {
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var sponsorId = Guid.NewGuid();
        var delegationId = Guid.NewGuid();
        var delegateId = Guid.NewGuid();

        var command = new CreateTransactionCommand(
            buyerId, sellerId, 500m, "USD", "Sponsored escrow", 14,
            SponsorUserId: sponsorId, DelegationId: delegationId, CreatedByUserId: delegateId);

        Transaction? persisted = null;
        _repository.Setup(r => r.AddAsync(It.IsAny<Transaction>()))
            .Callback<Transaction>(t => persisted = t)
            .Returns(Task.CompletedTask);

        var result = await _escrowService.CreateTransactionAsync(command);

        Assert.True(result.IsSuccess);
        // Persisted entity carries the stamp (creation-only).
        Assert.NotNull(persisted);
        Assert.Equal(sponsorId, persisted!.SponsorUserId);
        Assert.Equal(delegationId, persisted.DelegationId);
        Assert.Equal(delegateId, persisted.CreatedByUserId);
        // Result surfaces sponsor ids so the controller can enrich the sponsor NAME.
        Assert.Equal(sponsorId, result.Value!.SponsorUserId);
        Assert.Equal(delegationId, result.Value.DelegationId);
        Assert.Equal(delegateId, result.Value.CreatedByUserId);
    }

    /// <summary>
    /// D-3 negative: an unsupported transaction carries no sponsorship metadata in
    /// the persisted entity or the result (no accidental "sponsored" labeling).
    /// </summary>
    [Fact]
    public async Task CreateTransactionAsync_WithoutSponsorship_NoSponsorLabels()
    {
        var command = new CreateTransactionCommand(
            Guid.NewGuid(), Guid.NewGuid(), 500m, "USD", "Plain escrow", 14);

        Transaction? persisted = null;
        _repository.Setup(r => r.AddAsync(It.IsAny<Transaction>()))
            .Callback<Transaction>(t => persisted = t)
            .Returns(Task.CompletedTask);

        var result = await _escrowService.CreateTransactionAsync(command);

        Assert.True(result.IsSuccess);
        Assert.NotNull(persisted);
        Assert.Null(persisted!.SponsorUserId);
        Assert.Null(persisted.DelegationId);
        Assert.Null(persisted.CreatedByUserId);
        Assert.Null(result.Value!.SponsorUserId);
        Assert.Null(result.Value.DelegationId);
    }

    [Fact]
    public async Task Transaction_References_AreUniqueAndFitColumnLimit()
    {
        // Regression: the old reference format (PG-<seconds>-<4 digits>) had only
        // 9,000 combinations per second against the UNIQUE index on the Reference
        // column, so two transactions created in the same second could collide
        // with a 23505 duplicate-key failure. The new format must be unique and
        // stay within the 20-char column limit.
        var seen = new HashSet<string>();
        for (var i = 0; i < 50; i++)
        {
            var txn = new Transaction(
                Guid.NewGuid(), Guid.NewGuid(), 500m, "USD", "Test", 7);
            Assert.InRange(txn.Reference.Length, 1, 20);
            Assert.StartsWith("PG-", txn.Reference);
            Assert.True(seen.Add(txn.Reference), $"Duplicate reference generated: {txn.Reference}");
        }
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

    [Fact]
    public async Task FundTransactionAsync_WhenFirstSaveThrowsConcurrency_RetriesAndSucceeds()
    {
        // First load returns an AwaitingFunding txn; the retry re-fetch returns a fresh
        // instance (simulating the row having been written underneath us), which the
        // idempotent retry then funds and saves.
        var txn = CreateSampleTransaction();
        var retriedTxn = CreateSampleTransaction();

        var loadCalls = 0;
        _repository.Setup(r => r.GetByIdAsync(txn.Id))
            .Returns(() =>
            {
                loadCalls++;
                return Task.FromResult<Transaction?>(loadCalls == 1 ? txn : retriedTxn);
            });

        var updateCalls = 0;
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>()))
            .Returns(() =>
            {
                updateCalls++;
                return updateCalls == 1
                    ? Task.FromException(new DbUpdateConcurrencyException())
                    : Task.CompletedTask;
            });

        var command = new FundTransactionCommand(txn.Id, txn.BuyerId);
        var result = await _escrowService.FundTransactionAsync(command);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(TransactionStatus.Funded, retriedTxn.Status);

        // First save threw; the retry re-fetched and re-saved.
        _repository.Verify(r => r.GetByIdAsync(txn.Id), Times.Exactly(2));
        _repository.Verify(r => r.UpdateAsync(It.IsAny<Transaction>()), Times.Exactly(2));

        // The flow completes normally after the retry: one ledger entry + one funded event.
        _repository.Verify(r => r.AddLedgerEntryAsync(It.IsAny<LedgerEntry>()), Times.Once);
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

    [Fact]
    public async Task ReleaseFundsAsync_WhenSellerFeeApplied_RecordsNetReleaseAndFeeLedgerEntry()
    {
        var txn = CreateSampleTransaction(TransactionStatus.Delivered); // Amount = 1000
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        // Settlement applies a 200 bps (2%) seller fee: gross 100000 kobo → fee 2000, net 98000
        _settlementService.Setup(x => x.InitiateSellerPayoutAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(Result.Success(new SettlementResult(
                "TFR-FEE-001", "pending", "98000", "NGN", null, null, FeeKobo: 2000, SellerFeeBps: 200)));

        var command = new ReleaseFundsCommand(txn.Id, txn.SellerId, "SETTLE-001");
        var result = await _escrowService.ReleaseFundsAsync(command);

        Assert.True(result.IsSuccess, result.Error);

        // The fee-aware settlement was invoked with the transaction id + gross amount
        _settlementService.Verify(x => x.InitiateSellerPayoutAsync(
            txn.SellerId, txn.Id, 100000m, txn.Currency, txn.Reference), Times.Once);

        // Release ledger entry reflects the NET amount (100000 - 2000)
        _repository.Verify(r => r.AddLedgerEntryAsync(
            It.Is<LedgerEntry>(e => e.EntryType == LedgerEntryType.Release && e.AmountKobo == -98000)), Times.Once);

        // A separate Fee ledger entry records the platform fee
        _repository.Verify(r => r.AddLedgerEntryAsync(
            It.Is<LedgerEntry>(e => e.EntryType == LedgerEntryType.Fee && e.AmountKobo == -2000)), Times.Once);
    }

    [Fact]
    public async Task ReleaseFundsAsync_WhenNoSellerFee_NoFeeLedgerEntry()
    {
        var txn = CreateSampleTransaction(TransactionStatus.Delivered);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        // No fee (FeeKobo = 0) → full gross released, no Fee entry
        _settlementService.Setup(x => x.InitiateSellerPayoutAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(Result.Success(new SettlementResult(
                "TFR-NOFEE", "pending", "100000", "NGN", null, null, FeeKobo: 0, SellerFeeBps: 0)));

        var command = new ReleaseFundsCommand(txn.Id, txn.SellerId, "SETTLE-001");
        var result = await _escrowService.ReleaseFundsAsync(command);

        Assert.True(result.IsSuccess, result.Error);

        _repository.Verify(r => r.AddLedgerEntryAsync(
            It.Is<LedgerEntry>(e => e.EntryType == LedgerEntryType.Release && e.AmountKobo == -100000)), Times.Once);
        _repository.Verify(r => r.AddLedgerEntryAsync(
            It.Is<LedgerEntry>(e => e.EntryType == LedgerEntryType.Fee)), Times.Never);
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

    [Fact]
    public async Task CancelTransactionAsync_WhenFundedAndRefundProcessed_ExposesRefundedDisplayStatus()
    {
        // Regression: a funded transaction cancelled by the buyer initiates a refund
        // payout. The settlement success flips the raw Status to PayoutInitiated, but
        // the user-facing DisplayStatus must read "Refunded" — the buyer needs to know
        // the transaction was cancelled and their money is being returned.
        var txn = CreateSampleTransaction(TransactionStatus.Funded);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);

        _settlementService.Setup(x => x.InitiatePayoutAsync(
                It.IsAny<Guid>(), It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(Result.Success(new SettlementResult(
                "TFR-REFUND", "pending", "100000", "NGN", null, null, FeeKobo: 0, SellerFeeBps: 0)));

        var command = new CancelTransactionCommand(txn.Id, txn.BuyerId, "Changed mind after funding");
        var result = await _escrowService.CancelTransactionAsync(command);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(TransactionStatus.PayoutInitiated, txn.Status);
        Assert.Equal("Refunded", result.Value!.DisplayStatus);
    }

    [Fact]
    public async Task GetTransactionAsync_WhenRefundedWithPayoutTracking_ExposesRefundedDisplayStatus()
    {
        // A refunded transaction whose payout is settling (or settled/failed) must
        // present as "Refunded", not the internal Payout* state.
        var txn = CreateSampleTransaction(TransactionStatus.Refunded);
        txn.MarkPayoutInitiated("TFR-REFUND-2");
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var result = await _escrowService.GetTransactionAsync(txn.Id);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(TransactionStatus.PayoutInitiated.ToString(), result.Value!.Status);
        Assert.Equal("Refunded", result.Value.DisplayStatus);
        // The buyer's detail screen shows the refund transfer reference
        Assert.Equal("TFR-REFUND-2", result.Value.PayoutTransferRef);
        Assert.Null(result.Value.PayoutSettledAt);
        Assert.Null(result.Value.PayoutFailedReason);
        // Terminal money-state: no further user actions available
        Assert.True(result.Value.IsTerminal);
        Assert.False(result.Value.CanCancel);
        Assert.False(result.Value.CanDispute);
    }

    [Fact]
    public async Task GetTransactionAsync_WhenFunded_ExposesActionCapabilities()
    {
        // A funded transaction is actionable: the buyer can cancel (refund path) and
        // the seller can dispatch. The dispute button must NOT show here — the seller
        // has not shipped yet, so a dispute is not possible (and would contradict
        // "dispute only after a successful delivery").
        var txn = CreateSampleTransaction(TransactionStatus.Funded);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var result = await _escrowService.GetTransactionAsync(txn.Id);

        Assert.True(result.IsSuccess, result.Error);
        Assert.False(result.Value!.IsTerminal);
        Assert.True(result.Value.CanCancel);
        Assert.False(result.Value.CanDispute);
        Assert.True(result.Value.CanDispatch);
        Assert.False(result.Value.CanFund);
        Assert.False(result.Value.CanRelease);
    }

    [Fact]
    public async Task GetTransactionAsync_WhenInProgress_DisputeNotAvailable()
    {
        // Item is in transit (dispatched but not delivered): still no dispute button.
        var txn = CreateSampleTransaction(TransactionStatus.InProgress);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var result = await _escrowService.GetTransactionAsync(txn.Id);

        Assert.True(result.IsSuccess, result.Error);
        Assert.False(result.Value!.CanDispute);
        Assert.False(result.Value.CanDispatch); // dispatch already done
    }

    [Fact]
    public async Task GetTransactionAsync_WhenDelivered_DisputeAvailable()
    {
        // A successful delivery (Delivered) is the ONLY state where the dispute button
        // is available — item shipped AND buyer confirmed receipt.
        var txn = CreateSampleTransaction(TransactionStatus.Delivered);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var result = await _escrowService.GetTransactionAsync(txn.Id);

        Assert.True(result.IsSuccess, result.Error);
        Assert.False(result.Value!.IsTerminal);
        Assert.True(result.Value.CanDispute);
        Assert.True(result.Value.CanRelease);
        Assert.False(result.Value.CanCancel);
        Assert.False(result.Value.CanDispatch);
    }

    [Fact]
    public async Task GetTransactionAsync_WhenDisputed_StaysActiveAndCannotReDispute()
    {
        // A disputed transaction is NOT terminal — it remains on the dashboard as
        // active (awaiting admin resolution, escrow value still counted) and the
        // parties can no longer open another dispute.
        var txn = CreateSampleTransaction(TransactionStatus.Disputed);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var result = await _escrowService.GetTransactionAsync(txn.Id);

        Assert.True(result.IsSuccess, result.Error);
        Assert.False(result.Value!.IsTerminal);
        Assert.False(result.Value.CanDispute);
        Assert.False(result.Value.CanCancel);
    }

    [Fact]
    public async Task GetTransactionAsync_WhenRefundPayoutFailed_ExposesFailureReason()
    {
        // A failed refund payout must not be described as "being returned" — the
        // banner needs the provider's failure reason so the buyer can contact support.
        var txn = CreateSampleTransaction(TransactionStatus.Refunded);
        txn.MarkPayoutInitiated("TFR-REFUND-FAIL");
        txn.MarkPayoutFailed("Insufficient funds");
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var result = await _escrowService.GetTransactionAsync(txn.Id);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(TransactionStatus.PayoutFailed.ToString(), result.Value!.Status);
        Assert.Equal("Refunded", result.Value.DisplayStatus);
        Assert.Equal("Insufficient funds", result.Value.PayoutFailedReason);
        Assert.Equal("TFR-REFUND-FAIL", result.Value.PayoutTransferRef);
    }

    [Fact]
    public async Task GetTransactionAsync_WhenReleasedWithPayoutTracking_ExposesReleasedDisplayStatus()
    {
        // Same principle for releases: a seller-released transaction whose payout is
        // settling must read "Released" to both parties.
        var txn = CreateSampleTransaction(TransactionStatus.Released);
        txn.MarkPayoutInitiated("TFR-RELEASE");
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var result = await _escrowService.GetTransactionAsync(txn.Id);

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(TransactionStatus.PayoutInitiated.ToString(), result.Value!.Status);
        Assert.Equal("Released", result.Value.DisplayStatus);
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

    // ── Buyer Lock Spec Tests (§9) ───────────────────────────────────────

    [Fact]
    public async Task CreateTransactionAsync_KycUnverifiedBuyer_ReturnsFailure()
    {
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var command = new CreateTransactionCommand(buyerId, sellerId, 500m, "USD", "Test", 7);

        // Buyer is NOT KYC-verified
        _kycStatusCheck.Setup(x => x.IsIdentityVerifiedAsync(buyerId))
            .ReturnsAsync(false);
        _kycStatusCheck.Setup(x => x.IsIdentityVerifiedAsync(sellerId))
            .ReturnsAsync(true);

        var result = await _escrowService.CreateTransactionAsync(command);

        Assert.True(result.IsFailure);
        Assert.Contains("Buyer identity verification", result.Error);
    }

    [Fact]
    public async Task CreateTransactionAsync_KycUnverifiedSeller_ReturnsFailure()
    {
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var command = new CreateTransactionCommand(buyerId, sellerId, 500m, "USD", "Test", 7);

        // Seller is NOT KYC-verified
        _kycStatusCheck.Setup(x => x.IsIdentityVerifiedAsync(buyerId))
            .ReturnsAsync(true);
        _kycStatusCheck.Setup(x => x.IsIdentityVerifiedAsync(sellerId))
            .ReturnsAsync(false);

        var result = await _escrowService.CreateTransactionAsync(command);

        Assert.True(result.IsFailure);
        Assert.Contains("Seller identity verification", result.Error);
    }

    [Fact]
    public async Task CreateTransactionAsync_WhenKillSwitchHalted_ReturnsFailure()
    {
        var command = new CreateTransactionCommand(
            Guid.NewGuid(), Guid.NewGuid(), 500m, "USD", "Test", 7);

        _killSwitchCheck.Setup(x => x.IsNewEscrowsHaltedAsync())
            .ReturnsAsync(true);

        var result = await _escrowService.CreateTransactionAsync(command);

        Assert.True(result.IsFailure);
        Assert.Contains("temporarily disabled", result.Error);
    }

    [Fact]
    public async Task CreateTransactionAsync_LockedBuyerReceivesNotification()
    {
        // Spec §9, test #11: The locked buyer receives a notification at the
        // moment they're referenced in a new transaction.
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var command = new CreateTransactionCommand(buyerId, sellerId, 500m, "USD", "Test", 7);

        _repository.Setup(r => r.AddAsync(It.IsAny<Transaction>()))
            .Returns(Task.CompletedTask);

        // Clear any notification calls from setup
        _notificationService.Invocations.Clear();

        var result = await _escrowService.CreateTransactionAsync(command);

        Assert.True(result.IsSuccess);

        // Verify the locked buyer was notified ("transaction.locked" event type)
        _notificationService.Verify(n => n.SendAsync(
            It.Is<SendNotificationCommand>(c =>
                c.UserId == buyerId &&
                c.Type == "transaction.locked")), Times.Once);
    }

    // ── Reassign Buyer Tests (§2.3 / §9) ────────────────────────────────

    [Fact]
    public async Task ReassignBuyerAsync_TransactionNotFound_ReturnsFailure()
    {
        _repository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>()))
            .ReturnsAsync((Transaction?)null);

        var command = new ReassignBuyerCommand(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Test");
        var result = await _escrowService.ReassignBuyerAsync(command);

        Assert.True(result.IsFailure);
        Assert.Equal("Transaction not found", result.Error);
    }

    [Fact]
    public async Task ReassignBuyerAsync_WhenNotSeller_ReturnsFailure()
    {
        var txn = CreateSampleTransaction();
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var command = new ReassignBuyerCommand(txn.Id, Guid.NewGuid(), Guid.NewGuid(), "Test");
        var result = await _escrowService.ReassignBuyerAsync(command);

        Assert.True(result.IsFailure);
        Assert.Contains("Only the seller", result.Error);
    }

    [Fact]
    public async Task ReassignBuyerAsync_AfterFunded_ReturnsFailure()
    {
        // Spec §9, test #10: Reassigning the locked buyer after FUNDED is rejected at the API layer
        var txn = CreateSampleTransaction(TransactionStatus.Funded);
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var command = new ReassignBuyerCommand(txn.Id, Guid.NewGuid(), txn.SellerId, "Test reassign");
        var result = await _escrowService.ReassignBuyerAsync(command);

        Assert.True(result.IsFailure);
        Assert.Contains("Cannot reassign buyer", result.Error);
    }

    [Fact]
    public async Task ReassignBuyerAsync_WhenValid_RecordsAuditTrail()
    {
        // Spec §2.3: Every reassignment is an explicit action with audit log entry
        var txn = CreateSampleTransaction();
        var newBuyerId = Guid.NewGuid();
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);
        _repository.Setup(r => r.AddBuyerReassignmentAsync(It.IsAny<BuyerReassignment>()))
            .Returns(Task.CompletedTask);

        var command = new ReassignBuyerCommand(txn.Id, newBuyerId, txn.SellerId, "Buyer changed their mind");
        var result = await _escrowService.ReassignBuyerAsync(command);

        Assert.True(result.IsSuccess);

        // Verify audit trail was recorded
        _repository.Verify(r => r.AddBuyerReassignmentAsync(
            It.Is<BuyerReassignment>(a =>
                a.TransactionId == txn.Id &&
                a.NewBuyerAccountId == newBuyerId &&
                a.ActorId == txn.SellerId)), Times.Once);

        // Verify notification was sent to new buyer
        _notificationService.Verify(n => n.SendAsync(
            It.Is<SendNotificationCommand>(c =>
                c.UserId == newBuyerId &&
                c.Type == "transaction.locked")), Times.Once);
    }

    [Fact]
    public async Task AdminReassignBuyerAsync_SkipsSellerCheck()
    {
        // Admin can reassign buyer without being the seller (follows AdminXxxAsync pattern)
        var txn = CreateSampleTransaction();
        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);
        _repository.Setup(r => r.AddBuyerReassignmentAsync(It.IsAny<BuyerReassignment>()))
            .Returns(Task.CompletedTask);

        var newBuyerId = Guid.NewGuid();
        var adminId = Guid.NewGuid(); // Not the seller — should still work
        var result = await _escrowService.AdminReassignBuyerAsync(txn.Id, newBuyerId, adminId, "Admin override");

        Assert.True(result.IsSuccess);
        _repository.Verify(r => r.AddBuyerReassignmentAsync(
            It.Is<BuyerReassignment>(a => a.ActorId == adminId)), Times.Once);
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
