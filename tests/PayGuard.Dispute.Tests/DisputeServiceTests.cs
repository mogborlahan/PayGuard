using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PayGuard.Dispute.Application;
using PayGuard.Dispute.Domain;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Extensions;
using DisputeEntity = PayGuard.Dispute.Domain.Dispute;

namespace PayGuard.Dispute.Tests;

public class DisputeServiceTests : IDisposable
{
    private readonly DisputeDbContext _disputeCtx;
    private readonly DisputeRepository _repository;
    private readonly Mock<NotificationService> _notificationService;
    private readonly ILogger<DisputeService> _logger;
    private readonly DisputeService _service;
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _otherUserId = Guid.NewGuid();
    private readonly Guid _transactionId = Guid.NewGuid();

    public DisputeServiceTests()
    {
        // InMemory database so real repository methods work
        var dbName = Guid.NewGuid().ToString();
        _disputeCtx = new DisputeDbContext(
            new DbContextOptionsBuilder<DisputeDbContext>()
                .UseInMemoryDatabase(databaseName: dbName)
                .Options);
        _repository = new DisputeRepository(_disputeCtx);

        var notifOptions = new DbContextOptionsBuilder<NotificationDbContext>()
            .UseInMemoryDatabase(databaseName: dbName + "_notif")
                .Options;
        var notifCtx = new NotificationDbContext(notifOptions);
        var notifRepo = new NotificationRepository(notifCtx);
        var notifPrefRepo = new NotificationPreferenceRepository(notifCtx);
        var deviceTokenRepo = new DeviceTokenRepository(notifCtx);
        var pushService = new FirebasePushService(
            Options.Create(new FirebaseOptions()),
            deviceTokenRepo,
            Mock.Of<ILogger<FirebasePushService>>());
        _notificationService = new Mock<NotificationService>(
            notifRepo, notifPrefRepo, pushService, Mock.Of<ILogger<NotificationService>>());

        _logger = Mock.Of<ILogger<DisputeService>>();
        _service = new DisputeService(_repository, _notificationService.Object, _logger);
    }

    [Fact]
    public async Task OpenDisputeAsync_SendsDisputeOpenedNotification()
    {
        // Arrange
        var command = new OpenDisputeCommand(_transactionId, _userId, "Item not as described");

        // Act
        var result = await _service.OpenDisputeAsync(command);

        // Assert
        Assert.True(result.IsSuccess);
        _notificationService.Verify(n => n.SendAsync(It.Is<SendNotificationCommand>(c =>
            c.UserId == _userId &&
            c.Type == "dispute.opened" &&
            c.Channel == "in-app" &&
            c.Subject == "Dispute Opened")), Times.Once);
    }

    [Fact]
    public async Task OpenDisputeAsync_WhenActiveDisputeExists_ReturnsFailure()
    {
        // Arrange — seed an existing open dispute for the same transaction
        var existingDispute = new DisputeEntity(_transactionId, _userId, "Existing dispute");
        _disputeCtx.Disputes.Add(existingDispute);
        await _disputeCtx.SaveChangesAsync();

        // Act — try to open another dispute on the same transaction
        var command = new OpenDisputeCommand(_transactionId, _userId, "Second dispute");
        var result = await _service.OpenDisputeAsync(command);

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("active dispute already exists", result.Error);
    }

    [Fact]
    public async Task EscalateDisputeAsync_SendsDisputeEscalatedNotification()
    {
        // Arrange — seed an open dispute
        var dispute = SeedOpenDispute();

        // Act
        var result = await _service.EscalateDisputeAsync(
            new EscalateDisputeCommand(dispute.Id, _userId, "Escalating for admin review"));

        // Assert
        Assert.True(result.IsSuccess);
        _notificationService.Verify(n => n.SendAsync(It.Is<SendNotificationCommand>(c =>
            c.UserId == _userId &&
            c.Type == "dispute.escalated" &&
            c.Subject == "Dispute Under Review")), Times.Once);
    }

    [Fact]
    public async Task EscalateDisputeAsync_WhenNotOpen_ReturnsFailure()
    {
        // Arrange — seed a resolved dispute
        var dispute = new DisputeEntity(_transactionId, _userId, "Test dispute");
        dispute.Resolve(Guid.NewGuid(), "Resolved", null);
        _disputeCtx.Disputes.Add(dispute);
        await _disputeCtx.SaveChangesAsync();

        // Act — try to escalate a resolved dispute
        var result = await _service.EscalateDisputeAsync(
            new EscalateDisputeCommand(dispute.Id, _userId, "Should fail"));

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("Only open disputes", result.Error);
    }

    [Fact]
    public async Task ResolveDisputeAsync_SendsDisputeResolvedNotification()
    {
        // Arrange — seed an open dispute
        var dispute = SeedOpenDispute();

        // Act
        var result = await _service.ResolveDisputeAsync(
            new ResolveDisputeCommand(dispute.Id, _userId, "Release to seller", "Admin approved"));

        // Assert
        Assert.True(result.IsSuccess);
        _notificationService.Verify(n => n.SendAsync(It.Is<SendNotificationCommand>(c =>
            c.UserId == _userId &&
            c.Type == "dispute.resolved" &&
            c.Subject == "Dispute Resolved" &&
            c.Body.Contains("Release to seller"))), Times.Once);
    }

    [Fact]
    public async Task ResolveDisputeAsync_WhenAlreadyResolved_ReturnsFailure()
    {
        // Arrange
        var dispute = new DisputeEntity(_transactionId, _userId, "Test dispute");
        dispute.Resolve(Guid.NewGuid(), "Already done", null);
        _disputeCtx.Disputes.Add(dispute);
        await _disputeCtx.SaveChangesAsync();

        // Act — try to resolve again
        var result = await _service.ResolveDisputeAsync(
            new ResolveDisputeCommand(dispute.Id, _userId, "Try again", null));

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("already resolved", result.Error);
    }

    [Fact]
    public async Task DismissDisputeAsync_SendsDisputeDismissedNotification()
    {
        // Arrange — seed an open dispute
        var dispute = SeedOpenDispute();

        // Act
        var result = await _service.DismissDisputeAsync(
            new DismissDisputeCommand(dispute.Id, _userId, "No evidence provided", null));

        // Assert
        Assert.True(result.IsSuccess);
        _notificationService.Verify(n => n.SendAsync(It.Is<SendNotificationCommand>(c =>
            c.UserId == _userId &&
            c.Type == "dispute.dismissed" &&
            c.Subject == "Dispute Dismissed" &&
            c.Body.Contains("No evidence provided"))), Times.Once);
    }

    [Fact]
    public async Task DismissDisputeAsync_WhenAlreadyDismissed_ReturnsFailure()
    {
        // Arrange
        var dispute = new DisputeEntity(_transactionId, _userId, "Test dispute");
        dispute.Dismiss(Guid.NewGuid(), "Already done", null);
        _disputeCtx.Disputes.Add(dispute);
        await _disputeCtx.SaveChangesAsync();

        // Act — try to dismiss again
        var result = await _service.DismissDisputeAsync(
            new DismissDisputeCommand(dispute.Id, _userId, "Try again", null));

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("already resolved", result.Error);
    }

    [Fact]
    public async Task GetAllDisputeNotifications_AreSentWithCorrectEventTypes()
    {
        // Arrange — open a dispute via the service to trigger the "opened" notification
        var openCommand = new OpenDisputeCommand(_transactionId, _userId, "Test dispute");
        var openResult = await _service.OpenDisputeAsync(openCommand);
        Assert.True(openResult.IsSuccess);
        Assert.NotNull(openResult.Value);
        var disputeId = openResult.Value.Id;

        // Act — escalate then resolve
        await _service.EscalateDisputeAsync(
            new EscalateDisputeCommand(disputeId, _userId, null));
        await _service.ResolveDisputeAsync(
            new ResolveDisputeCommand(disputeId, _userId, "Buyer refund", null));

        // Assert — 3 notifications sent: opened, escalated, resolved
        _notificationService.Verify(n => n.SendAsync(It.IsAny<SendNotificationCommand>()), Times.Exactly(3));
        _notificationService.Verify(n => n.SendAsync(It.Is<SendNotificationCommand>(c => c.Type == "dispute.opened")), Times.Once);
        _notificationService.Verify(n => n.SendAsync(It.Is<SendNotificationCommand>(c => c.Type == "dispute.escalated")), Times.Once);
        _notificationService.Verify(n => n.SendAsync(It.Is<SendNotificationCommand>(c => c.Type == "dispute.resolved")), Times.Once);
    }

    [Fact]
    public async Task EscalateDisputeAsync_WhenDisputeNotFound_ReturnsFailure()
    {
        // Act
        var result = await _service.EscalateDisputeAsync(
            new EscalateDisputeCommand(Guid.NewGuid(), _userId, null));

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal("Dispute not found", result.Error);
    }

    [Fact]
    public async Task ResolveDisputeAsync_WhenDisputeNotFound_ReturnsFailure()
    {
        // Act
        var result = await _service.ResolveDisputeAsync(
            new ResolveDisputeCommand(Guid.NewGuid(), _userId, "Resolve", null));

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal("Dispute not found", result.Error);
    }

    [Fact]
    public async Task DismissDisputeAsync_WhenDisputeNotFound_ReturnsFailure()
    {
        // Act
        var result = await _service.DismissDisputeAsync(
            new DismissDisputeCommand(Guid.NewGuid(), _userId, "Dismiss", null));

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal("Dispute not found", result.Error);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    /// <summary>Seeds an open dispute into the InMemory database and returns it.</summary>
    private DisputeEntity SeedOpenDispute()
    {
        var dispute = new DisputeEntity(_transactionId, _userId, "Test dispute");
        _disputeCtx.Disputes.Add(dispute);
        _disputeCtx.SaveChanges();
        return dispute;
    }

    public void Dispose()
    {
        _disputeCtx.Dispose();
    }
}
