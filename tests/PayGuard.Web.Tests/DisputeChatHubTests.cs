using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Moq;
using PayGuard.Dispute.Application;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Enums;
using PayGuard.Web.Hubs;
using StackExchange.Redis;

namespace PayGuard.Web.Tests;

public class DisputeChatHubTests
{
    private readonly DisputeDbContext _disputeCtx;
    private readonly DisputeRepository _repository;
    private readonly EscrowDbContext _escrowCtx;
    private readonly Mock<ILogger<DisputeChatHub>> _logger;
    private readonly DisputeChatHub _hub;
    private readonly Mock<HubCallerContext> _context;
    private readonly Mock<IGroupManager> _groups;
    private readonly Mock<ISingleClientProxy> _callerProxy;
    private readonly Mock<IClientProxy> _groupProxy;
    private readonly Mock<IHubCallerClients> _hubClients;
    private readonly PayGuard.Notifications.Infrastructure.NotificationService _notificationService;
    private readonly Mock<PayGuard.Shared.Abstractions.IDistributedLockService> _lockService;
    private readonly DisputeService _disputeService;

    public DisputeChatHubTests()
    {
        var dbName = Guid.NewGuid().ToString();
        _disputeCtx = new DisputeDbContext(
            new DbContextOptionsBuilder<DisputeDbContext>()
                .UseInMemoryDatabase(databaseName: dbName).Options);
        _repository = new DisputeRepository(_disputeCtx);

        _escrowCtx = new EscrowDbContext(
            new DbContextOptionsBuilder<EscrowDbContext>()
                .UseInMemoryDatabase(databaseName: dbName + "_escrow").Options);

        var notifOptions = new DbContextOptionsBuilder<PayGuard.Notifications.Infrastructure.NotificationDbContext>()
            .UseInMemoryDatabase(databaseName: dbName + "_notif").Options;
        var notifCtx = new PayGuard.Notifications.Infrastructure.NotificationDbContext(notifOptions);
        var notifRepo = new PayGuard.Notifications.Infrastructure.NotificationRepository(notifCtx);
        var notifPrefRepo = new PayGuard.Notifications.Infrastructure.NotificationPreferenceRepository(notifCtx);
        var deviceTokenRepo = new PayGuard.Notifications.Infrastructure.DeviceTokenRepository(notifCtx);
        var pushService = new PayGuard.Notifications.Infrastructure.FirebasePushService(
            Microsoft.Extensions.Options.Options.Create(new PayGuard.Notifications.Infrastructure.FirebaseOptions()),
            deviceTokenRepo, Mock.Of<ILogger<PayGuard.Notifications.Infrastructure.FirebasePushService>>());
        _notificationService = new PayGuard.Notifications.Infrastructure.NotificationService(
            notifRepo, notifPrefRepo, pushService, Mock.Of<ILogger<PayGuard.Notifications.Infrastructure.NotificationService>>());

        _lockService = new Mock<PayGuard.Shared.Abstractions.IDistributedLockService>();
        _lockService.Setup(x => x.AcquireLockAsync(
                It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IAsyncDisposable>());

        var moderationService = new Mock<IModerationService>();
        moderationService.Setup(m => m.Moderate(It.IsAny<string>()))
            .Returns(new ModerationResult(false, null));

        _disputeService = new DisputeService(
            _repository, _notificationService, _lockService.Object,
            moderationService.Object, Mock.Of<ILogger<DisputeService>>());

        _logger = new Mock<ILogger<DisputeChatHub>>();

        _context = new Mock<HubCallerContext>();
        _groups = new Mock<IGroupManager>();
        _callerProxy = new Mock<ISingleClientProxy>();
        _groupProxy = new Mock<IClientProxy>();

        _hubClients = new Mock<IHubCallerClients>();
        _hubClients.Setup(c => c.Caller).Returns(_callerProxy.Object);
        _hubClients.Setup(c => c.Group(It.IsAny<string>())).Returns(_groupProxy.Object);

        _hub = new DisputeChatHub(_repository, _disputeService, _escrowCtx, _logger.Object)
        {
            Context = _context.Object,
            Clients = _hubClients.Object,
            Groups = _groups.Object
        };
    }

    private void SetupUser(Guid userId, bool isAdmin = false)
    {
        var claims = new List<System.Security.Claims.Claim>
        {
            new(System.Security.Claims.ClaimTypes.NameIdentifier, userId.ToString())
        };
        if (isAdmin)
            claims.Add(new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role, "Admin"));

        var identity = new System.Security.Claims.ClaimsIdentity(claims);
        _context.Setup(c => c.User).Returns(new System.Security.Claims.ClaimsPrincipal(identity));
    }

    private async Task<(Guid disputeId, Guid buyerId, Guid sellerId)> CreateDisputeAsync()
    {
        var buyerId = Guid.NewGuid();
        var sellerId = Guid.NewGuid();
        var txn = new Transaction(buyerId, sellerId, 5000m, "NGN", "Test", 7);
        _escrowCtx.Transactions.Add(txn);
        await _escrowCtx.SaveChangesAsync();

        var dispute = new PayGuard.Dispute.Domain.Dispute(txn.Id, buyerId, "Item not as described");
        await _repository.AddAsync(dispute);
        return (dispute.Id, buyerId, sellerId);
    }

    [Fact]
    public async Task JoinDisputeGroup_InvalidId_SendsError()
    {
        SetupUser(Guid.NewGuid());
        await _hub.JoinDisputeGroup("not-a-guid");
        _callerProxy.Verify(c => c.SendCoreAsync("Error", It.Is<object[]>(a => (string)a[0] == "Invalid dispute ID."), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task JoinDisputeGroup_BuyerCanJoin()
    {
        var (disputeId, buyerId, _) = await CreateDisputeAsync();
        SetupUser(buyerId);

        await _hub.JoinDisputeGroup(disputeId.ToString());

        _groups.Verify(g => g.AddToGroupAsync(It.IsAny<string>(), $"dispute:{disputeId}", It.IsAny<CancellationToken>()), Times.Once);
        _callerProxy.Verify(c => c.SendCoreAsync("JoinedDispute", It.Is<object[]>(a => (string)a[0] == disputeId.ToString()), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task JoinDisputeGroup_SellerCanJoin()
    {
        var (disputeId, _, sellerId) = await CreateDisputeAsync();
        SetupUser(sellerId);

        await _hub.JoinDisputeGroup(disputeId.ToString());

        _groups.Verify(g => g.AddToGroupAsync(It.IsAny<string>(), $"dispute:{disputeId}", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task JoinDisputeGroup_StrangerCannotJoin()
    {
        var (disputeId, _, _) = await CreateDisputeAsync();
        SetupUser(Guid.NewGuid());

        await _hub.JoinDisputeGroup(disputeId.ToString());

        _callerProxy.Verify(c => c.SendCoreAsync("Error", It.Is<object[]>(a => (string)a[0] == "Not authorized for this dispute."), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task JoinDisputeGroup_AdminCanJoin()
    {
        var (disputeId, _, _) = await CreateDisputeAsync();
        SetupUser(Guid.NewGuid(), isAdmin: true);

        await _hub.JoinDisputeGroup(disputeId.ToString());

        _groups.Verify(g => g.AddToGroupAsync(It.IsAny<string>(), $"dispute:{disputeId}", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SendMessage_BuyerMessage_BroadcastsToGroup()
    {
        var (disputeId, buyerId, _) = await CreateDisputeAsync();
        SetupUser(buyerId);

        await _hub.SendMessage(disputeId.ToString(), "Here is my evidence");

        _groupProxy.Verify(g => g.SendCoreAsync("NewMessage", It.Is<object[]>(a => a.Length == 1), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SendMessage_UnauthorizedUser_SendsError()
    {
        var (disputeId, _, _) = await CreateDisputeAsync();
        SetupUser(Guid.NewGuid());

        await _hub.SendMessage(disputeId.ToString(), "Hello");

        _callerProxy.Verify(c => c.SendCoreAsync("Error", It.Is<object[]>(a => (string)a[0] == "Not authorized for this dispute."), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SendMessage_EmptyMessage_SendsError()
    {
        var (disputeId, buyerId, _) = await CreateDisputeAsync();
        SetupUser(buyerId);

        await _hub.SendMessage(disputeId.ToString(), "   ");

        _callerProxy.Verify(c => c.SendCoreAsync("Error", It.Is<object[]>(a => (string)a[0] == "Message cannot be empty."), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task SendMessage_AdminMessage_BroadcastsToGroup()
    {
        var (disputeId, _, _) = await CreateDisputeAsync();
        SetupUser(Guid.NewGuid(), isAdmin: true);

        await _hub.SendMessage(disputeId.ToString(), "Admin ruling issued");

        _groupProxy.Verify(g => g.SendCoreAsync("NewMessage",
            It.Is<object[]>(a => a.Length == 1),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task LeaveDisputeGroup_RemovesFromGroup()
    {
        var disputeId = Guid.NewGuid();
        await _hub.LeaveDisputeGroup(disputeId.ToString());
        _groups.Verify(g => g.RemoveFromGroupAsync(It.IsAny<string>(), $"dispute:{disputeId}", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task NotifyDisputeStatusChange_BroadcastsStatus()
    {
        var disputeId = Guid.NewGuid();
        await _hub.NotifyDisputeStatusChange(disputeId.ToString(), "Resolved");
        _groupProxy.Verify(g => g.SendCoreAsync("DisputeStatusChanged", It.Is<object[]>(a => a.Length == 1), It.IsAny<CancellationToken>()), Times.Once);
    }

    // ── R1: userTyping ───────────────────────────────────────────────────

    [Fact]
    public async Task Typing_BroadcastsUserTypingToGroup()
    {
        var (disputeId, buyerId, _) = await CreateDisputeAsync();
        SetupUser(buyerId);

        await _hub.Typing(disputeId.ToString(), true);

        _groupProxy.Verify(g => g.SendCoreAsync("userTyping", It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Typing_UnauthorizedUser_SendsError()
    {
        var (disputeId, _, _) = await CreateDisputeAsync();
        SetupUser(Guid.NewGuid());

        await _hub.Typing(disputeId.ToString(), true);

        _callerProxy.Verify(c => c.SendCoreAsync("Error", It.Is<object[]>(a => (string)a[0] == "Not authorized for this dispute."), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task OnDisconnected_BroadcastsTypingFalseForJoinedDisputes()
    {
        var (disputeId, buyerId, _) = await CreateDisputeAsync();
        SetupUser(buyerId);
        _context.Setup(c => c.ConnectionId).Returns("conn-1");

        await _hub.JoinDisputeGroup(disputeId.ToString());
        await _hub.OnDisconnectedAsync(null);

        _groupProxy.Verify(g => g.SendCoreAsync("userTyping", It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    // ── R2: adminJoined ──────────────────────────────────────────────────

    [Fact]
    public async Task Join_AdminBroadcastsAdminJoined()
    {
        var (disputeId, _, _) = await CreateDisputeAsync();
        SetupUser(Guid.NewGuid(), isAdmin: true);

        await _hub.JoinDisputeGroup(disputeId.ToString());

        _groupProxy.Verify(g => g.SendCoreAsync("adminJoined", It.Is<object[]>(a => a.Length == 1), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Join_BuyerDoesNotBroadcastAdminJoined()
    {
        var (disputeId, buyerId, _) = await CreateDisputeAsync();
        SetupUser(buyerId);

        await _hub.JoinDisputeGroup(disputeId.ToString());

        _groupProxy.Verify(g => g.SendCoreAsync("adminJoined", It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ── R3: messageFlagged ───────────────────────────────────────────────

    [Fact]
    public async Task SendMessage_FlaggedMessage_BroadcastsMessageFlagged()
    {
        var (disputeId, buyerId, _) = await CreateDisputeAsync();
        SetupUser(buyerId);

        // Swap moderation to flag the message.
        var flaggedService = new DisputeService(
            _repository, _notificationService, _lockService.Object,
            new TestModerationService(), Mock.Of<ILogger<DisputeService>>());
        var flaggedHub = new DisputeChatHub(_repository, flaggedService, _escrowCtx, _logger.Object)
        {
            Context = _context.Object,
            Clients = _hubClients.Object,
            Groups = _groups.Object
        };

        await flaggedHub.SendMessage(disputeId.ToString(), "Contact me on WhatsApp: 08012345678");

        _groupProxy.Verify(g => g.SendCoreAsync("NewMessage", It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Once);
        _groupProxy.Verify(g => g.SendCoreAsync("messageFlagged", It.Is<object[]>(a => a.Length == 1), It.IsAny<CancellationToken>()), Times.Once);
    }

    private class TestModerationService : IModerationService
    {
        public ModerationResult Moderate(string message) => new(true, "off-platform contact");
    }

    // ── R4: chat:locked ──────────────────────────────────────────────────

    [Fact]
    public async Task SendMessage_ResolvedDispute_RejectsAndBroadcastsChatLocked()
    {
        var (disputeId, buyerId, _) = await CreateDisputeAsync();
        var dispute = await _repository.GetByIdAsync(disputeId);
        dispute!.Resolve(Guid.NewGuid(), "Final ruling", DisputeSeverity.ConfirmedFraud, FaultParty.SellerFault,
            "Final", DisputeResolutionType.SellerFull, 0, 10000, null);
        await _repository.UpdateAsync(dispute);
        SetupUser(buyerId);

        await _hub.SendMessage(disputeId.ToString(), "Can I appeal?");

        _callerProxy.Verify(c => c.SendCoreAsync("Error", It.Is<object[]>(a => ((string)a[0]!).Contains("locked", StringComparison.OrdinalIgnoreCase)), It.IsAny<CancellationToken>()), Times.Once);
        _groupProxy.Verify(g => g.SendCoreAsync("chat:locked", It.Is<object[]>(a => a.Length == 1), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task LockChat_Admin_BroadcastsChatLocked()
    {
        var disputeId = Guid.NewGuid();
        SetupUser(Guid.NewGuid(), isAdmin: true);

        await _hub.LockChat(disputeId.ToString());

        _groupProxy.Verify(g => g.SendCoreAsync("chat:locked", It.Is<object[]>(a => a.Length == 1), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task LockChat_NonAdmin_SendsError()
    {
        var disputeId = Guid.NewGuid();
        SetupUser(Guid.NewGuid());

        await _hub.LockChat(disputeId.ToString());

        _callerProxy.Verify(c => c.SendCoreAsync("Error", It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Once);
        _groupProxy.Verify(g => g.SendCoreAsync("chat:locked", It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task NotifyDisputeStatusChange_TerminalStatus_BroadcastsChatLocked()
    {
        var disputeId = Guid.NewGuid();
        await _hub.NotifyDisputeStatusChange(disputeId.ToString(), "Dismissed");
        _groupProxy.Verify(g => g.SendCoreAsync("chat:locked", It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task NotifyDisputeStatusChange_OpenStatus_DoesNotBroadcastChatLocked()
    {
        var disputeId = Guid.NewGuid();
        await _hub.NotifyDisputeStatusChange(disputeId.ToString(), "Open");
        _groupProxy.Verify(g => g.SendCoreAsync("chat:locked", It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    // ── R5: rate limiting ────────────────────────────────────────────────

    [Fact]
    public async Task SendMessage_RateLimited_SendsError()
    {
        var (disputeId, buyerId, _) = await CreateDisputeAsync();
        SetupUser(buyerId);

        var redis = new Mock<IConnectionMultiplexer>();
        var db = new Mock<IDatabase>();
        db.Setup(d => d.ScriptEvaluateAsync(
                It.IsAny<string>(), It.IsAny<RedisKey[]>(), It.IsAny<RedisValue[]>(), It.IsAny<CommandFlags>()))
            .ReturnsAsync(RedisResult.Create(0L));
        redis.Setup(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object?>()))
            .Returns(db.Object);
        var limiter = new SlidingWindowRateLimiter(redis.Object, Mock.Of<ILogger<SlidingWindowRateLimiter>>());
        var limitedHub = new DisputeChatHub(_repository, _disputeService, _escrowCtx, _logger.Object, limiter)
        {
            Context = _context.Object,
            Clients = _hubClients.Object,
            Groups = _groups.Object
        };

        await limitedHub.SendMessage(disputeId.ToString(), "spam");

        _callerProxy.Verify(c => c.SendCoreAsync("Error", It.Is<object[]>(a => ((string)a[0]!).Contains("slow down", StringComparison.OrdinalIgnoreCase)), It.IsAny<CancellationToken>()), Times.Once);
        _groupProxy.Verify(g => g.SendCoreAsync("NewMessage", It.IsAny<object[]>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
