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

namespace PayGuard.Escrow.Tests;

/// <summary>
/// Service-level tests for the "Rider is Here" (rider-arrival) orchestration:
/// rate-limit gating, the outbound call to the rider announcing the buyer's
/// delivery code, the RiderArrived transition, the buyer notification, and the
/// soft "re-announce" re-call (same code, no state change).
/// Domain-level DeliveryRecord behavior is covered by DeliveryRecordRiderArrivalTests.
/// </summary>
public class DeliveryServiceRiderArrivalTests
{
    private readonly Mock<EscrowRepository> _repository;
    private readonly Mock<NotificationService> _notificationService;
    private readonly IvrRateLimiter _rateLimiter;
    private readonly MockIvrGateway _ivrGateway;
    private readonly Mock<IvrRecordingService> _recordingService;
    private readonly DeliveryService _deliveryService;

    public DeliveryServiceRiderArrivalTests()
    {
        var escrowOptions = new DbContextOptionsBuilder<EscrowDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        var escrowCtx = new EscrowDbContext(escrowOptions);
        _repository = new Mock<EscrowRepository>(escrowCtx);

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

        // IvrRateLimiter methods are non-virtual so it is used for real; its repository
        // is the mocked EscrowRepository, whose GetRateLimitCounterAsync returns null by
        // default (no counters → calls allowed).
        _rateLimiter = new IvrRateLimiter(
            _repository.Object,
            Mock.Of<ILogger<IvrRateLimiter>>());

        _ivrGateway = new MockIvrGateway(Mock.Of<ILogger<MockIvrGateway>>());

        _recordingService = new Mock<IvrRecordingService>(
            Mock.Of<IObjectStorageService>(),
            Mock.Of<IHttpClientFactory>(),
            Mock.Of<ILogger<IvrRecordingService>>());

        // Fixed test codes are NOT enabled here (flag off) — these tests exercise the
        // real behavior; only the explicit Delivery:UseFixedTestCodes=true + mock gateway
        // combination switches to the fixed 1111/1111/111111 codes (see DeliveryServiceFixedTestCodesTests).
        var config = new ConfigurationBuilder().Build();

        _deliveryService = new DeliveryService(
            _repository.Object,
            _notificationService.Object,
            new PinSplitService(),
            _ivrGateway,
            _rateLimiter,
            _recordingService.Object,
            config,
            Mock.Of<ILogger<DeliveryService>>());
    }

    /// <summary>Builds a funded transaction with a delivery record already InTransit.</summary>
    private static (Guid TxnId, Guid BuyerId, Guid SellerId, Transaction Txn, DeliveryRecord Record) InTransitFixture()
    {
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var txn = new Transaction(buyerId, sellerId, 50_000m, "NGN", "Rider arrival test", 7);
        txn.MarkFunded();
        txn.MarkInProgress();

        var record = new DeliveryRecord(txn.Id, 50_000m);
        record.SubmitDispatch(
            DispatchType.InformalRider,
            "Bike Rider",
            "08012345678",
            pickupStationName: null,
            pickupStationAddress: null,
            formalCourierName: null,
            formalCourierTrackingCode: null,
            deliveryPin: "123456",
            handoffPhotoUrl: "https://cdn.payguard.com/handoff-1.jpg",
            handoffPhotoTakenAt: DateTime.UtcNow,
            informalAcknowledged: true);
        record.SetIvrCodes(fullCodeHash: "abc123hash", sellerPin: "123456", buyerPin: "789012");
        record.RecordDispatchCallInitiated("call-dispatch-1");
        record.TryVerifyDispatchDtmf("123456"); // → DispatchConfirmed
        record.MarkInTransit();                 // → InTransit

        return (txn.Id, buyerId, sellerId, txn, record);
    }

    [Fact]
    public async Task RiderIsHereAsync_WhenInTransit_PlacesCallAndMovesToRiderArrived()
    {
        var (txnId, buyerId, _, txn, record) = InTransitFixture();
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);

        var result = await _deliveryService.RiderIsHereAsync(new RiderIsHereCommand(txnId, buyerId));

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(DeliveryStatus.RiderArrived, record.Status);
        Assert.NotNull(record.DeliveryCallSid);
        Assert.Equal(result.Value!.CallSid, record.DeliveryCallSid);

        // Outbound call placed to the rider announcing the buyer's code
        Assert.Equal("08012345678", result.Value.RiderPhone);

        // Telephony cost logged + rate-limit counter recorded (RecordCallAsync is invoked
        // against the real limiter with the mocked repository — no mock verification needed)
        _repository.Verify(r => r.AddTelephonyCostLogAsync(It.IsAny<TelephonyCostLog>()), Times.Once);
        _repository.Verify(r => r.UpdateRateLimitCounterAsync(It.IsAny<IvrRateLimitCounter>()), Times.AtLeastOnce);

        // Buyer notified that the rider has been called with their code
        _notificationService.Verify(n => n.SendAsync(
            It.Is<SendNotificationCommand>(c => c.UserId == buyerId && c.Type == "delivery.rider_arrived")),
            Times.Once);
    }

    [Fact]
    public async Task RiderIsHereAsync_WhenNotTheBuyer_ReturnsFailure()
    {
        var (txnId, _, _, txn, record) = InTransitFixture();
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);

        var result = await _deliveryService.RiderIsHereAsync(new RiderIsHereCommand(txnId, Guid.NewGuid()));

        Assert.True(result.IsFailure);
        Assert.Contains("Only the buyer", result.Error);
        Assert.Equal(DeliveryStatus.InTransit, record.Status); // untouched
    }

    [Fact]
    public async Task RiderIsHereAsync_WhenNotInTransit_ReturnsFailure()
    {
        var (txnId, buyerId, _, txn, _) = InTransitFixture();
        // Fresh record still in AwaitingDispatch — not in transit
        var record = new DeliveryRecord(txnId, 50_000m);
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);

        var result = await _deliveryService.RiderIsHereAsync(new RiderIsHereCommand(txnId, buyerId));

        Assert.True(result.IsFailure);
        Assert.Contains("in transit", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RiderIsHereAsync_WhenRateLimited_ReturnsFailureWithoutCall()
    {
        var (txnId, buyerId, _, txn, record) = InTransitFixture();
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);

        // Per-minute counter with >= 5 mismatches trips the rate limiter
        // (IsMismatchRateExcessive: PerMinute → MismatchCount >= 5).
        var throttle = new IvrRateLimitCounter(DateTime.UtcNow, IvrRateLimitWindow.PerMinute);
        for (var i = 0; i < 5; i++) throttle.IncrementMismatch();
        _repository.Setup(r => r.GetRateLimitCounterAsync(
                It.IsAny<DateTime>(), IvrRateLimitWindow.PerMinute))
            .ReturnsAsync(throttle);

        var result = await _deliveryService.RiderIsHereAsync(new RiderIsHereCommand(txnId, buyerId));

        Assert.True(result.IsFailure);
        Assert.Contains("capacity", result.Error);
        Assert.Equal(DeliveryStatus.InTransit, record.Status); // untouched — no call placed
    }

    [Fact]
    public async Task ReAnnounceRiderCodeAsync_WhenRiderArrived_RePlacesCallAndStaysRiderArrived()
    {
        var (txnId, buyerId, _, txn, record) = InTransitFixture();
        record.RecordRiderArrival("call-arrival-1"); // → RiderArrived (already called once)
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);

        var result = await _deliveryService.ReAnnounceRiderCodeAsync(new ReAnnounceRiderCodeCommand(txnId, buyerId));

        Assert.True(result.IsSuccess, result.Error);
        // State does NOT change on re-announce — same code, soft re-call
        Assert.Equal(DeliveryStatus.RiderArrived, record.Status);
        Assert.NotNull(record.DeliveryCallSid);
        Assert.Equal(result.Value!.CallSid, record.DeliveryCallSid);
        Assert.NotEqual("call-arrival-1", record.DeliveryCallSid); // new call SID

        _notificationService.Verify(n => n.SendAsync(
            It.Is<SendNotificationCommand>(c => c.Type == "delivery.rider_code_reannounced")),
            Times.Once);
    }

    [Fact]
    public async Task ReAnnounceRiderCodeAsync_WhenNotYetArrived_ReturnsFailure()
    {
        var (txnId, buyerId, _, txn, record) = InTransitFixture(); // still InTransit — never acknowledged
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);

        var result = await _deliveryService.ReAnnounceRiderCodeAsync(new ReAnnounceRiderCodeCommand(txnId, buyerId));

        Assert.True(result.IsFailure);
        Assert.Contains("must have arrived", result.Error);
        Assert.Equal(DeliveryStatus.InTransit, record.Status);
    }
}
