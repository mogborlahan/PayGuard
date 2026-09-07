using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Identity.Domain;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Payments.Infrastructure;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Extensions;
using PayGuard.Web.Controllers;
using PayGuard.Web.DTOs;
using PayGuard.Web.Hubs;

namespace PayGuard.Web.Tests;

public class TransactionsControllerTests
{
    private readonly Mock<EscrowService> _escrowService;
    private readonly Mock<IHubContext<TransactionHub>> _hubContext = new();
    private readonly Mock<IHubClients> _hubClients = new();
    private readonly Mock<IClientProxy> _clientProxy = new();

    private readonly Guid _transactionId = Guid.NewGuid();
    private readonly Guid _sellerId = Guid.NewGuid();
    private readonly Guid _adminId = Guid.NewGuid();

    public TransactionsControllerTests()
    {
        _escrowService = CreateEscrowServiceMock();

        // Set up SignalR hub context mock: Clients.Group(...).SendCoreAsync(...)
        _hubContext
            .Setup(h => h.Clients)
            .Returns(_hubClients.Object);

        _hubClients
            .Setup(c => c.Group(It.IsAny<string>()))
            .Returns(_clientProxy.Object);

        _clientProxy
            .Setup(p => p.SendCoreAsync(
                It.IsAny<string>(),
                It.IsAny<object?[]>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    // ── Helpers ──────────────────────────────────────────────────────────

    private TransactionsController CreateController()
    {
        // The controller cancels the linked payment link when a transaction is cancelled.
        // A mock service is fine — the cancellation hook is best-effort bookkeeping.
        var linkConfig = new Mock<IConfiguration>();
        linkConfig.Setup(c => c["PaymentLink:SigningKey"]).Returns("test-signing-key-for-unit-tests");
        var feeConfigProvider = new AdapterConfigurationProvider(_ => Task.FromResult<string?>(null));
        var paymentLinkService = new Mock<PaymentLinkService>(
            Mock.Of<PayGuard.Payments.Application.IPaymentLinkRepository>(),
            Mock.Of<PayGuard.Shared.Abstractions.IEventBus>(),
            linkConfig.Object,
            feeConfigProvider,
            Mock.Of<ILogger<PaymentLinkService>>());

        var controller = new TransactionsController(
            _escrowService.Object,
            _hubContext.Object,
            CreateUserManagerMock().Object,
            paymentLinkService.Object,
            CreateDisputeServiceMock(),
            Mock.Of<ILogger<TransactionsController>>());

        // Set the user principal with an admin user ID claim
        var identity = new System.Security.Claims.ClaimsIdentity(new[]
        {
            new System.Security.Claims.Claim(
                System.Security.Claims.ClaimTypes.NameIdentifier, _adminId.ToString())
        }, "test");

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new System.Security.Claims.ClaimsPrincipal(identity)
            }
        };

        return controller;
    }

    // ── Create Tests (seller-only gate via [RequireRole]) ────────────────
    // The gate itself is enforced by the RequireRoleAttribute action filter
    // (see RequireRoleAttributeTests) at the pipeline level — the direct method
    // invocation here verifies the endpoint carries the seller-only attribute.

    [Fact]
    public void Create_HasRequireRoleSellerAttribute()
    {
        var method = typeof(TransactionsController).GetMethod(nameof(TransactionsController.Create))!;
        var attribute = method.GetCustomAttribute<PayGuard.Web.Middleware.RequireRoleAttribute>();
        Assert.NotNull(attribute);
        Assert.Equal("Seller", attribute!.RequiredRole);
    }

    [Fact]
    public async Task Create_WhenServiceSucceeds_ReturnsOk()
    {
        var txResult = new TransactionResult(
            _transactionId, "PG-250701-ABCD", "Created",
            1000m, "NGN", "Test transaction",
            DateTime.UtcNow, null, null, null);

        _escrowService
            .Setup(e => e.CreateTransactionAsync(It.IsAny<CreateTransactionCommand>()))
            .ReturnsAsync(Result.Success(txResult));

        var controller = CreateController();

        var result = await controller.Create(new CreateTransactionRequest(
            _sellerId, 1000m, "NGN", "Test item", 7));

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.Same(txResult, okResult.Value);
    }

    /// <summary>
    /// The buyer's dispute reason is surfaced verbatim to the seller, the admin
    /// workspace and the audit trail — a missing reason must fail fast (before any
    /// escrow/dispute interaction) instead of persisting a generic placeholder
    /// that robs everyone of the context they need to resolve the case.
    /// </summary>
    [Fact]
    public async Task Dispute_WhenReasonMissing_ReturnsBadRequest()
    {
        var controller = CreateController();

        var result = await controller.Dispute(_transactionId, new OpenDisputeRequest("   "));

        Assert.IsType<BadRequestObjectResult>(result);
    }

    /// <summary>
    /// Creates a mockable UserManager. Moq cannot proxy UserManager via Mock.Of&lt;T&gt;()
    /// (its constructor can't be satisfied by Castle), so we supply explicit ctor args.
    /// </summary>
    private static Mock<UserManager<ApplicationUser>> CreateUserManagerMock()
    {
        return new Mock<UserManager<ApplicationUser>>(
            Mock.Of<IUserStore<ApplicationUser>>(),
            Mock.Of<IOptions<IdentityOptions>>(),
            new PasswordHasher<ApplicationUser>(),
            Array.Empty<IUserValidator<ApplicationUser>>(),
            Array.Empty<IPasswordValidator<ApplicationUser>>(),
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            Mock.Of<IServiceProvider>(),
            Mock.Of<ILogger<UserManager<ApplicationUser>>>());
    }

    /// <summary>
    /// Creates a mocked DisputeService. These controller tests exercise escrow
    /// actions only, so the dispute dependency just needs to be constructible.
    /// </summary>
    private static DisputeService CreateDisputeServiceMock()
    {
        var disputeCtx = new DisputeDbContext(new DbContextOptionsBuilder<DisputeDbContext>().Options);
        var disputeRepo = new DisputeRepository(disputeCtx);
        var notifCtx = new NotificationDbContext(new DbContextOptionsBuilder<NotificationDbContext>().Options);
        var notifPrefRepo = new NotificationPreferenceRepository(notifCtx);
        var deviceTokenRepo = new DeviceTokenRepository(notifCtx);
        var pushService = new FirebasePushService(
            Microsoft.Extensions.Options.Options.Create(new FirebaseOptions()),
            deviceTokenRepo,
            Mock.Of<ILogger<FirebasePushService>>());
        var notifService = new NotificationService(
            new NotificationRepository(notifCtx), notifPrefRepo, pushService,
            Mock.Of<ILogger<NotificationService>>());
        return new Mock<DisputeService>(
            disputeRepo, notifService, Mock.Of<IDistributedLockService>(),
            Mock.Of<ILogger<DisputeService>>()).Object;
    }

    /// <summary>
    /// Creates a mocked EscrowService with all required dependencies wired up.
    /// </summary>
    private static Mock<EscrowService> CreateEscrowServiceMock()
    {
        var escrowCtx = new EscrowDbContext(new DbContextOptionsBuilder<EscrowDbContext>().Options);
        var escrowRepo = new EscrowRepository(escrowCtx);

        var notifCtx = new NotificationDbContext(new DbContextOptionsBuilder<NotificationDbContext>().Options);
        var notifRepo = new NotificationRepository(notifCtx);
        var notifPrefRepo = new NotificationPreferenceRepository(notifCtx);
        var deviceTokenRepo = new DeviceTokenRepository(notifCtx);
        var pushService = new FirebasePushService(
            Microsoft.Extensions.Options.Options.Create(new FirebaseOptions()),
            deviceTokenRepo,
            Mock.Of<ILogger<FirebasePushService>>());
        var notifService = new NotificationService(notifRepo, notifPrefRepo, pushService, Mock.Of<ILogger<NotificationService>>());

        var escrowMock = new Mock<EscrowService>(
            escrowRepo, Mock.Of<IDistributedLockService>(),
            notifService, Mock.Of<IEventBus>(),
            new FraudDetectionService(Mock.Of<ILogger<FraudDetectionService>>()),
            Mock.Of<IKycStatusCheck>(),
            Mock.Of<IKillSwitchCheck>(),
            Mock.Of<ISettlementService>(),
            new Mock<EscrowRuleOverrideService>(escrowCtx, Mock.Of<ILogger<EscrowRuleOverrideService>>()).Object,
            escrowCtx,
            Mock.Of<ILogger<EscrowService>>());

        return escrowMock;
    }

    private static TransactionDetailResult MakeTransactionDetail(
        Guid id, Guid sellerId, string status = "Delivered",
        decimal amount = 1000m, string currency = "NGN", string reference = "PG-250701-ABCD")
    {
        return new TransactionDetailResult(
            Id: id,
            Reference: reference,
            Status: status,
            Amount: amount,
            Currency: currency,
            Description: "Test transaction",
            TimelineDays: 7,
            BuyerId: Guid.NewGuid(),
            SellerId: sellerId,
            CreatedAt: DateTime.UtcNow.AddDays(-5),
            FundedAt: DateTime.UtcNow.AddDays(-4),
            DeliveredAt: DateTime.UtcNow.AddDays(-3),
            ReleasedAt: null,
            CancelledAt: null,
            RefundedAt: null,
            DisputeId: null,
            Events: []);
    }

    // ── AutoRelease Tests ────────────────────────────────────────────────

    [Fact]
    public async Task AutoRelease_WhenAdminReleaseSucceeds_SendsNotification()
    {
        // Arrange
        var txResult = new TransactionResult(
            _transactionId, "PG-250701-ABCD", "Delivered",
            1000m, "NGN", "Test transaction",
            DateTime.UtcNow, DateTime.UtcNow, DateTime.UtcNow, null);

        var detail = MakeTransactionDetail(_transactionId, _sellerId);

        _escrowService
            .Setup(e => e.AdminReleaseFundsAsync(_transactionId, It.IsAny<string>()))
            .ReturnsAsync(Result.Success(txResult));

        _escrowService
            .Setup(e => e.GetTransactionAsync(_transactionId))
            .ReturnsAsync(Result.Success(detail));

        var controller = CreateController();

        // Act
        var result = await controller.AutoRelease(_transactionId);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.Same(txResult, okResult.Value);

        // Verify SignalR notification was sent
        _clientProxy.Verify(p => p.SendCoreAsync(
            "TransactionUpdated",
            It.Is<object?[]>(args => args.Length == 1 && args[0] != null),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AutoRelease_WhenTransactionNotFound_ReturnsBadRequest()
    {
        // Arrange
        _escrowService
            .Setup(e => e.AdminReleaseFundsAsync(_transactionId, It.IsAny<string>()))
            .ReturnsAsync(Result.Failure<TransactionResult>("Transaction not found"));

        var controller = CreateController();

        // Act
        var result = await controller.AutoRelease(_transactionId);

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        var error = Assert.IsType<ErrorResponse>(badRequest.Value);
        Assert.Equal(400, error.StatusCode);
        Assert.Contains("Transaction not found", error.Error);
    }

    [Fact]
    public async Task AutoRelease_WhenStatusTransitionInvalid_ReturnsBadRequest()
    {
        // Arrange
        _escrowService
            .Setup(e => e.AdminReleaseFundsAsync(_transactionId, It.IsAny<string>()))
            .ReturnsAsync(Result.Failure<TransactionResult>("Invalid state transition: cannot release transaction in status 'Created'"));

        var controller = CreateController();

        // Act
        var result = await controller.AutoRelease(_transactionId);

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        var error = Assert.IsType<ErrorResponse>(badRequest.Value);
        Assert.Equal(400, error.StatusCode);
        Assert.Contains("Invalid state transition", error.Error);
    }

    [Fact]
    public async Task AutoRelease_WhenGetTransactionDetailFails_StillReturnsOkAndSendsNotification()
    {
        // Arrange — AdminReleaseFundsAsync succeeds but GetTransactionAsync fails
        var txResult = new TransactionResult(
            _transactionId, "PG-250701-ABCD", "Delivered",
            1000m, "NGN", "Test transaction",
            DateTime.UtcNow, DateTime.UtcNow, DateTime.UtcNow, null);

        _escrowService
            .Setup(e => e.AdminReleaseFundsAsync(_transactionId, It.IsAny<string>()))
            .ReturnsAsync(Result.Success(txResult));

        // GetTransactionAsync returns failure
        _escrowService
            .Setup(e => e.GetTransactionAsync(_transactionId))
            .ReturnsAsync(Result.Failure<TransactionDetailResult>("Transaction not found"));

        var controller = CreateController();

        // Act
        var result = await controller.AutoRelease(_transactionId);

        // Assert — API still returns Ok because the release itself succeeded
        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.Same(txResult, okResult.Value);

        // SignalR notification should still be sent
        _clientProxy.Verify(p => p.SendCoreAsync(
            "TransactionUpdated",
            It.Is<object?[]>(args => args.Length == 1 && args[0] != null),
            It.IsAny<CancellationToken>()), Times.Once);
    }
}
