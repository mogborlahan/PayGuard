using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Escrow.Services;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;
using PayGuard.Shared.Extensions;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// End-to-end service tests for the overhauled dispatch, split-code verification,
/// formal courier delivery, buyer inspection photo notice/grace period, and
/// early buyer fund-release flows.
/// </summary>
public class DeliveryFlowOverhaulTests
{
    private readonly EscrowDbContext _dbContext;
    private readonly Mock<EscrowRepository> _repository;
    private readonly Mock<NotificationService> _notificationService;
    private readonly IvrRateLimiter _rateLimiter;
    private readonly Mock<IvrRecordingService> _recordingService;
    private readonly Mock<IDistributedLockService> _lockService;
    private readonly Mock<IEventBus> _eventBus;
    private readonly Mock<FraudDetectionService> _fraudDetection;
    private readonly Mock<IKycStatusCheck> _kycStatusCheck;
    private readonly Mock<IKillSwitchCheck> _killSwitchCheck;
    private readonly Mock<ISettlementService> _settlementService;
    private readonly Mock<EscrowRuleOverrideService> _ruleOverrideService;

    public DeliveryFlowOverhaulTests()
    {
        var escrowOptions = new DbContextOptionsBuilder<EscrowDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        _dbContext = new EscrowDbContext(escrowOptions);
        _repository = new Mock<EscrowRepository>(_dbContext);

        var notifOptions = new DbContextOptionsBuilder<NotificationDbContext>().Options;
        var notifCtx = new NotificationDbContext(notifOptions);
        var pushService = new FirebasePushService(
            Options.Create(new FirebaseOptions()),
            new DeviceTokenRepository(notifCtx),
            Mock.Of<ILogger<FirebasePushService>>());
        _notificationService = new Mock<NotificationService>(
            new NotificationRepository(notifCtx),
            new NotificationPreferenceRepository(notifCtx),
            pushService,
            Mock.Of<ILogger<NotificationService>>());

        _rateLimiter = new IvrRateLimiter(_repository.Object, Mock.Of<ILogger<IvrRateLimiter>>());
        _recordingService = new Mock<IvrRecordingService>(
            Mock.Of<IObjectStorageService>(),
            Mock.Of<IHttpClientFactory>(),
            Mock.Of<ILogger<IvrRecordingService>>());

        _lockService = new Mock<IDistributedLockService>();
        _lockService.Setup(x => x.AcquireLockAsync(
                It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IAsyncDisposable>());

        _eventBus = new Mock<IEventBus>();
        _fraudDetection = new Mock<FraudDetectionService>(Mock.Of<ILogger<FraudDetectionService>>());
        _fraudDetection.Setup(x => x.AnalyzeTransactionAsync(
                It.IsAny<decimal>(), It.IsAny<string>(),
                It.IsAny<int>(), It.IsAny<decimal>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FraudCheckResult(0, "Low", [], "Allow"));

        _kycStatusCheck = new Mock<IKycStatusCheck>();
        _kycStatusCheck.Setup(x => x.IsIdentityVerifiedAsync(It.IsAny<Guid>())).ReturnsAsync(true);
        _kycStatusCheck.Setup(x => x.HasEscrowIdAsync(It.IsAny<Guid>())).ReturnsAsync(true);
        _kycStatusCheck.Setup(x => x.IsKybVerifiedAsync(It.IsAny<Guid>())).ReturnsAsync(true);

        _killSwitchCheck = new Mock<IKillSwitchCheck>();
        _killSwitchCheck.Setup(x => x.IsNewEscrowsHaltedAsync()).ReturnsAsync(false);
        _killSwitchCheck.Setup(x => x.IsDisbursementsHaltedAsync()).ReturnsAsync(false);

        _settlementService = new Mock<ISettlementService>();
        _settlementService.Setup(x => x.InitiateSellerPayoutAsync(
                It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<decimal>(), It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(Result.Success(new SettlementResult(
                "TFR-OVERHAUL-001", "pending", "50000", "NGN", null, null, FeeKobo: 0, SellerFeeBps: 0)));

        _ruleOverrideService = new Mock<EscrowRuleOverrideService>(
            _dbContext,
            Mock.Of<ILogger<EscrowRuleOverrideService>>());

        _repository.Setup(r => r.GetLedgerEntriesAsync(It.IsAny<Guid>())).ReturnsAsync(new List<LedgerEntry>());
        _repository.Setup(r => r.GetRiderArrivedDeliveriesAsync()).ReturnsAsync(new List<DeliveryRecord>());
        _repository.Setup(r => r.GetIvrCallLogsByDeliveryAsync(It.IsAny<Guid>())).ReturnsAsync(new List<IvrCallLog>());
        _repository.Setup(r => r.UpdateAsync(It.IsAny<Transaction>())).Returns(Task.CompletedTask);
        _repository.Setup(r => r.UpdateDeliveryRecordAsync(It.IsAny<DeliveryRecord>())).Returns(Task.CompletedTask);
        _repository.Setup(r => r.AddIvrCallLogAsync(It.IsAny<IvrCallLog>())).Returns(Task.CompletedTask);
        _repository.Setup(r => r.UpdateIvrCallLogAsync(It.IsAny<IvrCallLog>())).Returns(Task.CompletedTask);
        _repository.Setup(r => r.AddTelephonyCostLogAsync(It.IsAny<TelephonyCostLog>())).Returns(Task.CompletedTask);
        _repository.Setup(r => r.UpdateRateLimitCounterAsync(It.IsAny<IvrRateLimitCounter>())).Returns(Task.CompletedTask);
    }

    private DeliveryService BuildDeliveryService(IIvrGateway? ivrGateway = null, bool fixedCodes = false)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Delivery:UseFixedTestCodes"] = fixedCodes ? "true" : "false",
            })
            .Build();

        return new DeliveryService(
            _repository.Object,
            _notificationService.Object,
            new PinSplitService(),
            ivrGateway ?? new MockIvrGateway(Mock.Of<ILogger<MockIvrGateway>>()),
            _rateLimiter,
            _recordingService.Object,
            config,
            Mock.Of<ILogger<DeliveryService>>());
    }

    private EscrowService BuildEscrowService() => new(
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
        Mock.Of<ILogger<EscrowService>>(),
        null);

    private static Transaction CreateFundedTransaction(decimal amount = 50_000m, int timelineDays = 7)
    {
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var txn = new Transaction(buyerId, sellerId, amount, "NGN", "Overhaul flow test item", timelineDays);
        txn.MarkFunded();
        return txn;
    }

    [Fact]
    public async Task FormalCourier_SubmitDispatch_ImmediatelyMarksInTransitAndInProgress_AndPackageReceivedDelivers()
    {
        var txn = CreateFundedTransaction(amount: 120_000m);
        DeliveryRecord? saved = null;

        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txn.Id)).ReturnsAsync(() => saved);
        _repository.Setup(r => r.AddDeliveryRecordAsync(It.IsAny<DeliveryRecord>()))
            .Callback<DeliveryRecord>(r => saved = r)
            .Returns(Task.CompletedTask);

        var ivrGateway = new Mock<IIvrGateway>();
        var service = BuildDeliveryService(ivrGateway.Object);

        var submitResult = await service.SubmitDispatchAsync(new SubmitDispatchCommand(
            TransactionId: txn.Id,
            SellerId: txn.SellerId,
            DispatchType: "FormalCourier",
            RiderOrBusName: string.Empty,
            RiderOrBusPhone: string.Empty,
            PickupStationName: "VI Drop-off Branch",
            PickupStationAddress: "14 Adeola Odeku, Lagos",
            FormalCourierName: "DHL Express",
            FormalCourierTrackingCode: "DHL-NG-778899",
            HandoffPhotoUrl: "https://cdn.payguard.com/formal-handoff.jpg",
            HandoffPhotoTakenAt: DateTime.UtcNow,
            InformalAcknowledged: false,
            WarningDisplayed: false,
            FormalCourierDeliveryType: "DoorDelivery"));

        Assert.True(submitResult.IsSuccess, submitResult.Error);
        Assert.NotNull(saved);
        Assert.Equal("DoorDelivery", saved!.FormalCourierDeliveryType);
        Assert.Equal("DoorDelivery", submitResult.Value!.FormalCourierDeliveryType);
        Assert.Equal(DeliveryStatus.InTransit, saved.Status);
        Assert.Equal(TransactionStatus.InProgress, txn.Status);
        Assert.Null(saved.SellerPin);
        Assert.Null(saved.BuyerPin);

        ivrGateway.Verify(
            g => g.PlaceOutboundCallAsync(
                It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<string?>()),
            Times.Never);

        var confirmResult = await service.ConfirmDeliveryByPinAsync(
            new ConfirmDeliveryByPinCommand(txn.Id, txn.BuyerId, string.Empty));

        Assert.True(confirmResult.IsSuccess, confirmResult.Error);
        Assert.Equal(DeliveryStatus.DeliveryConfirmed, saved.Status);
        Assert.Equal(TransactionStatus.Delivered, txn.Status);
        Assert.True(txn.DeliveredAt.HasValue);
    }

    [Fact]
    public async Task InformalCourier_HighValueAbove500k_SucceedsWithoutHardBlock_AndVerifyingDispatchCodeMarksInTransit()
    {
        var txn = CreateFundedTransaction(amount: 750_000m);
        DeliveryRecord? saved = null;

        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txn.Id)).ReturnsAsync(() => saved);
        _repository.Setup(r => r.AddDeliveryRecordAsync(It.IsAny<DeliveryRecord>()))
            .Callback<DeliveryRecord>(r => saved = r)
            .Returns(Task.CompletedTask);

        var service = BuildDeliveryService();

        var submitResult = await service.SubmitDispatchAsync(new SubmitDispatchCommand(
            TransactionId: txn.Id,
            SellerId: txn.SellerId,
            DispatchType: "InformalRider",
            RiderOrBusName: "Emeka Okafor",
            RiderOrBusPhone: "08012345678",
            PickupStationName: "Yaba Dispatch Hub",
            PickupStationAddress: "21 Herbert Macaulay Way",
            FormalCourierName: null,
            FormalCourierTrackingCode: null,
            HandoffPhotoUrl: "camera://handoff-750k.jpg",
            HandoffPhotoTakenAt: DateTime.UtcNow,
            InformalAcknowledged: true,
            WarningDisplayed: true));

        Assert.True(submitResult.IsSuccess, submitResult.Error);
        Assert.NotNull(saved);
        Assert.Equal(DeliveryStatus.DispatchPinIssued, saved!.Status);
        Assert.Equal(TransactionStatus.Funded, txn.Status);
        Assert.False(string.IsNullOrEmpty(saved.SellerPin));
        Assert.False(string.IsNullOrEmpty(saved.BuyerPin));

        var callResult = await service.TriggerDispatchCallAsync(new TriggerDispatchCallCommand(txn.Id, txn.SellerId));
        Assert.True(callResult.IsSuccess, callResult.Error);

        var verifyResult = await service.VerifySellerDispatchCodeAsync(
            new VerifySellerDispatchCodeCommand(txn.Id, txn.SellerId, saved.SellerPin!));

        Assert.True(verifyResult.IsSuccess, verifyResult.Error);
        Assert.True(verifyResult.Value!.IsMatch);
        Assert.Equal(DeliveryStatus.InTransit, saved.Status);
        Assert.Equal(TransactionStatus.InProgress, txn.Status);
    }

    [Fact]
    public async Task TriggerRiderArrivalCallAsync_WhenInTransit_PlacesOutboundCallWithBuyerPin_AndMarksRiderArrived()
    {
        var txn = CreateFundedTransaction();
        txn.MarkInProgress();

        var record = new DeliveryRecord(txn.Id, txn.Amount);
        record.SubmitDispatch(
            DispatchType.InformalRider,
            "Tunde Balogun",
            "08023456789",
            pickupStationName: "Ikeja Terminal",
            pickupStationAddress: null,
            formalCourierName: null,
            formalCourierTrackingCode: null,
            deliveryPin: "123456",
            handoffPhotoUrl: "camera://handoff.jpg",
            handoffPhotoTakenAt: DateTime.UtcNow,
            informalAcknowledged: true);
        record.SetIvrCodes(PinSplitService.HashCode("123456789012"), "123456", "789012");
        record.TryVerifySellerDispatchCode("123456");
        record.MarkInTransit(); // -> InTransit

        string? capturedAnnouncedPin = null;
        var ivrGateway = new Mock<IIvrGateway>();
        ivrGateway.Setup(g => g.PlaceOutboundCallAsync(
                "08023456789",
                It.IsAny<string>(),
                It.IsAny<int>(),
                It.IsAny<string>(),
                It.IsAny<string?>()))
            .Callback<string, string, int, string, string?>((_, _, _, _, pin) => capturedAnnouncedPin = pin)
            .ReturnsAsync(new IvrOutboundCallResult("CA-ARRIVAL-001", true));

        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txn.Id)).ReturnsAsync(record);

        var service = BuildDeliveryService(ivrGateway.Object);

        var arrivalResult = await service.TriggerRiderArrivalCallAsync(
            new TriggerRiderArrivalCallCommand(txn.Id, txn.BuyerId));

        Assert.True(arrivalResult.IsSuccess, arrivalResult.Error);
        Assert.Equal(DeliveryStatus.RiderArrived, record.Status);
        Assert.False(string.IsNullOrEmpty(arrivalResult.Value!.CallSid));
        Assert.Equal("CA-ARRIVAL-001", record.DeliveryCallSid);
        Assert.Equal("789012", capturedAnnouncedPin);

        ivrGateway.Verify(g => g.PlaceOutboundCallAsync(
            "08023456789",
            It.IsAny<string>(),
            It.IsAny<int>(),
            It.IsAny<string>(),
            "789012"), Times.Once);
    }

    [Fact]
    public async Task VerifyDeliveryCodeAsync_WithCompleteDeliveryOnMatchTrue_CompletesDeliveryAndMarksTransactionDelivered()
    {
        var txn = CreateFundedTransaction();
        txn.MarkInProgress();

        var record = new DeliveryRecord(txn.Id, txn.Amount);
        record.SubmitDispatch(
            DispatchType.BusPark,
            "Chidi Transport",
            "08034567890",
            pickupStationName: "Jibowu Park",
            pickupStationAddress: null,
            formalCourierName: null,
            formalCourierTrackingCode: null,
            deliveryPin: "123456",
            handoffPhotoUrl: "camera://bus-park.jpg",
            handoffPhotoTakenAt: DateTime.UtcNow,
            informalAcknowledged: true);
        record.SetIvrCodes(PinSplitService.HashCode("123456789012"), "123456", "789012");
        record.TryVerifySellerDispatchCode("123456");
        record.MarkInTransit(); // -> InTransit
        record.RecordOutboundDeliveryCallInitiated("CA-DELIVERY-001"); // -> RiderArrived

        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txn.Id)).ReturnsAsync(record);

        var service = BuildDeliveryService();

        var result = await service.VerifyDeliveryCodeAsync(new VerifyDeliveryCodeCommand(
            TransactionId: txn.Id,
            BuyerId: txn.BuyerId,
            Code: "789012",
            CompleteDeliveryOnMatch: true));

        Assert.True(result.IsSuccess, result.Error);
        Assert.True(result.Value!.IsMatch);
        Assert.Equal(DeliveryStatus.DeliveryConfirmed, record.Status);
        Assert.Equal(TransactionStatus.Delivered, txn.Status);
        Assert.True(txn.DeliveredAt.HasValue);
    }

    [Fact]
    public async Task SubmitInspectionPhotosAsync_WithinAndAfterGracePeriod()
    {
        var txn = CreateFundedTransaction(timelineDays: 1);
        txn.MarkInProgress();
        txn.MarkDelivered();

        var record = new DeliveryRecord(txn.Id, txn.Amount);
        record.SubmitDispatch(
            DispatchType.FormalCourier,
            string.Empty,
            string.Empty,
            pickupStationName: "Lekki Branch",
            pickupStationAddress: null,
            formalCourierName: "GIG Logistics",
            formalCourierTrackingCode: "GIG-554433",
            deliveryPin: string.Empty,
            handoffPhotoUrl: "https://cdn.payguard.com/handoff.jpg",
            handoffPhotoTakenAt: DateTime.UtcNow,
            informalAcknowledged: false,
            formalCourierDeliveryType: "Pickup");
        record.ConfirmFormalCourierDelivery(); // -> DeliveryConfirmed

        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txn.Id)).ReturnsAsync(record);

        var service = BuildDeliveryService();

        var withinWindow = await service.SubmitInspectionPhotosAsync(new SubmitInspectionPhotosCommand(
            TransactionId: txn.Id,
            BuyerId: txn.BuyerId,
            BeforeOpeningPhotoUrl: "https://cdn.payguard.com/before-open.jpg",
            AfterOpeningPhotoUrl: "https://cdn.payguard.com/after-open.jpg",
            Agreed: true));

        Assert.True(withinWindow.IsSuccess, withinWindow.Error);
        Assert.Equal("https://cdn.payguard.com/before-open.jpg", record.BeforeOpeningPhotoUrl);
        Assert.Equal("https://cdn.payguard.com/after-open.jpg", record.AfterOpeningPhotoUrl);
        Assert.True(record.InspectionNoticeAgreed);

        // Backdate DeliveredAt past Math.Max(1, TimelineDays) = 1 day (24h minimum)
        typeof(Transaction)
            .GetProperty(nameof(Transaction.DeliveredAt))!
            .SetValue(txn, DateTime.UtcNow.AddDays(-2));

        var afterExpiry = await service.SubmitInspectionPhotosAsync(new SubmitInspectionPhotosCommand(
            TransactionId: txn.Id,
            BuyerId: txn.BuyerId,
            BeforeOpeningPhotoUrl: "https://cdn.payguard.com/late-before.jpg",
            AfterOpeningPhotoUrl: null,
            Agreed: true));

        Assert.True(afterExpiry.IsFailure);
        Assert.Contains("grace period has expired", afterExpiry.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ReleaseFundsAsync_ByBuyerWhileDelivered_SucceedsBeforeCountdownExpiry()
    {
        var txn = CreateFundedTransaction(timelineDays: 5);
        txn.MarkInProgress();
        txn.MarkDelivered();

        _repository.Setup(r => r.GetByIdAsync(txn.Id)).ReturnsAsync(txn);

        var escrowService = BuildEscrowService();

        var result = await escrowService.ReleaseFundsAsync(
            new ReleaseFundsCommand(txn.Id, txn.BuyerId, "BUYER-RELEASE-001"));

        Assert.True(result.IsSuccess, result.Error);
        _settlementService.Verify(x => x.InitiateSellerPayoutAsync(
            txn.SellerId, txn.Id, txn.Amount * 100m, txn.Currency, txn.Reference), Times.Once);
        _eventBus.Verify(e => e.PublishAsync(
            It.Is<TransactionEventMessage>(m => m.EventType == "released"),
            It.IsAny<CancellationToken>()), Times.Once);
    }
}

