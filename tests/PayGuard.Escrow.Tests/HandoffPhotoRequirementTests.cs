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
/// DD-T29: a handoff photo is required for every dispatch type, including FormalCourier.
///
/// The exemption that this file closes was the reason a courier dispatch could be filed with no
/// photo at all. A courier tracking number proves a parcel moved between sorting hubs; it says
/// nothing about whether the buyer who stands at the door is holding the item that was sold. So
/// the exemption did not merely relax a field, it made "this buyer received this item" the only
/// claim in the record that nothing independent could contradict.
///
/// The tracking-code requirement for FormalCourier is deliberately untouched: the photo answers
/// "did the right item reach the buyer", the tracking code answers "can the movement be traced".
/// DD-T29 makes the first universal and leaves the second exactly as strict as it was.
/// </summary>
public class HandoffPhotoRequirementTests
{
    private readonly Mock<EscrowRepository> _repository;
    private readonly Mock<NotificationService> _notificationService;
    private readonly DeliveryService _deliveryService;

    public HandoffPhotoRequirementTests()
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

        var rateLimiter = new IvrRateLimiter(_repository.Object, Mock.Of<ILogger<IvrRateLimiter>>());
        var ivrGateway = new MockIvrGateway(Mock.Of<ILogger<MockIvrGateway>>());
        var recordingService = new Mock<IvrRecordingService>(
            Mock.Of<IObjectStorageService>(),
            Mock.Of<IHttpClientFactory>(),
            Mock.Of<ILogger<IvrRecordingService>>());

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
            ivrGateway,
            rateLimiter,
            recordingService.Object,
            config,
            Mock.Of<ILogger<DeliveryService>>());
    }

    /// <summary>
    /// A funded transaction with no delivery record. The amount is deliberately below the
    /// high-value threshold so that FormalCourier is a legal choice: the threshold only forces
    /// courier on high-value amounts, it does not reserve courier for them.
    /// </summary>
    private (Guid TxnId, Guid SellerId, Transaction Txn) FundedFixture()
    {
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var txn = new Transaction(buyerId, sellerId, 50_000m, "NGN", "Handoff photo check", 3);
        txn.MarkFunded();
        return (txn.Id, sellerId, txn);
    }

    private static SubmitDispatchCommand CourierCommand(Guid txnId, Guid sellerId, string? photoUrl) =>
        new(
            TransactionId: txnId,
            SellerId: sellerId,
            DispatchType: "FormalCourier",
            RiderOrBusName: "DHL Courier",
            RiderOrBusPhone: "08012345678",
            PickupStationName: null,
            PickupStationAddress: null,
            FormalCourierName: "DHL",
            FormalCourierTrackingCode: "DHL-TRACK-9931",
            HandoffPhotoUrl: photoUrl,
            HandoffPhotoTakenAt: DateTime.UtcNow,
            InformalAcknowledged: false);

    private void WireSuccessfulSave(Guid txnId, Transaction txn)
    {
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync((DeliveryRecord?)null);
        _repository.Setup(r => r.AddDeliveryRecordAsync(It.IsAny<DeliveryRecord>())).Returns(Task.CompletedTask);
        _repository.Setup(r => r.UpsertRiderReputationAsync(It.IsAny<RiderReputation>())).Returns(Task.CompletedTask);
        _repository.Setup(r => r.UpdateAsync(txn)).Returns(Task.CompletedTask);
    }

    // ── The exemption that DD-T29 removes ─────────────────────────────

    [Fact]
    public async Task SubmitDispatchAsync_FormalCourier_WithoutPhoto_IsRejected()
    {
        var (txnId, sellerId, txn) = FundedFixture();
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync((DeliveryRecord?)null);

        var result = await _deliveryService.SubmitDispatchAsync(CourierCommand(txnId, sellerId, photoUrl: null));

        Assert.True(result.IsFailure);
        Assert.Contains("Handoff photo", result.Error!, StringComparison.OrdinalIgnoreCase);

        // Nothing may be persisted for a rejected dispatch.
        _repository.Verify(r => r.AddDeliveryRecordAsync(It.IsAny<DeliveryRecord>()), Times.Never);
    }

    [Fact]
    public async Task SubmitDispatchAsync_FormalCourier_WithBlankPhoto_IsRejected()
    {
        // Whitespace is not a photo. A string that survives a naive IsNullOrEmpty check but
        // stores nothing is the same hole as a missing value, so it has to fail identically.
        var (txnId, sellerId, txn) = FundedFixture();
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync((DeliveryRecord?)null);

        var result = await _deliveryService.SubmitDispatchAsync(CourierCommand(txnId, sellerId, photoUrl: "   "));

        Assert.True(result.IsFailure);
        _repository.Verify(r => r.AddDeliveryRecordAsync(It.IsAny<DeliveryRecord>()), Times.Never);
    }

    [Fact]
    public void SubmitDispatch_FormalCourier_WithoutPhoto_Throws()
    {
        // The domain guard is the one that holds if a future caller reaches the aggregate
        // directly and bypasses the service.
        var record = new DeliveryRecord(Guid.NewGuid(), 50_000m);

        var ex = Assert.Throws<ArgumentException>(() => record.SubmitDispatch(
            DispatchType.FormalCourier,
            "DHL Courier",
            "08012345678",
            pickupStationName: null,
            pickupStationAddress: null,
            formalCourierName: "DHL",
            formalCourierTrackingCode: "DHL-TRACK-9931",
            deliveryPin: "111111",
            handoffPhotoUrl: null,
            handoffPhotoTakenAt: DateTime.UtcNow,
            informalAcknowledged: false));

        Assert.Contains("Handoff photo", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    // ── FormalCourier with a photo must still work ────────────────────

    [Fact]
    public async Task SubmitDispatchAsync_FormalCourier_WithPhoto_Succeeds()
    {
        var (txnId, sellerId, txn) = FundedFixture();
        WireSuccessfulSave(txnId, txn);
        DeliveryRecord? saved = null;
        _repository.Setup(r => r.AddDeliveryRecordAsync(It.IsAny<DeliveryRecord>()))
            .Callback<DeliveryRecord>(r => saved = r)
            .Returns(Task.CompletedTask);

        var result = await _deliveryService.SubmitDispatchAsync(
            CourierCommand(txnId, sellerId, "https://cdn.payguard.com/handoff-courier.jpg"));

        Assert.True(result.IsSuccess, result.Error);
        Assert.NotNull(saved);
        Assert.Equal(DispatchType.FormalCourier, saved!.DispatchType);
        Assert.Equal("https://cdn.payguard.com/handoff-courier.jpg", saved.HandoffPhotoUrl);

        // The tracking code is still recorded: the photo proves the handoff, the tracking code
        // proves the movement, and DD-T29 removed only the photo exemption.
        Assert.Equal("DHL-TRACK-9931", saved.FormalCourierTrackingCode);
    }

    // ── The tracking-code rule that DD-T29 must not disturb ───────────

    [Fact]
    public async Task SubmitDispatchAsync_FormalCourier_WithPhotoButNoTrackingCode_IsStillRejected()
    {
        var (txnId, sellerId, txn) = FundedFixture();
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync((DeliveryRecord?)null);

        var command = CourierCommand(txnId, sellerId, "https://cdn.payguard.com/handoff-courier.jpg") with
        {
            FormalCourierTrackingCode = null
        };

        var result = await _deliveryService.SubmitDispatchAsync(command);

        Assert.True(result.IsFailure);
        Assert.Contains("Tracking code", result.Error!, StringComparison.OrdinalIgnoreCase);
        _repository.Verify(r => r.AddDeliveryRecordAsync(It.IsAny<DeliveryRecord>()), Times.Never);
    }

    // ── The informal and bus-park behaviour must be unchanged ─────────

    [Theory]
    [InlineData("InformalRider")]
    [InlineData("BusPark")]
    public async Task SubmitDispatchAsync_InformalAndBus_WithoutPhoto_AreStillRejected(string dispatchType)
    {
        var (txnId, sellerId, txn) = FundedFixture();
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync((DeliveryRecord?)null);

        var command = new SubmitDispatchCommand(
            TransactionId: txnId,
            SellerId: sellerId,
            DispatchType: dispatchType,
            RiderOrBusName: "Bike Rider",
            RiderOrBusPhone: "08012345678",
            PickupStationName: null,
            PickupStationAddress: null,
            FormalCourierName: null,
            FormalCourierTrackingCode: null,
            HandoffPhotoUrl: null,
            HandoffPhotoTakenAt: DateTime.UtcNow,
            InformalAcknowledged: true);

        var result = await _deliveryService.SubmitDispatchAsync(command);

        Assert.True(result.IsFailure);
        Assert.Contains("Handoff photo", result.Error!, StringComparison.OrdinalIgnoreCase);
    }
}
