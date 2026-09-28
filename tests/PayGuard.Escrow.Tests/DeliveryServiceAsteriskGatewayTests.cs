using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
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
/// Integration tests between <see cref="DeliveryService"/> and the self-hosted
/// <see cref="AsteriskIvrGateway"/>: the dispatch leg must announce the SELLER's first-6 half
/// and the rider-arrival leg the BUYER's last-6 half, and telephony-cost logging must
/// attribute calls to the "asterisk" provider.
/// </summary>
public class DeliveryServiceAsteriskGatewayTests
{
    private readonly string _spoolDir;
    private readonly Mock<EscrowRepository> _repository;
    private readonly Mock<NotificationService> _notificationService;
    private readonly IvrRateLimiter _rateLimiter;
    private readonly AsteriskIvrGateway _ivrGateway;
    private readonly Mock<IvrRecordingService> _recordingService;
    private readonly DeliveryService _deliveryService;
    private readonly List<TelephonyCostLog> _costLogs = new();

    public DeliveryServiceAsteriskGatewayTests()
    {
        _spoolDir = Path.Combine(Path.GetTempPath(), "pg-asterisk-ds-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_spoolDir);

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

        _rateLimiter = new IvrRateLimiter(_repository.Object, NullLogger<IvrRateLimiter>.Instance);
        _ivrGateway = new AsteriskIvrGateway(
            NullLogger<AsteriskIvrGateway>.Instance,
            _spoolDir,
            defaultEndpoint: "rider-phone");

        _recordingService = new Mock<IvrRecordingService>(
            Mock.Of<IObjectStorageService>(),
            Mock.Of<IHttpClientFactory>(),
            Mock.Of<ILogger<IvrRecordingService>>());

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>())
            .Build();

        _deliveryService = new DeliveryService(
            _repository.Object,
            _notificationService.Object,
            new PinSplitService(),
            _ivrGateway,
            _rateLimiter,
            _recordingService.Object,
            config,
            NullLogger<DeliveryService>.Instance);
    }

    private static (Guid TxnId, Guid BuyerId, Guid SellerId, Transaction Txn) FundedFixture()
    {
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var txn = new Transaction(buyerId, sellerId, 50_000m, "NGN", "Asterisk gateway leg check", 7);
        txn.MarkFunded();
        return (txn.Id, buyerId, sellerId, txn);
    }

    /// <summary>Dispatch leg must announce the SELLER's first-6 half (111111).</summary>
    [Fact]
    public async Task TriggerDispatchCallAsync_QueuesCallFileAnnouncing_SellerHalf()
    {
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
        // Split 12-digit code 111111|222222 → seller first-6 = 111111, buyer last-6 = 222222
        record.SetIvrCodes(PinSplitService.HashCode("111111222222"), "111111", "222222"); // DispatchPinIssued

        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);
        _repository.Setup(r => r.UpdateDeliveryRecordAsync(record)).Returns(Task.CompletedTask);
        _repository.Setup(r => r.AddIvrCallLogAsync(It.IsAny<IvrCallLog>())).Returns(Task.CompletedTask);
        _repository.Setup(r => r.AddTelephonyCostLogAsync(It.IsAny<TelephonyCostLog>()))
            .Callback<TelephonyCostLog>(_costLogs.Add)
            .Returns(Task.CompletedTask);
        _repository.Setup(r => r.UpdateRateLimitCounterAsync(It.IsAny<IvrRateLimitCounter>())).Returns(Task.CompletedTask);

        var call = await _deliveryService.TriggerDispatchCallAsync(new TriggerDispatchCallCommand(txnId, sellerId));
        Assert.True(call.IsSuccess, call.Error);

        // The .call file announces the SELLER half (first 6), never the buyer half
        var callFile = File.ReadAllText(Directory.GetFiles(_spoolDir, "*.call").Single());
        Assert.Contains("Set: ANNOUNCED_CODE=111111", callFile);
        Assert.DoesNotContain("222222", callFile);

        // Cost logging attributes the call to the asterisk provider
        var costLog = Assert.Single(_costLogs);
        Assert.Equal("asterisk", costLog.Provider);
        Assert.Equal(IvrCallLeg.Dispatch, costLog.Leg);
    }

    /// <summary>
    /// The buyer's "Rider is Here" tap must place no call at all, and the inbound leg must record
    /// itself as inbound on the delivery log.
    /// </summary>
    /// <remarks>
    /// This used to assert that the rider-arrival leg spooled a <c>.call</c> file announcing the
    /// BUYER's last-6 half (222222). That outbound call is what DEC-6 removed: it proved only that
    /// the number was reachable, and it read the buyer's half aloud to whoever answered the rider's
    /// phone. The buyer half is now announced by the inbound dialplan context
    /// (<c>[inbound-delivery-handoff]</c>), which is not driven from this service and so cannot be
    /// asserted here — the assertion is instead that nothing is dialled and the evidence row says
    /// "inbound", which is what a later dispute reads back.
    /// </remarks>
    [Fact]
    public async Task ArmInboundDeliveryCall_SpoolsNoCallFile_AndTheInboundLegIsLoggedAsInbound()
    {
        var (txnId, buyerId, _, txn) = FundedFixture();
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
        record.SetIvrCodes(PinSplitService.HashCode("111111222222"), "111111", "222222"); // DispatchPinIssued
        // Walk the two-step path to InTransit (rider-arrival requires the item in transit)
        record.RecordDispatchCallInitiated("TEST_SID");
        Assert.True(record.TryVerifyDispatchDtmf("111111")); // → DispatchConfirmed
        record.MarkInTransit();                               // → InTransit

        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);
        _repository.Setup(r => r.GetDeliveriesAwaitingInboundCallAsync())
            .ReturnsAsync(new List<DeliveryRecord> { record });
        _repository.Setup(r => r.UpdateDeliveryRecordAsync(record)).Returns(Task.CompletedTask);
        _repository.Setup(r => r.AddIvrCallLogAsync(It.IsAny<IvrCallLog>())).Returns(Task.CompletedTask);
        _repository.Setup(r => r.AddTelephonyCostLogAsync(It.IsAny<TelephonyCostLog>()))
            .Callback<TelephonyCostLog>(_costLogs.Add)
            .Returns(Task.CompletedTask);
        _repository.Setup(r => r.UpdateRateLimitCounterAsync(It.IsAny<IvrRateLimitCounter>())).Returns(Task.CompletedTask);

        var arm = await _deliveryService.ArmInboundDeliveryCallAsync(new ArmInboundDeliveryCallCommand(txnId, buyerId));
        Assert.True(arm.IsSuccess, arm.Error);

        // Nothing dialled: no spool file, and no telephony spend for a tap that makes no call.
        Assert.Empty(Directory.GetFiles(_spoolDir, "*.call"));
        Assert.Empty(_costLogs);

        var bound = await _deliveryService.HandleInboundRiderCallAsync(
            new HandleInboundRiderCallCommand("INBOUND_SID", "08012345678"));
        Assert.True(bound.Accepted);

        // The inbound call is the evidence row, attributed to the delivery leg and marked inbound.
        _repository.Verify(r => r.AddIvrCallLogAsync(It.Is<IvrCallLog>(l =>
            l.Leg == IvrCallLeg.Delivery &&
            l.Direction == IvrCallDirection.Inbound &&
            l.ProviderCallSid == "INBOUND_SID")), Times.Once);

        // A call we did not place also costs us nothing: the rider paid.
        Assert.Empty(_costLogs);
    }
}
