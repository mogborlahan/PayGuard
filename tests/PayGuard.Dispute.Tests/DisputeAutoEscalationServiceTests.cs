using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PayGuard.Dispute.Domain;
using PayGuard.Dispute.Infrastructure;
using DisputeEntity = PayGuard.Dispute.Domain.Dispute;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.Enums;
using System.Reflection;

namespace PayGuard.Dispute.Tests;

public class DisputeAutoEscalationServiceTests
{
    private readonly Mock<DisputeRepository> _repository;
    private readonly Mock<ILogger<DisputeAutoEscalationService>> _logger;
    private readonly DisputeAutoEscalationService _service;
    private readonly Mock<NotificationService> _notificationService;

    public DisputeAutoEscalationServiceTests()
    {
        var disputeOptions = new DbContextOptionsBuilder<DisputeDbContext>().Options;
        var disputeCtx = new DisputeDbContext(disputeOptions);
        _repository = new Mock<DisputeRepository>(disputeCtx);
        _logger = new Mock<ILogger<DisputeAutoEscalationService>>();

        var notifOptions = new DbContextOptionsBuilder<PayGuard.Notifications.Infrastructure.NotificationDbContext>().Options;
        var notifCtx = new PayGuard.Notifications.Infrastructure.NotificationDbContext(notifOptions);
        var notifRepo = new PayGuard.Notifications.Infrastructure.NotificationRepository(notifCtx);
        var notifPrefRepo = new NotificationPreferenceRepository(notifCtx);
        var deviceTokenRepo = new DeviceTokenRepository(notifCtx);
        var pushService = new FirebasePushService(
            Options.Create(new FirebaseOptions()),
            deviceTokenRepo,
            Mock.Of<ILogger<FirebasePushService>>());
        _notificationService = new Mock<NotificationService>(notifRepo, notifPrefRepo, pushService, Mock.Of<ILogger<NotificationService>>());

        var serviceProvider = new Mock<IServiceProvider>();
        serviceProvider.Setup(sp => sp.GetService(typeof(DisputeRepository)))
            .Returns(_repository.Object);
        serviceProvider.Setup(sp => sp.GetService(typeof(NotificationService)))
            .Returns(_notificationService.Object);

        var scope = new Mock<IServiceScope>();
        scope.Setup(s => s.ServiceProvider).Returns(serviceProvider.Object);

        var scopeFactory = new Mock<IServiceScopeFactory>();
        scopeFactory.Setup(sf => sf.CreateScope()).Returns(scope.Object);

        _service = new DisputeAutoEscalationService(scopeFactory.Object, _logger.Object);
    }

    // ── Helpers ────────────────────────────────────────────────────────

    /// <summary>
    /// Sets the protected CreatedAt property on a dispute via reflection,
    /// allowing us to create disputes that appear older than they are.
    /// </summary>
    private static void SetCreatedAt(BaseEntity entity, DateTime createdAt)
    {
        var property = typeof(BaseEntity).GetProperty(
            nameof(BaseEntity.CreatedAt),
            BindingFlags.Public | BindingFlags.Instance)!;
        property.SetValue(entity, createdAt);
    }

    /// <summary>Sets the private-set SlaDeadline via reflection.</summary>
    private static void SetSlaDeadline(DisputeEntity dispute, DateTime? slaDeadline)
    {
        var property = typeof(DisputeEntity).GetProperty(
            nameof(DisputeEntity.SlaDeadline),
            BindingFlags.Public | BindingFlags.Instance)!;
        property.SetValue(dispute, slaDeadline);
    }

    /// <summary>Creates a dispute whose SLA deadline is the given number of days in the past (overdue).</summary>
    private static DisputeEntity CreateDispute(int daysOld)
    {
        var dispute = new DisputeEntity(Guid.NewGuid(), Guid.NewGuid(), $"Test dispute {daysOld} days old");
        SetCreatedAt(dispute, DateTime.UtcNow.AddDays(-daysOld));
        SetSlaDeadline(dispute, DateTime.UtcNow.AddDays(-daysOld));
        return dispute;
    }

    // ── Tests ──────────────────────────────────────────────────────────

    [Fact]
    public async Task EscalatesDisputes_OlderThanThreshold()
    {
        // Arrange — dispute whose SLA deadline has passed
        var oldDispute = CreateDispute(8); // > 7-day SLA
        _repository.Setup(r => r.GetSlaOverdueAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(new List<DisputeEntity> { oldDispute });
        _repository.Setup(r => r.UpdateAsync(It.IsAny<DisputeEntity>()))
            .Returns(Task.CompletedTask);

        // Act — start the service (fires ExecuteAsync), let it process, then stop
        await _service.StartAsync(CancellationToken.None);
        await Task.Delay(300);
        await _service.StopAsync(CancellationToken.None);

        // Assert — the dispute should have been escalated into the review queue
        _repository.Verify(r => r.UpdateAsync(
            It.Is<DisputeEntity>(d => d.Status == DisputeStatus.UnderReview)),
            Times.Once);
    }

    [Fact]
    public async Task SkipsDisputes_NewerThanThreshold()
    {
        // Arrange — the repository query returns nothing (SLA not elapsed)
        _repository.Setup(r => r.GetSlaOverdueAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(new List<DisputeEntity>());

        // Act
        await _service.StartAsync(CancellationToken.None);
        await Task.Delay(300);
        await _service.StopAsync(CancellationToken.None);

        // Assert — no disputes should be escalated
        _repository.Verify(r => r.UpdateAsync(It.IsAny<DisputeEntity>()), Times.Never);
    }

    [Fact]
    public async Task SkipsLegacyRows_WithNullSlaButRecentCreatedAt()
    {
        // Arrange — pre-migration row: no SLA deadline, recent CreatedAt → fallback keeps it
        var recentDispute = CreateDispute(3);
        SetSlaDeadline(recentDispute, null);
        _repository.Setup(r => r.GetSlaOverdueAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(new List<DisputeEntity> { recentDispute });

        // Act
        await _service.StartAsync(CancellationToken.None);
        await Task.Delay(300);
        await _service.StopAsync(CancellationToken.None);

        // Assert — the recent legacy row is skipped (fallback threshold not reached)
        _repository.Verify(r => r.UpdateAsync(It.IsAny<DisputeEntity>()), Times.Never);
    }

    [Fact]
    public async Task EscalatesOnlyOldDisputes_WhenMixed()
    {
        // Arrange — one SLA-overdue (10 days), one recent legacy row (3 days, null SLA)
        var oldDispute = CreateDispute(10);
        var recentDispute = CreateDispute(3);
        SetSlaDeadline(recentDispute, null);
        _repository.Setup(r => r.GetSlaOverdueAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(new List<DisputeEntity> { oldDispute, recentDispute });
        _repository.Setup(r => r.UpdateAsync(It.IsAny<DisputeEntity>()))
            .Returns(Task.CompletedTask);

        // Act
        await _service.StartAsync(CancellationToken.None);
        await Task.Delay(300);
        await _service.StopAsync(CancellationToken.None);

        // Assert — only the old dispute is escalated
        _repository.Verify(r => r.UpdateAsync(
            It.Is<DisputeEntity>(d => d.Id == oldDispute.Id)),
            Times.Once);
        _repository.Verify(r => r.UpdateAsync(
            It.Is<DisputeEntity>(d => d.Id == recentDispute.Id)),
            Times.Never);
    }

    [Fact]
    public async Task DoesNothing_WhenNoOverdueDisputes()
    {
        // Arrange
        _repository.Setup(r => r.GetSlaOverdueAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(new List<DisputeEntity>());

        // Act
        await _service.StartAsync(CancellationToken.None);
        await Task.Delay(300);
        await _service.StopAsync(CancellationToken.None);

        // Assert
        _repository.Verify(r => r.UpdateAsync(It.IsAny<DisputeEntity>()), Times.Never);
    }

    [Fact]
    public async Task ContinuesProcessing_WhenSingleDisputeFails()
    {
        // Arrange — both are SLA-overdue, but the first one fails
        var failingDispute = CreateDispute(10);
        var goodDispute = CreateDispute(9);
        _repository.Setup(r => r.GetSlaOverdueAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(new List<DisputeEntity> { failingDispute, goodDispute });
        _repository.Setup(r => r.UpdateAsync(failingDispute))
            .ThrowsAsync(new InvalidOperationException("DB error"));
        _repository.Setup(r => r.UpdateAsync(goodDispute))
            .Returns(Task.CompletedTask);

        // Act
        await _service.StartAsync(CancellationToken.None);
        await Task.Delay(300);
        await _service.StopAsync(CancellationToken.None);

        // Assert — both should be attempted (failing one logged, good one processed)
        _repository.Verify(r => r.UpdateAsync(failingDispute), Times.Once);
        _repository.Verify(r => r.UpdateAsync(goodDispute), Times.Once);
    }

    [Fact]
    public async Task StopsGracefully_OnCancellation()
    {
        // Arrange — provide some disputes so it enters the processing path
        var dispute = CreateDispute(10);
        _repository.Setup(r => r.GetSlaOverdueAsync(It.IsAny<DateTime>()))
            .ReturnsAsync(new List<DisputeEntity> { dispute });
        _repository.Setup(r => r.UpdateAsync(It.IsAny<DisputeEntity>()))
            .Returns(Task.CompletedTask);

        // Act — starting and immediately stopping should not throw
        await _service.StartAsync(CancellationToken.None);

        // Give it time to enter the while loop and process
        await Task.Delay(300);

        // The CancellationToken in StopAsync cancels the BackgroundService's
        // internal linked token, causing Task.Delay to throw OCE which is
        // caught by the when-filter, and the loop exits gracefully.
        await _service.StopAsync(CancellationToken.None);

        // Assert — no exception escaped, and the dispute was processed
        _repository.Verify(r => r.UpdateAsync(
            It.Is<DisputeEntity>(d => d.Status == DisputeStatus.UnderReview)),
            Times.Once);
    }
}
