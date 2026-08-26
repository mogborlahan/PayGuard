using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
using PayGuard.Shared.Extensions;

namespace PayGuard.Escrow.Tests;

/// <summary>
/// Tests for <see cref="AsteriskAriMonitor"/> (ARI hangup → IVR webhook pipeline) and the
/// recording-optional webhook path that the monitor relies on.
/// </summary>
public class AsteriskAriMonitorTests
{
    private static IConfiguration AriConfig()
    {
        return new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Asterisk:Ari:Enabled"] = "true",
                ["Asterisk:Ari:Password"] = "pw",
                ["Asterisk:Ari:App"] = "payguard",
                // Port 1 = instant connection refused, so the StasisStart hangup DELETE
                // fails fast and the correlation tests stay hermetic (no real ARI server).
                ["Asterisk:Ari:BaseUrl"] = "http://127.0.0.1:1"
            })
            .Build();
    }

    private static Mock<DeliveryService> CreateDeliveryServiceMock()
    {
        var escrowCtx = new EscrowDbContext(
            new DbContextOptionsBuilder<EscrowDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .Options);
        var repository = new Mock<EscrowRepository>(escrowCtx);

        var notifCtx = new NotificationDbContext(new DbContextOptionsBuilder<NotificationDbContext>().Options);
        var notifRepo = new NotificationRepository(notifCtx);
        var notifPrefRepo = new NotificationPreferenceRepository(notifCtx);
        var deviceTokenRepo = new DeviceTokenRepository(notifCtx);
        var pushService = new FirebasePushService(
            Options.Create(new FirebaseOptions()), deviceTokenRepo, Mock.Of<ILogger<FirebasePushService>>());
        var notificationService = new Mock<NotificationService>(
            notifRepo, notifPrefRepo, pushService, Mock.Of<ILogger<NotificationService>>());

        var rateLimiter = new IvrRateLimiter(repository.Object, NullLogger<IvrRateLimiter>.Instance);
        var recordingService = new Mock<IvrRecordingService>(
            Mock.Of<IObjectStorageService>(), Mock.Of<IHttpClientFactory>(), Mock.Of<ILogger<IvrRecordingService>>());

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();

        return new Mock<DeliveryService>(
            repository.Object,
            notificationService.Object,
            new PinSplitService(),
            Mock.Of<IIvrGateway>(),
            rateLimiter,
            recordingService.Object,
            config,
            NullLogger<DeliveryService>.Instance);
    }

    private static Mock<IServiceScopeFactory> ScopeFactoryFor(Mock<DeliveryService> deliveryMock)
    {
        var scope = new Mock<IServiceScope>();
        scope.Setup(s => s.ServiceProvider.GetService(typeof(DeliveryService))).Returns(deliveryMock.Object);
        var scopeFactory = new Mock<IServiceScopeFactory>();
        scopeFactory.Setup(f => f.CreateScope()).Returns(scope.Object);
        return scopeFactory;
    }

    [Fact]
    public async Task HandleEventJsonAsync_CorrelatesStasisStartToDestroyed_AndReplaysWebhook()
    {
        var deliveryMock = CreateDeliveryServiceMock();
        deliveryMock.Setup(d => d.ProcessIvrWebhookAsync(
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<IvrCallResult?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Success());

        var monitor = new AsteriskAriMonitor(
            NullLogger<AsteriskAriMonitor>.Instance, AriConfig(), ScopeFactoryFor(deliveryMock).Object);

        // StasisStart carries the call SID as its app argument for channel abc-123...
        await monitor.HandleEventJsonAsync(
            """{"type":"StasisStart","args":["ASTERISK_12345678"],"channel":{"id":"abc-123","creationtime":"2026-08-06T14:42:20.100+0000"}}""",
            CancellationToken.None);

        // ...and the later ChannelDestroyed for the same channel id is replayed with that SID.
        await monitor.HandleEventJsonAsync(
            """{"type":"ChannelDestroyed","timestamp":"2026-08-06T14:42:20.500+0000","channel":{"id":"abc-123","creationtime":"2026-08-06T14:42:20.100+0000"}}""",
            CancellationToken.None);

        deliveryMock.Verify(d => d.ProcessIvrWebhookAsync(
            "ASTERISK_12345678",
            providerRecordingUrl: null,
            callDurationMs: 400,
            result: IvrCallResult.Dropped,
            It.IsAny<bool>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HandleEventJsonAsync_DestroyedWithoutStasisStart_SkipsWebhook()
    {
        var deliveryMock = CreateDeliveryServiceMock();
        var monitor = new AsteriskAriMonitor(
            NullLogger<AsteriskAriMonitor>.Instance, AriConfig(), ScopeFactoryFor(deliveryMock).Object);

        // A channel that died without ever entering our Stasis app has no mapped SID.
        await monitor.HandleEventJsonAsync(
            """{"type":"ChannelDestroyed","timestamp":"2026-08-06T14:42:20.500+0000","channel":{"id":"other","creationtime":"2026-08-06T14:42:20.100+0000"}}""",
            CancellationToken.None);

        deliveryMock.Verify(d => d.ProcessIvrWebhookAsync(
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<IvrCallResult?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task HandleEventJsonAsync_StasisStartWithoutArgs_NeverReplays()
    {
        var deliveryMock = CreateDeliveryServiceMock();
        var monitor = new AsteriskAriMonitor(
            NullLogger<AsteriskAriMonitor>.Instance, AriConfig(), ScopeFactoryFor(deliveryMock).Object);

        // Manual test calls enter Stasis with no args → no correlation → no webhook.
        await monitor.HandleEventJsonAsync(
            """{"type":"StasisStart","args":[],"channel":{"id":"abc-123"}}""",
            CancellationToken.None);
        await monitor.HandleEventJsonAsync(
            """{"type":"ChannelDestroyed","channel":{"id":"abc-123"}}""",
            CancellationToken.None);

        deliveryMock.Verify(d => d.ProcessIvrWebhookAsync(
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<IvrCallResult?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task HandleEventJsonAsync_IgnoresNonDestroyedEvents()
    {
        var deliveryMock = CreateDeliveryServiceMock();
        var monitor = new AsteriskAriMonitor(
            NullLogger<AsteriskAriMonitor>.Instance, AriConfig(), ScopeFactoryFor(deliveryMock).Object);

        await monitor.HandleEventJsonAsync(
            """{"type":"StasisEnd","channel":{"id":"x"}}""", CancellationToken.None);
        await monitor.HandleEventJsonAsync("{ not json", CancellationToken.None);

        deliveryMock.Verify(d => d.ProcessIvrWebhookAsync(
            It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<int?>(), It.IsAny<IvrCallResult?>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    // ── Recording-optional webhook path (what the ARI monitor relies on) ──

    [Fact]
    public async Task ProcessIvrWebhookAsync_WithNullRecording_UpdatesCallLogAndCost()
    {
        var escrowCtx = new EscrowDbContext(
            new DbContextOptionsBuilder<EscrowDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .Options);
        var repository = new Mock<EscrowRepository>(escrowCtx);

        var notifCtx = new NotificationDbContext(new DbContextOptionsBuilder<NotificationDbContext>().Options);
        var notifRepo = new NotificationRepository(notifCtx);
        var notifPrefRepo = new NotificationPreferenceRepository(notifCtx);
        var deviceTokenRepo = new DeviceTokenRepository(notifCtx);
        var pushService = new FirebasePushService(
            Options.Create(new FirebaseOptions()), deviceTokenRepo, Mock.Of<ILogger<FirebasePushService>>());
        var notificationService = new Mock<NotificationService>(
            notifRepo, notifPrefRepo, pushService, Mock.Of<ILogger<NotificationService>>());

        var rateLimiter = new IvrRateLimiter(repository.Object, NullLogger<IvrRateLimiter>.Instance);
        var recordingService = new Mock<IvrRecordingService>(
            Mock.Of<IObjectStorageService>(), Mock.Of<IHttpClientFactory>(), Mock.Of<ILogger<IvrRecordingService>>());

        var delivery = new DeliveryService(
            repository.Object,
            notificationService.Object,
            new PinSplitService(),
            new AsteriskIvrGateway(NullLogger<AsteriskIvrGateway>.Instance,
                Path.Combine(Path.GetTempPath(), "pg-webhook-" + Guid.NewGuid().ToString("N")),
                "rider-phone"),
            rateLimiter,
            recordingService.Object,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build(),
            NullLogger<DeliveryService>.Instance);

        // A delivery with a dispatch leg call SID + its (NoAnswer) call log
        var record = new DeliveryRecord(Guid.NewGuid(), 50_000m);
        record.SubmitDispatch(
            DispatchType.InformalRider, "Rider", "08012345678",
            pickupStationName: null, pickupStationAddress: null,
            formalCourierName: null, formalCourierTrackingCode: null,
            deliveryPin: "111111", handoffPhotoUrl: "https://cdn.payguard.com/h.jpg",
            handoffPhotoTakenAt: DateTime.UtcNow, informalAcknowledged: true);
        record.SetIvrCodes(PinSplitService.HashCode("111111222222"), "111111", "222222");
        record.RecordDispatchCallInitiated("ASTERISK_12345678");

        var callLog = new IvrCallLog(
            record.Id, IvrCallLeg.Dispatch, IvrCallDirection.Outbound,
            "+2348000000000", "08012345678", IvrCallResult.NoAnswer, "ASTERISK_12345678",
            disclosurePlayed: true);

        repository.Setup(r => r.GetDeliveryByCallSidAsync("ASTERISK_12345678")).ReturnsAsync(record);
        repository.Setup(r => r.GetIvrCallLogsByDeliveryAsync(record.Id)).ReturnsAsync(new List<IvrCallLog> { callLog });
        repository.Setup(r => r.UpdateIvrCallLogAsync(callLog)).Returns(Task.CompletedTask);
        repository.Setup(r => r.GetTelephonyCostLogsByDeliveryAsync(record.Id)).ReturnsAsync(new List<TelephonyCostLog>());
        repository.Setup(r => r.AddTelephonyCostLogAsync(It.IsAny<TelephonyCostLog>())).Returns(Task.CompletedTask);

        var result = await delivery.ProcessIvrWebhookAsync(
            "ASTERISK_12345678", providerRecordingUrl: null, callDurationMs: 4000, result: IvrCallResult.Dropped);

        Assert.True(result.IsSuccess, result.Error);
        // No recording was attempted (RecordingUrl stays null), but the call log received
        // the outcome + real duration — the whole point of the ARI integration.
        Assert.Equal(IvrCallResult.Dropped, callLog.Result);
        Assert.Equal(4000, callLog.CallDurationMs);
        Assert.Null(callLog.RecordingUrl);
    }
}
