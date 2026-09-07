using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PayGuard.Shared.Abstractions;
using PayGuard.Dispute.Application;
using PayGuard.Dispute.Domain;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Extensions;
using PayGuard.Shared.Enums;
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

        var lockService = new Mock<IDistributedLockService>();
        lockService.Setup(x => x.AcquireLockAsync(
                It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IAsyncDisposable>());

        var moderationService = new Mock<IModerationService>();
        moderationService.Setup(m => m.Moderate(It.IsAny<string>()))
            .Returns((string c) => new ModerationResult(false, null));

        _logger = Mock.Of<ILogger<DisputeService>>();
        _service = new DisputeService(_repository, _notificationService.Object, lockService.Object,
            moderationService.Object, _logger);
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
            new EscalateDisputeCommand(dispute.Id, _userId, "Escalating for senior review"));

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal("Escalated", result.Value!.Status);
        Assert.True(result.Value.Escalated);
        _notificationService.Verify(n => n.SendAsync(It.Is<SendNotificationCommand>(c =>
            c.UserId == _userId &&
            c.Type == "dispute.escalated" &&
            c.Subject == "Dispute Escalated to Senior Review")), Times.Once);
    }

    [Fact]
    public async Task EscalateDisputeAsync_WhenNotActive_ReturnsFailure()
    {
        // Arrange — seed a resolved dispute
        var dispute = new DisputeEntity(_transactionId, _userId, "Test dispute");
        dispute.Resolve(Guid.NewGuid(), "Resolved", DisputeSeverity.MinorQualityComplaint, FaultParty.SellerFault, null);
        _disputeCtx.Disputes.Add(dispute);
        await _disputeCtx.SaveChangesAsync();

        // Act — try to escalate a resolved dispute
        var result = await _service.EscalateDisputeAsync(
            new EscalateDisputeCommand(dispute.Id, _userId, "Should fail"));

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("Only open or under-review disputes", result.Error);
    }

    [Fact]
    public async Task EscalateDisputeAsync_WhenAlreadyEscalated_ReturnsFailure()
    {
        // Arrange — seed an open dispute and escalate it once
        var dispute = SeedOpenDispute();
        var first = await _service.EscalateDisputeAsync(
            new EscalateDisputeCommand(dispute.Id, _userId, "First escalation"));
        Assert.True(first.IsSuccess);

        // Act — escalate again
        var result = await _service.EscalateDisputeAsync(
            new EscalateDisputeCommand(dispute.Id, _userId, "Second escalation"));

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("already escalated", result.Error);
    }

    [Fact]
    public async Task ResolveDisputeAsync_SendsDisputeResolvedNotification()
    {
        // Arrange — seed an open dispute
        var dispute = SeedOpenDispute();

        // Act
        var result = await _service.ResolveDisputeAsync(
            new ResolveDisputeCommand(dispute.Id, _userId, "Release to seller",
                DisputeSeverity.MinorQualityComplaint, FaultParty.SellerFault, "Admin approved"));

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
        dispute.Resolve(Guid.NewGuid(), "Already done", DisputeSeverity.MinorQualityComplaint, FaultParty.SellerFault, null);
        _disputeCtx.Disputes.Add(dispute);
        await _disputeCtx.SaveChangesAsync();

        // Act — try to resolve again
        var result = await _service.ResolveDisputeAsync(
            new ResolveDisputeCommand(dispute.Id, _userId, "Try again",
                DisputeSeverity.MinorQualityComplaint, FaultParty.SellerFault, null));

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
            new ResolveDisputeCommand(disputeId, _userId, "Buyer refund",
                DisputeSeverity.MinorQualityComplaint, FaultParty.SellerFault, null));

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
            new ResolveDisputeCommand(Guid.NewGuid(), _userId, "Resolve",
                DisputeSeverity.MinorQualityComplaint, FaultParty.SellerFault, null));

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

    #region Dispute Messages

    [Fact]
    public async Task AddMessageAsync_WithValidDispute_ReturnsSuccess()
    {
        // Arrange
        var dispute = SeedOpenDispute();
        var command = new AddMessageCommand(dispute.Id, _userId, "This is my evidence explanation");

        // Act
        var result = await _service.AddMessageAsync(command);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(_userId, result.Value!.SenderId);
        Assert.Equal("This is my evidence explanation", result.Value.Message);
        Assert.False(result.Value.IsAdminMessage);
    }

    [Fact]
    public async Task AddMessageAsync_WithNonexistentDispute_ReturnsFailure()
    {
        // Act
        var result = await _service.AddMessageAsync(
            new AddMessageCommand(Guid.NewGuid(), _userId, "Hello"));

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal("Dispute not found", result.Error);
    }

    [Fact]
    public async Task AddMessageAsync_WhenDisputeResolved_ReturnsFailure()
    {
        // Arrange — resolve the dispute first
        var dispute = new DisputeEntity(_transactionId, _userId, "Test dispute");
        dispute.Resolve(Guid.NewGuid(), "Resolved", DisputeSeverity.MinorQualityComplaint, FaultParty.SellerFault, null);
        _disputeCtx.Disputes.Add(dispute);
        await _disputeCtx.SaveChangesAsync();

        // Act
        var result = await _service.AddMessageAsync(
            new AddMessageCommand(dispute.Id, _userId, "Can I still message?"));

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("resolved or dismissed", result.Error);
    }

    [Fact]
    public async Task AddMessageAsync_WhenDisputeDismissed_ReturnsFailure()
    {
        // Arrange — dismiss the dispute first
        var dispute = new DisputeEntity(_transactionId, _userId, "Test dispute");
        dispute.Dismiss(Guid.NewGuid(), "No evidence", null);
        _disputeCtx.Disputes.Add(dispute);
        await _disputeCtx.SaveChangesAsync();

        // Act
        var result = await _service.AddMessageAsync(
            new AddMessageCommand(dispute.Id, _userId, "Can I still message?"));

        // Assert
        Assert.True(result.IsFailure);
        Assert.Contains("resolved or dismissed", result.Error);
    }

    [Fact]
    public async Task GetMessagesAsync_ReturnsAllMessagesInOrder()
    {
        // Arrange — seed a dispute and add messages
        var dispute = SeedOpenDispute();
        var msg1 = new PayGuard.Dispute.Domain.DisputeMessage(dispute.Id, _userId, "First message");
        var msg2 = new PayGuard.Dispute.Domain.DisputeMessage(dispute.Id, _otherUserId, "Second message");
        var msg3 = new PayGuard.Dispute.Domain.DisputeMessage(dispute.Id, _userId, "Third message", isAdminMessage: true);
        _disputeCtx.DisputeMessages.AddRange(msg1, msg2, msg3);
        await _disputeCtx.SaveChangesAsync();

        // Act
        var result = await _service.GetMessagesAsync(dispute.Id);

        // Assert — messages returned in chronological order
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Equal(3, result.Value!.Count);
        Assert.Equal("First message", result.Value[0].Message);
        Assert.Equal("Second message", result.Value[1].Message);
        Assert.Equal("Third message", result.Value[2].Message);
        Assert.True(result.Value[2].IsAdminMessage);
    }

    [Fact]
    public async Task GetMessagesAsync_WithNonexistentDispute_ReturnsFailure()
    {
        // Act
        var result = await _service.GetMessagesAsync(Guid.NewGuid());

        // Assert
        Assert.True(result.IsFailure);
        Assert.Equal("Dispute not found", result.Error);
    }

    [Fact]
    public async Task GetMessagesAsync_WhenNoMessages_ReturnsEmptyList()
    {
        // Arrange
        var dispute = SeedOpenDispute();

        // Act
        var result = await _service.GetMessagesAsync(dispute.Id);

        // Assert
        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.Empty(result.Value!);
    }

    [Fact]
    public async Task AddMessageThenGetMessages_RoundTrip_Works()
    {
        // Arrange
        var dispute = SeedOpenDispute();

        // Act — add a message, then retrieve
        await _service.AddMessageAsync(
            new AddMessageCommand(dispute.Id, _userId, "Hello from the buyer"));
        var messages = await _service.GetMessagesAsync(dispute.Id);

        // Assert
        Assert.True(messages.IsSuccess);
        Assert.Single(messages.Value!);
        Assert.Equal("Hello from the buyer", messages.Value![0].Message);
        Assert.Equal(_userId, messages.Value[0].SenderId);
        Assert.False(messages.Value[0].IsAdminMessage);
    }

    #endregion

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
