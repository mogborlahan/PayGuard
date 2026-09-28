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
/// Regression tests for the fixed test codes used when the Mock IVR gateway is active:
/// the legacy 6-digit PIN is 111111 and the IVR split codes are 111111 (seller) / 111111
/// (buyer), so a full end-to-end delivery flow can be exercised with a known code in
/// development/testing. Real providers (Twilio/AfricaTalking) keep random codes.
/// </summary>
public class DeliveryServiceFixedTestCodesTests
{
    private readonly Mock<EscrowRepository> _repository;
    private readonly Mock<NotificationService> _notificationService;
    private readonly IvrRateLimiter _rateLimiter;
    private readonly MockIvrGateway _ivrGateway;
    private readonly Mock<IvrRecordingService> _recordingService;
    private readonly DeliveryService _deliveryService;

    public DeliveryServiceFixedTestCodesTests()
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

        // Mock gateway active + Delivery:UseFixedTestCodes=true → fixed test codes
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Delivery:UseFixedTestCodes"] = "true",
            })
            .Build();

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

    /// <summary>Builds a funded transaction with no delivery record yet.</summary>
    private static (Guid TxnId, Guid BuyerId, Guid SellerId, Transaction Txn) FundedFixture()
    {
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var txn = new Transaction(buyerId, sellerId, 50_000m, "NGN", "Fixed test code check", 7);
        txn.MarkFunded();
        return (txn.Id, buyerId, sellerId, txn);
    }

    [Fact]
    public async Task SubmitDispatchAsync_InMockMode_GeneratesFixedTestCodes()
    {
        var (txnId, _, sellerId, txn) = FundedFixture();
        DeliveryRecord? saved = null;
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync((DeliveryRecord?)null);
        _repository.Setup(r => r.AddDeliveryRecordAsync(It.IsAny<DeliveryRecord>()))
            .Callback<DeliveryRecord>(r => saved = r)
            .Returns(Task.CompletedTask);
        _repository.Setup(r => r.UpsertRiderReputationAsync(It.IsAny<RiderReputation>()))
            .Returns(Task.CompletedTask);
        _repository.Setup(r => r.UpdateAsync(txn)).Returns(Task.CompletedTask);

        var result = await _deliveryService.SubmitDispatchAsync(new SubmitDispatchCommand(
            TransactionId: txnId,
            SellerId: sellerId,
            DispatchType: "InformalRider",
            RiderOrBusName: "Bike Rider",
            RiderOrBusPhone: "08012345678",
            PickupStationName: null,
            PickupStationAddress: null,
            FormalCourierName: null,
            FormalCourierTrackingCode: null,
            HandoffPhotoUrl: "https://cdn.payguard.com/handoff-1.jpg",
            HandoffPhotoTakenAt: DateTime.UtcNow,
            InformalAcknowledged: true));

        Assert.True(result.IsSuccess, result.Error);

        // Legacy 6-digit PIN fixed at 111111 in mock mode
        Assert.NotNull(saved);
        Assert.Equal("111111", saved!.DeliveryPin);

        // IVR split codes fixed at 111111 / 111111 in mock mode.
        //
        // DD-T27 changed what the *seller* is echoed back. This used to assert that
        // submit-dispatch returned both halves ("echoed to the caller"), which is precisely the
        // leak that task closed: the seller is entitled to their own half and no other, and
        // until now the projection sent both and relied on the client to display one. The
        // persisted halves are unchanged and are asserted below — the split code is still
        // stored intact, it is just no longer handed to the wrong party.
        Assert.Equal("111111", result.Value!.SellerPin);
        Assert.Null(result.Value!.BuyerPin);
        Assert.Equal("111111", saved.SellerPin);
        Assert.Equal("111111", saved.BuyerPin);

        // The full 12-digit code is still hashed, never stored in plaintext
        Assert.NotNull(saved.FullCodeHash);
        Assert.Equal(PinSplitService.HashCode("111111111111"), saved.FullCodeHash);

        // 6+6 split regression — both fixed halves are exactly 6 digits and the
        // stored hash covers the full 12-digit code (111111 + 111111)
        Assert.Equal(6, result.Value!.SellerPin!.Length);
        Assert.Equal(6, saved!.SellerPin!.Length);
        Assert.Equal(6, saved.BuyerPin!.Length);
        Assert.Equal(12, (saved.SellerPin + saved.BuyerPin).Length);
        Assert.Equal(64, saved.FullCodeHash!.Length);
    }

    [Fact]
    public async Task TriggerDispatchCallAsync_InMockMode_ReturnsFixedSellerPinAndSetsMockExpectedPin()
    {
        // The full walk: submit dispatch (fixed codes) → seller triggers the handoff
        // call → the mock gateway expects the fixed seller code (111111), which the
        // seller "enters" via the app. This is the known-code contract a full test relies on.
        var (txnId, _, sellerId, txn) = FundedFixture();
        var record = new DeliveryRecord(txnId, 50_000m);
        record.SubmitDispatch(
            DispatchType.InformalRider,
            "Bike Rider",
            "08012345678",
            pickupStationName: null,
            pickupStationAddress: null,
            formalCourierName: null,
            formalCourierTrackingCode: null,
            deliveryPin: "111111",
            handoffPhotoUrl: "https://cdn.payguard.com/handoff-1.jpg",
            handoffPhotoTakenAt: DateTime.UtcNow,
            informalAcknowledged: true);
        record.SetIvrCodes(PinSplitService.HashCode("111111111111"), "111111", "111111"); // DispatchPinIssued

        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);
        _repository.Setup(r => r.UpdateDeliveryRecordAsync(record)).Returns(Task.CompletedTask);
        _repository.Setup(r => r.AddIvrCallLogAsync(It.IsAny<IvrCallLog>())).Returns(Task.CompletedTask);
        _repository.Setup(r => r.AddTelephonyCostLogAsync(It.IsAny<TelephonyCostLog>())).Returns(Task.CompletedTask);
        _repository.Setup(r => r.UpdateRateLimitCounterAsync(It.IsAny<IvrRateLimitCounter>())).Returns(Task.CompletedTask);

        var call = await _deliveryService.TriggerDispatchCallAsync(new TriggerDispatchCallCommand(txnId, sellerId));
        Assert.True(call.IsSuccess, call.Error);

        // Seller code surfaced to the caller is the fixed 111111 in mock mode
        Assert.Equal("111111", call.Value!.SellerPin);

        // Mock gateway expects the same fixed code for the placed call — so entering
        // 111111 via the mock DTMF endpoint verifies and moves the delivery to InTransit
        Assert.True(MockIvrGateway.GetCallState(call.Value.CallSid) is { } state
            && state.ExpectedPin == "111111");

        // Legacy 6-digit PIN fixed at 111111 — the confirm endpoint accepts it as fallback
        Assert.Equal("111111", record.DeliveryPin);
    }
}
