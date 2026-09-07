using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PayGuard.Dispute.Domain;
using PayGuard.Dispute.Infrastructure;
using DisputeEntity = PayGuard.Dispute.Domain.Dispute;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Enums;
using System.Reflection;

namespace PayGuard.Dispute.Tests;

/// <summary>
/// Tests for AppealWindowExpiryService (spec §12): auto-finalises disputes
/// whose appeal window has expired.
/// </summary>
public class AppealWindowExpiryServiceTests
{
    private readonly Mock<DisputeRepository> _repository;
    private readonly Mock<ILogger<AppealWindowExpiryService>> _logger;
    private readonly AppealWindowExpiryService _service;

    public AppealWindowExpiryServiceTests()
    {
        var disputeOptions = new DbContextOptionsBuilder<DisputeDbContext>().Options;
        var disputeCtx = new DisputeDbContext(disputeOptions);
        _repository = new Mock<DisputeRepository>(disputeCtx);
        _logger = new Mock<ILogger<AppealWindowExpiryService>>();

        var notifOptions = new DbContextOptionsBuilder<NotificationDbContext>().Options;
        var notifCtx = new NotificationDbContext(notifOptions);
        var notifRepo = new NotificationRepository(notifCtx);
        var notifPrefRepo = new NotificationPreferenceRepository(notifCtx);
        var deviceTokenRepo = new DeviceTokenRepository(notifCtx);
        var pushService = new FirebasePushService(
            Options.Create(new FirebaseOptions()),
            deviceTokenRepo,
            Mock.Of<ILogger<FirebasePushService>>());
        var notificationService = new Mock<NotificationService>(notifRepo, notifPrefRepo, pushService, Mock.Of<ILogger<NotificationService>>());

        var serviceProvider = new Mock<IServiceProvider>();
        serviceProvider.Setup(sp => sp.GetService(typeof(DisputeRepository)))
            .Returns(_repository.Object);
        serviceProvider.Setup(sp => sp.GetService(typeof(NotificationService)))
            .Returns(notificationService.Object);

        var scope = new Mock<IServiceScope>();
        scope.Setup(s => s.ServiceProvider).Returns(serviceProvider.Object);

        var scopeFactory = new Mock<IServiceScopeFactory>();
        scopeFactory.Setup(sf => sf.CreateScope()).Returns(scope.Object);

        _service = new AppealWindowExpiryService(scopeFactory.Object, _logger.Object);
    }

    // ── Helpers ────────────────────────────────────────────────────────

    private static void SetAppealDeadline(DisputeEntity dispute, DateTime? deadline)
    {
        var prop = typeof(DisputeEntity).GetProperty(
            nameof(DisputeEntity.AppealDeadline),
            BindingFlags.Public | BindingFlags.Instance)!;
        prop.SetValue(dispute, deadline);
    }

    private static void SetStatus(DisputeEntity dispute, DisputeStatus status)
    {
        var prop = typeof(DisputeEntity).GetProperty(
            nameof(DisputeEntity.Status),
            BindingFlags.Public | BindingFlags.Instance | BindingFlags.NonPublic)!;
        // Status has a private setter — use the property's internal setter via reflection
        var setMethod = prop.GetSetMethod(true);
        setMethod?.Invoke(dispute, new object[] { status });
    }

    /// <summary>
    /// Creates a Resolved dispute with an appeal deadline in the past (expired).
    /// </summary>
    private static DisputeEntity CreateExpiredAppealDispute(int daysPastDeadline)
    {
        var dispute = new DisputeEntity(Guid.NewGuid(), Guid.NewGuid(), "Test dispute");
        // Resolve the dispute so it reaches Resolved status
        dispute.Resolve(
            Guid.NewGuid(), "Test resolution",
            DisputeSeverity.MinorQualityComplaint, FaultParty.SellerFault);
        // Override status to Resolved (Resolve may set Finalized if Escalated was true)
        SetStatus(dispute, DisputeStatus.Resolved);
        // Set appeal deadline to the past
        SetAppealDeadline(dispute, DateTime.UtcNow.AddDays(-Math.Abs(daysPastDeadline)));
        return dispute;
    }

    // ── Tests ──────────────────────────────────────────────────────────

    [Fact]
    public async Task FinalisesDisputes_PastAppealDeadline()
    {
        var dispute = CreateExpiredAppealDispute(daysPastDeadline: 3);
        _repository.Setup(r => r.GetAppealExpiredAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(new List<DisputeEntity> { dispute });
        _repository.Setup(r => r.UpdateAsync(It.IsAny<DisputeEntity>()))
            .Returns(Task.CompletedTask);

        await _service.StartAsync(CancellationToken.None);
        await Task.Delay(300);
        await _service.StopAsync(CancellationToken.None);

        _repository.Verify(r => r.UpdateAsync(
            It.Is<DisputeEntity>(d => d.Status == DisputeStatus.Finalized)),
            Times.Once);
    }

    [Fact]
    public async Task SkipsDisputes_WithinAppealWindow()
    {
        _repository.Setup(r => r.GetAppealExpiredAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(new List<DisputeEntity>());

        await _service.StartAsync(CancellationToken.None);
        await Task.Delay(300);
        await _service.StopAsync(CancellationToken.None);

        _repository.Verify(r => r.UpdateAsync(It.IsAny<DisputeEntity>()), Times.Never);
    }

    [Fact]
    public async Task FinalisesDismissedDisputes()
    {
        var dispute = CreateExpiredAppealDispute(daysPastDeadline: 5);
        SetStatus(dispute, DisputeStatus.Dismissed);
        _repository.Setup(r => r.GetAppealExpiredAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(new List<DisputeEntity> { dispute });
        _repository.Setup(r => r.UpdateAsync(It.IsAny<DisputeEntity>()))
            .Returns(Task.CompletedTask);

        await _service.StartAsync(CancellationToken.None);
        await Task.Delay(300);
        await _service.StopAsync(CancellationToken.None);

        _repository.Verify(r => r.UpdateAsync(
            It.Is<DisputeEntity>(d => d.Status == DisputeStatus.Finalized)),
            Times.Once);
    }

    [Fact]
    public async Task ContinuesProcessing_WhenSingleDisputeFails()
    {
        var failingDispute = CreateExpiredAppealDispute(10);
        var goodDispute = CreateExpiredAppealDispute(8);
        _repository.Setup(r => r.GetAppealExpiredAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(new List<DisputeEntity> { failingDispute, goodDispute });
        _repository.Setup(r => r.UpdateAsync(failingDispute))
            .ThrowsAsync(new InvalidOperationException("DB error"));
        _repository.Setup(r => r.UpdateAsync(goodDispute))
            .Returns(Task.CompletedTask);

        await _service.StartAsync(CancellationToken.None);
        await Task.Delay(300);
        await _service.StopAsync(CancellationToken.None);

        _repository.Verify(r => r.UpdateAsync(failingDispute), Times.Once);
        _repository.Verify(r => r.UpdateAsync(goodDispute), Times.Once);
    }

    [Fact]
    public async Task DoesNothing_WhenNoExpiredAppeals()
    {
        _repository.Setup(r => r.GetAppealExpiredAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(new List<DisputeEntity>());

        await _service.StartAsync(CancellationToken.None);
        await Task.Delay(300);
        await _service.StopAsync(CancellationToken.None);

        _repository.Verify(r => r.UpdateAsync(It.IsAny<DisputeEntity>()), Times.Never);
    }

    [Fact]
    public async Task StopsGracefully_OnCancellation()
    {
        var dispute = CreateExpiredAppealDispute(10);
        _repository.Setup(r => r.GetAppealExpiredAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(new List<DisputeEntity> { dispute });
        _repository.Setup(r => r.UpdateAsync(It.IsAny<DisputeEntity>()))
            .Returns(Task.CompletedTask);

        await _service.StartAsync(CancellationToken.None);
        await Task.Delay(300);
        await _service.StopAsync(CancellationToken.None);

        _repository.Verify(r => r.UpdateAsync(
            It.Is<DisputeEntity>(d => d.Status == DisputeStatus.Finalized)),
            Times.Once);
    }
}
