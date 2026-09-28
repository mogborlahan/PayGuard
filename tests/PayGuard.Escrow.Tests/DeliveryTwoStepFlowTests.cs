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
/// Tests the two-step delivery flow:
///   - Dispatch leg: verifying the seller's 6-digit code moves the delivery to
///     DispatchConfirmed ONLY; the explicit "Dispatch" action (ConfirmDispatchAsync)
///     is what moves the item to InTransit.
///   - Delivery leg: verifying the buyer's 6-digit code moves the delivery to
///     DeliveryConfirmed ONLY; the explicit "Package Received" action
///     (ConfirmDeliveryByPinAsync) is what marks the transaction Delivered.
/// This guarantees a correct code alone never ships an item or releases funds.
/// </summary>
public class DeliveryTwoStepFlowTests
{
    private readonly Mock<EscrowRepository> _repository;
    private readonly Mock<NotificationService> _notificationService;
    private readonly IvrRateLimiter _rateLimiter;
    private readonly MockIvrGateway _ivrGateway;
    private readonly Mock<IvrRecordingService> _recordingService;
    private readonly DeliveryService _deliveryService;

    public DeliveryTwoStepFlowTests()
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

        _rateLimiter = new IvrRateLimiter(
            _repository.Object,
            Mock.Of<ILogger<IvrRateLimiter>>());

        _ivrGateway = new MockIvrGateway(Mock.Of<ILogger<MockIvrGateway>>());

        _recordingService = new Mock<IvrRecordingService>(
            Mock.Of<IObjectStorageService>(),
            Mock.Of<IHttpClientFactory>(),
            Mock.Of<ILogger<IvrRecordingService>>());

        // Fixed test codes off — real behavior under test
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

    /// <summary>Builds a funded transaction plus a delivery record in DispatchCallInProgress.</summary>
    private static (Guid TxnId, Guid BuyerId, Guid SellerId, Transaction Txn, DeliveryRecord Record) DispatchCallFixture()
    {
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var txn = new Transaction(buyerId, sellerId, 50_000m, "NGN", "Two-step dispatch test", 7);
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
        record.RecordDispatchCallInitiated("call-dispatch-1"); // → DispatchCallInProgress

        return (txn.Id, buyerId, sellerId, txn, record);
    }

    /// <summary>Builds a transaction + delivery already InTransit (used for the delivery leg).</summary>
    private static (Guid TxnId, Guid BuyerId, Guid SellerId, Transaction Txn, DeliveryRecord Record) InTransitFixture()
    {
        var (txnId, buyerId, sellerId, txn, record) = DispatchCallFixture();
        record.TryVerifyDispatchDtmf("123456"); // → DispatchConfirmed
        record.MarkInTransit();                 // → InTransit
        return (txnId, buyerId, sellerId, txn, record);
    }

    // ── Dispatch leg ──────────────────────────────────────────────

    [Fact]
    public async Task VerifyDtmfAsync_DispatchMatch_StopsAtDispatchConfirmed()
    {
        var (txnId, _, sellerId, txn, record) = DispatchCallFixture();
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByCallSidAsync("call-dispatch-1")).ReturnsAsync(record);
        _repository.Setup(r => r.UpdateDeliveryRecordAsync(record)).Returns(Task.CompletedTask);
        _repository.Setup(r => r.GetIvrCallLogsByDeliveryAsync(record.Id)).ReturnsAsync(new List<IvrCallLog>());

        var result = await _deliveryService.VerifyDtmfAsync(new VerifyIvrDtmfCommand("call-dispatch-1", "123456", IsDispatchLeg: true));

        Assert.True(result.IsSuccess);
        Assert.True(result.Value!.IsMatch);
        // Two-step: code verified but the item is NOT in transit yet
        Assert.Equal(DeliveryStatus.DispatchConfirmed, record.Status);
        // No in-transit notification until the seller taps "Dispatch"
        _notificationService.Verify(n => n.SendAsync(It.IsAny<SendNotificationCommand>()), Times.Never);
    }

    [Fact]
    public async Task ConfirmDispatchAsync_WhenDispatchConfirmed_MovesToInTransit()
    {
        var (txnId, buyerId, sellerId, txn, record) = DispatchCallFixture();
        record.TryVerifyDispatchDtmf("123456"); // → DispatchConfirmed
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);
        _repository.Setup(r => r.UpdateDeliveryRecordAsync(record)).Returns(Task.CompletedTask);

        var result = await _deliveryService.ConfirmDispatchAsync(new ConfirmDispatchCommand(txnId, sellerId));

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(DeliveryStatus.InTransit, record.Status);
        // Buyer notified only now — after the explicit Dispatch confirmation
        _notificationService.Verify(n => n.SendAsync(
            It.Is<SendNotificationCommand>(c => c.UserId == buyerId && c.Type == "delivery.in_transit")),
            Times.Once);
    }

    [Fact]
    public async Task ConfirmDispatchAsync_WithoutPriorVerification_ReturnsFailure()
    {
        var (txnId, _, sellerId, txn, record) = DispatchCallFixture(); // still DispatchCallInProgress
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);

        var result = await _deliveryService.ConfirmDispatchAsync(new ConfirmDispatchCommand(txnId, sellerId));

        Assert.True(result.IsFailure);
        Assert.Contains("must be verified first", result.Error);
        Assert.Equal(DeliveryStatus.DispatchCallInProgress, record.Status); // untouched
    }

    [Fact]
    public async Task ConfirmDispatchAsync_WhenNotTheSeller_ReturnsFailure()
    {
        var (txnId, _, _, txn, record) = DispatchCallFixture();
        record.TryVerifyDispatchDtmf("123456");
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);

        var result = await _deliveryService.ConfirmDispatchAsync(new ConfirmDispatchCommand(txnId, Guid.NewGuid()));

        Assert.True(result.IsFailure);
        Assert.Contains("Only the seller", result.Error);
        Assert.Equal(DeliveryStatus.DispatchConfirmed, record.Status); // untouched
    }

    // ── Delivery leg ──────────────────────────────────────────────

    [Fact]
    public async Task VerifyDeliveryCodeAsync_WhenRiderArrived_StopsAtDeliveryConfirmed()
    {
        var (txnId, buyerId, _, txn, record) = InTransitFixture();
        record.ArmInboundDeliveryCall();            // -> DeliveryCallInProgress (rider-is-here tap)
        record.RecordRiderArrival("call-arrival-1"); // -> RiderArrived (ANI-bound inbound call) // → RiderArrived
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);
        _repository.Setup(r => r.UpdateDeliveryRecordAsync(record)).Returns(Task.CompletedTask);

        var result = await _deliveryService.VerifyDeliveryCodeAsync(new VerifyDeliveryCodeCommand(txnId, buyerId, "789012"));

        Assert.True(result.IsSuccess);
        Assert.True(result.Value!.IsMatch);
        // Two-step: code verified but the transaction is NOT Delivered yet
        Assert.Equal(DeliveryStatus.DeliveryConfirmed, record.Status);
        Assert.Equal(TransactionStatus.InProgress, txn.Status); // escrow still held
        _notificationService.Verify(n => n.SendAsync(It.IsAny<SendNotificationCommand>()), Times.Never);
    }

    [Fact]
    public async Task VerifyDeliveryCodeAsync_WhenWrongCode_ReturnsMismatch()
    {
        var (txnId, buyerId, _, txn, record) = InTransitFixture();
        record.ArmInboundDeliveryCall();            // -> DeliveryCallInProgress (rider-is-here tap)
        record.RecordRiderArrival("call-arrival-1"); // -> RiderArrived (ANI-bound inbound call)
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);
        _repository.Setup(r => r.UpdateDeliveryRecordAsync(record)).Returns(Task.CompletedTask);

        var result = await _deliveryService.VerifyDeliveryCodeAsync(new VerifyDeliveryCodeCommand(txnId, buyerId, "000000"));

        Assert.True(result.IsSuccess);
        Assert.False(result.Value!.IsMatch);
        Assert.Equal(DeliveryStatus.RiderArrived, record.Status); // stays for retry
        Assert.Equal(1, record.PinAttemptCount);
    }

    [Fact]
    public async Task VerifyDeliveryCodeAsync_BeforeRiderArrival_ReturnsFailure()
    {
        var (txnId, buyerId, _, txn, record) = InTransitFixture(); // still InTransit
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);

        var result = await _deliveryService.VerifyDeliveryCodeAsync(new VerifyDeliveryCodeCommand(txnId, buyerId, "789012"));

        Assert.True(result.IsFailure);
        Assert.Contains("rider must have arrived", result.Error);
        Assert.Equal(DeliveryStatus.InTransit, record.Status);
    }

    [Fact]
    public async Task ConfirmDeliveryByPinAsync_AfterCodeVerified_CompletesDelivery()
    {
        var (txnId, buyerId, sellerId, txn, record) = InTransitFixture();
        record.ArmInboundDeliveryCall();            // -> DeliveryCallInProgress (rider-is-here tap)
        record.RecordRiderArrival("call-arrival-1"); // -> RiderArrived (ANI-bound inbound call)
        record.TryConfirmDelivery("789012"); // two-step step 1 → DeliveryConfirmed
        Assert.Equal(DeliveryStatus.DeliveryConfirmed, record.Status);

        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);
        _repository.Setup(r => r.UpdateDeliveryRecordAsync(record)).Returns(Task.CompletedTask);
        _repository.Setup(r => r.UpdateAsync(txn)).Returns(Task.CompletedTask);

        // Two-step step 2 — "Package Received": no re-verification, completes the handoff
        var result = await _deliveryService.ConfirmDeliveryByPinAsync(new ConfirmDeliveryByPinCommand(txnId, buyerId, ""));

        Assert.True(result.IsSuccess, result.Error);
        Assert.Equal(TransactionStatus.Delivered, txn.Status);
        _notificationService.Verify(n => n.SendAsync(
            It.Is<SendNotificationCommand>(c => c.UserId == sellerId && c.Type == "delivery.confirmed")),
            Times.Once);
    }

    [Fact]
    public async Task ConfirmDeliveryByPinAsync_WhenCodeNotYetVerified_ReturnsFailure()
    {
        var (txnId, buyerId, _, txn, record) = InTransitFixture();
        record.ArmInboundDeliveryCall();            // -> DeliveryCallInProgress (rider-is-here tap)
        record.RecordRiderArrival("call-arrival-1"); // -> RiderArrived (ANI-bound inbound call) // RiderArrived — code NOT verified yet
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);

        // Without a code AND without prior verification the completion must be rejected.
        var result = await _deliveryService.ConfirmDeliveryByPinAsync(new ConfirmDeliveryByPinCommand(txnId, buyerId, ""));

        Assert.True(result.IsFailure);
        Assert.Equal(TransactionStatus.InProgress, txn.Status); // escrow untouched
    }
}
