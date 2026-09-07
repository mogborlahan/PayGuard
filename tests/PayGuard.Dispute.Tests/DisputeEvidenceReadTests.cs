using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PayGuard.Dispute.Application;
using PayGuard.Dispute.Domain;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Notifications.Application;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Dispute.Tests;

public class DisputeEvidenceReadTests : IDisposable
{
    private readonly DisputeDbContext _ctx;
    private readonly DisputeRepository _repository;
    private readonly DisputeService _service;
    private readonly Guid _disputeId = Guid.NewGuid();
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Guid _txnId = Guid.NewGuid();

    public DisputeEvidenceReadTests()
    {
        _ctx = new DisputeDbContext(
            new DbContextOptionsBuilder<DisputeDbContext>()
                .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
                .Options);
        _repository = new DisputeRepository(_ctx);

        var dispute = new Domain.Dispute(_txnId, _userId, "Test dispute reason");
        _repository.AddAsync(dispute).GetAwaiter().GetResult();
        _disputeId = dispute.Id;

        var notifOptions = new DbContextOptionsBuilder<NotificationDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options;
        var notifCtx = new NotificationDbContext(notifOptions);
        var notifRepo = new NotificationRepository(notifCtx);
        var notifPrefRepo = new NotificationPreferenceRepository(notifCtx);
        var deviceTokenRepo = new DeviceTokenRepository(notifCtx);
        var pushService = new FirebasePushService(
            Options.Create(new FirebaseOptions()),
            deviceTokenRepo,
            Mock.Of<ILogger<FirebasePushService>>());
        var mockNotif = new Mock<NotificationService>(
            notifRepo, notifPrefRepo, pushService, Mock.Of<ILogger<NotificationService>>());
        var lockService = new Mock<IDistributedLockService>();
        lockService.Setup(x => x.AcquireLockAsync(
                It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IAsyncDisposable>());
        var moderationService = new Mock<IModerationService>();
        moderationService.Setup(m => m.Moderate(It.IsAny<string>()))
            .Returns((string c) => new ModerationResult(false, null));
        _service = new DisputeService(_repository, mockNotif.Object, lockService.Object,
            moderationService.Object, Mock.Of<ILogger<DisputeService>>());
    }

    public void Dispose() => _ctx.Dispose();

    private async Task SeedEvidence(int count)
    {
        for (int i = 0; i < count; i++)
        {
            var cmd = new AddEvidenceCommand(_disputeId, _userId,
                $"https://example.com/evidence_{i}.pdf", $"Evidence {i}", "abc123");
            await _service.AddEvidenceAsync(cmd);
        }
    }

    [Fact]
    public async Task GetEvidenceAsync_ReturnsAllEvidenceOldestFirst()
    {
        await SeedEvidence(3);

        var result = await _service.GetEvidenceAsync(_disputeId);

        Assert.True(result.IsSuccess);
        Assert.Equal(3, result.Value!.Count);
        Assert.Equal("Evidence 0", result.Value[0].Description);
        Assert.Equal("Evidence 2", result.Value[2].Description);
    }

    [Fact]
    public async Task GetEvidenceAsync_WhenDisputeNotFound_ReturnsFailure()
    {
        var result = await _service.GetEvidenceAsync(Guid.NewGuid());

        Assert.True(result.IsFailure);
    }

    [Fact]
    public async Task GetEvidenceByIdAsync_ReturnsSpecificEvidence()
    {
        await SeedEvidence(3);
        var all = await _service.GetEvidenceAsync(_disputeId);
        var targetId = all.Value![1].Id;

        var result = await _service.GetEvidenceByIdAsync(_disputeId, targetId);

        Assert.True(result.IsSuccess);
        Assert.Equal(targetId, result.Value!.Id);
        Assert.Equal("Evidence 1", result.Value.Description);
    }

    [Fact]
    public async Task GetEvidenceByIdAsync_WhenEvidenceNotFound_ReturnsFailure()
    {
        await SeedEvidence(1);

        var result = await _service.GetEvidenceByIdAsync(_disputeId, Guid.NewGuid());

        Assert.True(result.IsFailure);
        Assert.Contains("not found", result.Error, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task GetEvidenceAsync_EmptyDispute_ReturnsEmptyList()
    {
        var result = await _service.GetEvidenceAsync(_disputeId);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value!);
    }
}
