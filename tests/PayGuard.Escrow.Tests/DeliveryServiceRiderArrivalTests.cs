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
/// Service-level tests for the inbound delivery-handoff leg (DEC-6): arming the leg from the
/// buyer's "Rider is Here" tap, and binding a rider-initiated inbound call by caller ID.
///
/// The shape of these tests is the point of the change. The buyer's tap used to place a call and
/// complete the handoff in one step, so "the tap succeeded" and "a rider is present" were the same
/// event. They are now separate, and the tests assert both halves: the tap arms and nothing else,
/// and only an ANI-matched call can complete it.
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

        // No delivery has completed a handoff unless a test says so. Without this default an
        // unstubbed loose mock returns a null list, and every rejection path NREs instead of
        // testing the rejection.
        _repository.Setup(r => r.GetRiderArrivedDeliveriesAsync())
            .ReturnsAsync(new List<DeliveryRecord>());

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

    // ── Arming the leg ──────────────────────────────────────────────────────────

    [Fact]
    public async Task ArmInboundDeliveryCall_WhenInTransit_ArmsTheLegAndPlacesNoCall()
    {
        var (txnId, buyerId, _, txn, record) = InTransitFixture();
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);

        var result = await _deliveryService.ArmInboundDeliveryCallAsync(new ArmInboundDeliveryCallCommand(txnId, buyerId));

        Assert.True(result.IsSuccess, result.Error);

        // Armed, not arrived. The buyer's tap is not evidence that a rider is present, so it must
        // not leave the record in a state where the code can be entered.
        Assert.Equal(DeliveryStatus.DeliveryCallInProgress, record.Status);
        Assert.NotEqual(DeliveryStatus.RiderArrived, record.Status);

        // No call was placed, so there is no call SID to record. A fabricated one here is exactly
        // what would let an unbound arrival look bound to the call log.
        Assert.Null(record.DeliveryCallSid);
        Assert.Equal(string.Empty, result.Value!.CallSid);

        // The rider's number is returned so the buyer can read it out to them.
        Assert.Equal("08012345678", result.Value.RiderPhone);

        // Nothing dialled ⇒ nothing to bill and no rate-limit consumption. The buyer's tap must not
        // be able to spend a call allowance that belongs to real telephony.
        _repository.Verify(r => r.AddTelephonyCostLogAsync(It.IsAny<TelephonyCostLog>()), Times.Never);
        _repository.Verify(r => r.UpdateRateLimitCounterAsync(It.IsAny<IvrRateLimitCounter>()), Times.Never);

        _notificationService.Verify(n => n.SendAsync(
            It.Is<SendNotificationCommand>(c => c.UserId == buyerId && c.Type == "delivery.rider_call_armed")),
            Times.Once);
    }

    [Fact]
    public async Task ArmInboundDeliveryCall_WhenNotTheBuyer_ReturnsFailure()
    {
        var (txnId, _, _, txn, record) = InTransitFixture();
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);

        var result = await _deliveryService.ArmInboundDeliveryCallAsync(new ArmInboundDeliveryCallCommand(txnId, Guid.NewGuid()));

        Assert.True(result.IsFailure);
        Assert.Contains("Only the buyer", result.Error);
        Assert.Equal(DeliveryStatus.InTransit, record.Status); // untouched
    }

    [Fact]
    public async Task ArmInboundDeliveryCall_WhenNotInTransit_ReturnsFailure()
    {
        var (txnId, buyerId, _, txn, _) = InTransitFixture();
        // Fresh record still in AwaitingDispatch — not in transit
        var record = new DeliveryRecord(txnId, 50_000m);
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);

        var result = await _deliveryService.ArmInboundDeliveryCallAsync(new ArmInboundDeliveryCallCommand(txnId, buyerId));

        Assert.True(result.IsFailure);
        Assert.Contains("AwaitingDispatch", result.Error);
        Assert.Equal(DeliveryStatus.AwaitingDispatch, record.Status);
    }

    [Fact]
    public async Task ArmInboundDeliveryCall_WhenAlreadyRiderArrived_ReturnsFailureAndDoesNotReArm()
    {
        var (txnId, buyerId, _, txn, record) = InTransitFixture();
        record.ArmInboundDeliveryCall();
        record.RecordRiderArrival("call-arrival-1"); // → RiderArrived
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);

        var result = await _deliveryService.ArmInboundDeliveryCallAsync(new ArmInboundDeliveryCallCommand(txnId, buyerId));

        Assert.True(result.IsFailure);
        // Must not rewind a completed handoff back to armed — that would re-open the buyer's code
        // entry on a delivery that has already been confirmed.
        Assert.Equal(DeliveryStatus.RiderArrived, record.Status);
        Assert.Equal("call-arrival-1", record.DeliveryCallSid);
    }

    // ── Binding the inbound call ───────────────────────────────────────────────

    [Fact]
    public async Task HandleInboundRiderCallAsync_WhenAniMatchesTheRiderNumber_RecordsArrival()
    {
        var (txnId, _, _, _, record) = InTransitFixture();
        record.ArmInboundDeliveryCall();
        _repository.Setup(r => r.GetDeliveriesAwaitingInboundCallAsync())
            .ReturnsAsync(new List<DeliveryRecord> { record });

        var result = await _deliveryService.HandleInboundRiderCallAsync(
            new HandleInboundRiderCallCommand("call-inbound-1", "08012345678"));

        Assert.True(result.Accepted);
        Assert.Equal(record.Id, result.DeliveryRecordId);
        Assert.Equal("call-inbound-1", result.CallSid);

        Assert.Equal(DeliveryStatus.RiderArrived, record.Status);
        Assert.Equal("call-inbound-1", record.DeliveryCallSid);
        _repository.Verify(r => r.UpdateDeliveryRecordAsync(record), Times.Once);

        // Append-only evidence: the inbound call is the fact being asserted, and it is what makes a
        // later dispute answerable rather than merely claimed.
        _repository.Verify(r => r.AddIvrCallLogAsync(It.Is<IvrCallLog>(l =>
            l.DeliveryRecordId == record.Id &&
            l.Leg == IvrCallLeg.Delivery &&
            l.Direction == IvrCallDirection.Inbound)), Times.Once);
    }

    [Fact]
    public async Task HandleInboundRiderCallAsync_WhenAniIsFormattedDifferently_StillBinds()
    {
        var (_, _, _, _, record) = InTransitFixture();
        record.ArmInboundDeliveryCall();
        _repository.Setup(r => r.GetDeliveriesAwaitingInboundCallAsync())
            .ReturnsAsync(new List<DeliveryRecord> { record });

        // Provider pretty-prints, or prefixes the country code. A string comparison would reject a
        // legitimate rider on formatting alone, and that mismatch reads as tampering.
        var result = await _deliveryService.HandleInboundRiderCallAsync(
            new HandleInboundRiderCallCommand("call-inbound-1", "0801 234-5678"));

        Assert.True(result.Accepted);
        Assert.Equal(DeliveryStatus.RiderArrived, record.Status);
    }

    [Fact]
    public async Task HandleInboundRiderCallAsync_WhenAniDoesNotMatch_RejectsAndLeavesDeliveryArmed()
    {
        var (_, _, _, _, record) = InTransitFixture();
        record.ArmInboundDeliveryCall();
        _repository.Setup(r => r.GetDeliveriesAwaitingInboundCallAsync())
            .ReturnsAsync(new List<DeliveryRecord> { record });

        var result = await _deliveryService.HandleInboundRiderCallAsync(
            new HandleInboundRiderCallCommand("call-inbound-1", "08099999999"));

        Assert.False(result.Accepted);
        // The buyer's code entry stays locked, and the leg stays armed so the real rider can retry.
        Assert.Equal(DeliveryStatus.DeliveryCallInProgress, record.Status);
        Assert.Null(record.DeliveryCallSid);
        _repository.Verify(r => r.UpdateDeliveryRecordAsync(It.IsAny<DeliveryRecord>()), Times.Never);
        _repository.Verify(r => r.AddIvrCallLogAsync(It.IsAny<IvrCallLog>()), Times.Never);
    }

    [Fact]
    public async Task HandleInboundRiderCallAsync_WhenCallerNumberIsAbsent_Rejects()
    {
        var (_, _, _, _, record) = InTransitFixture();
        record.ArmInboundDeliveryCall();
        _repository.Setup(r => r.GetDeliveriesAwaitingInboundCallAsync())
            .ReturnsAsync(new List<DeliveryRecord> { record });

        // "No number supplied" must never be read as "matches whatever is armed", or a provider that
        // withholds the ANI would silently disable the whole possession proof.
        foreach (var absent in new string?[] { null, "", "   " })
        {
            var result = await _deliveryService.HandleInboundRiderCallAsync(
                new HandleInboundRiderCallCommand("call-inbound-1", absent));

            Assert.False(result.Accepted);
            Assert.Equal(DeliveryStatus.DeliveryCallInProgress, record.Status);
        }
    }

    [Fact]
    public async Task HandleInboundRiderCallAsync_WhenNationalAndInternationalFormsDiffer_Rejects()
    {
        var (_, _, _, _, record) = InTransitFixture();
        record.ArmInboundDeliveryCall();
        _repository.Setup(r => r.GetDeliveriesAwaitingInboundCallAsync())
            .ReturnsAsync(new List<DeliveryRecord> { record });

        // The seller typed the national form; the carrier reported the international one. These are
        // NOT reconciled. Guessing the country code is a routing decision with fraud consequences,
        // and it is how a binding starts accepting the wrong SIM. The failure direction is
        // deliberate: reject, have the buyer re-arm, have the seller correct the stored number.
        var result = await _deliveryService.HandleInboundRiderCallAsync(
            new HandleInboundRiderCallCommand("call-inbound-1", "+2348012345678"));

        Assert.False(result.Accepted);
        Assert.Equal(DeliveryStatus.DeliveryCallInProgress, record.Status);
    }

    [Fact]
    public async Task HandleInboundRiderCallAsync_WhenRiderRedialsAfterArrival_ReAnnouncesWithoutChangingState()
    {
        var (_, _, _, _, record) = InTransitFixture();
        record.ArmInboundDeliveryCall();
        _repository.Setup(r => r.GetDeliveriesAwaitingInboundCallAsync())
            .ReturnsAsync(new List<DeliveryRecord>());
        record.RecordRiderArrival("call-inbound-1");

        // The rider did not catch the code the first time. Nothing was placed for them to listen
        // to, so dialling again is the only way to hear it — and this is what the removed
        // buyer-triggered re-announce used to provide.
        _repository.Setup(r => r.GetRiderArrivedDeliveriesAsync())
            .ReturnsAsync(new List<DeliveryRecord> { record });

        var result = await _deliveryService.HandleInboundRiderCallAsync(
            new HandleInboundRiderCallCommand("call-inbound-2", "08012345678"));

        Assert.True(result.Accepted);
        Assert.Equal(record.Id, result.DeliveryRecordId);
        // The code is re-announced, so the buyer hears it — but the state machine must not run
        // again, and the original call SID must survive as the one that proved arrival.
        Assert.Equal(DeliveryStatus.RiderArrived, record.Status);
        Assert.Equal("call-inbound-1", record.DeliveryCallSid);
        _repository.Verify(r => r.UpdateDeliveryRecordAsync(It.IsAny<DeliveryRecord>()), Times.Never);
    }

    [Fact]
    public async Task HandleInboundRiderCallAsync_WhenTheRiderIsNeitherArmedNorArrived_Rejects()
    {
        var (_, _, _, _, record) = InTransitFixture();
        record.ArmInboundDeliveryCall();
        _repository.Setup(r => r.GetDeliveriesAwaitingInboundCallAsync())
            .ReturnsAsync(new List<DeliveryRecord> { record });
        _repository.Setup(r => r.GetRiderArrivedDeliveriesAsync())
            .ReturnsAsync(new List<DeliveryRecord>());

        // A stranger's number: it matches nothing in either set, so it is rejected outright. This
        // is the case the possession proof actually defends against.
        var result = await _deliveryService.HandleInboundRiderCallAsync(
            new HandleInboundRiderCallCommand("call-inbound-1", "08099999999"));

        Assert.False(result.Accepted);
        Assert.Equal(DeliveryStatus.DeliveryCallInProgress, record.Status);
    }

    [Fact]
    public async Task HandleInboundRiderCallAsync_WhenCallSidIsMissing_Rejects()
    {
        var (_, _, _, _, record) = InTransitFixture();
        record.ArmInboundDeliveryCall();
        _repository.Setup(r => r.GetDeliveriesAwaitingInboundCallAsync())
            .ReturnsAsync(new List<DeliveryRecord> { record });

        var result = await _deliveryService.HandleInboundRiderCallAsync(
            new HandleInboundRiderCallCommand("  ", "08012345678"));

        Assert.False(result.Accepted);
        Assert.Equal(DeliveryStatus.DeliveryCallInProgress, record.Status);
    }

    [Fact]
    public async Task HandleInboundRiderCallAsync_RejectionMessageIsIdenticalForEveryRejection()
    {
        var (_, _, _, _, record) = InTransitFixture();
        record.ArmInboundDeliveryCall();
        _repository.Setup(r => r.GetDeliveriesAwaitingInboundCallAsync())
            .ReturnsAsync(new List<DeliveryRecord> { record });

        // Wrong number, no number, and no armed delivery must be indistinguishable to the caller.
        // If they differed, the rejection itself becomes an oracle for whether a delivery exists and
        // whose number it is bound to.
        var wrongNumber = await _deliveryService.HandleInboundRiderCallAsync(
            new HandleInboundRiderCallCommand("call-1", "08099999999"));
        var noNumber = await _deliveryService.HandleInboundRiderCallAsync(
            new HandleInboundRiderCallCommand("call-2", null));
        _repository.Setup(r => r.GetDeliveriesAwaitingInboundCallAsync())
            .ReturnsAsync(new List<DeliveryRecord>());
        var nothingArmed = await _deliveryService.HandleInboundRiderCallAsync(
            new HandleInboundRiderCallCommand("call-3", "08012345678"));

        Assert.Equal(wrongNumber.Message, noNumber.Message);
        Assert.Equal(wrongNumber.Message, nothingArmed.Message);
        Assert.Equal(InboundRiderCallResult.GenericRejectionMessage, wrongNumber.Message);

        // And the rejection leaks nothing else: no record id, no call SID.
        Assert.Equal(Guid.Empty, wrongNumber.DeliveryRecordId);
        Assert.Null(wrongNumber.CallSid);
    }

    // ── The two halves together ────────────────────────────────────────────────

    [Fact]
    public async Task ArmThenInboundCall_CompletesTheHandoff()
    {
        var (txnId, buyerId, _, txn, record) = InTransitFixture();
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);
        _repository.Setup(r => r.GetDeliveriesAwaitingInboundCallAsync())
            .ReturnsAsync(new List<DeliveryRecord> { record });

        var armed = await _deliveryService.ArmInboundDeliveryCallAsync(new ArmInboundDeliveryCallCommand(txnId, buyerId));
        Assert.True(armed.IsSuccess, armed.Error);

        // The buyer's own tap did not complete anything.
        Assert.NotEqual(DeliveryStatus.RiderArrived, record.Status);

        var bound = await _deliveryService.HandleInboundRiderCallAsync(
            new HandleInboundRiderCallCommand("call-inbound-1", armed.Value!.RiderPhone));

        Assert.True(bound.Accepted);
        Assert.Equal(DeliveryStatus.RiderArrived, record.Status);
    }

    [Fact]
    public async Task MissedInboundCall_LeavesTheLegArmedSoTheRiderCanRedial()
    {
        var (txnId, buyerId, _, txn, record) = InTransitFixture();
        _repository.Setup(r => r.GetByIdAsync(txnId)).ReturnsAsync(txn);
        _repository.Setup(r => r.GetDeliveryByTransactionAsync(txnId)).ReturnsAsync(record);
        _repository.Setup(r => r.GetDeliveriesAwaitingInboundCallAsync())
            .ReturnsAsync(new List<DeliveryRecord> { record });

        await _deliveryService.ArmInboundDeliveryCallAsync(new ArmInboundDeliveryCallCommand(txnId, buyerId));

        // A call from the wrong number arrives and is rejected. The delivery must remain armed so
        // the real rider can dial again — an abandoned or misdialed call is routine, and a single
        // bad attempt must not strand the handoff permanently.
        await _deliveryService.HandleInboundRiderCallAsync(
            new HandleInboundRiderCallCommand("call-wrong", "08099999999"));
        Assert.Equal(DeliveryStatus.DeliveryCallInProgress, record.Status);

        var retry = await _deliveryService.HandleInboundRiderCallAsync(
            new HandleInboundRiderCallCommand("call-right", "08012345678"));

        Assert.True(retry.Accepted);
        Assert.Equal(DeliveryStatus.RiderArrived, record.Status);
    }
}
