using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using PayGuard.Identity.Domain;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Extensions;
using PayGuard.Wallet.Application;
using PayGuard.Wallet.Infrastructure;
using PayGuard.Web.Controllers;
using PayGuard.Web.DTOs;
using PayGuard.Web.Hubs;

namespace PayGuard.Web.Tests;

public class TransactionsControllerTests
{
    private readonly Mock<EscrowService> _escrowService;
    private readonly Mock<WalletService> _walletService;
    private readonly Mock<IHubContext<TransactionHub>> _hubContext = new();
    private readonly Mock<IHubClients> _hubClients = new();
    private readonly Mock<IClientProxy> _clientProxy = new();

    private readonly Guid _transactionId = Guid.NewGuid();
    private readonly Guid _sellerId = Guid.NewGuid();
    private readonly Guid _adminId = Guid.NewGuid();

    public TransactionsControllerTests()
    {
        var repos = CreateServiceMocks();
        _escrowService = repos.escrowMock;
        _walletService = repos.walletMock;

        // Set up SignalR hub context mock: Clients.Group(...).SendCoreAsync(...)
        // Note: IClientProxy.SendAsync is an extension method (ClientProxyExtensions),
        // so we mock the underlying interface method SendCoreAsync instead.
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
        var controller = new TransactionsController(
            _escrowService.Object,
            _walletService.Object,
            _hubContext.Object,
            Mock.Of<UserManager<ApplicationUser>>());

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

    /// <summary>
    /// Creates mocked EscrowService and WalletService with all required
    /// DbContext and repository dependencies wired up.
    /// </summary>
    private static (Mock<EscrowService> escrowMock, Mock<WalletService> walletMock) CreateServiceMocks()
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

        var walletCtx = new WalletDbContext(new DbContextOptionsBuilder<WalletDbContext>().Options);
        var walletRepo = new WalletRepository(walletCtx);

        var escrowMock = new Mock<EscrowService>(
            escrowRepo, Mock.Of<IDistributedLockService>(),
            notifService, Mock.Of<IEventBus>(),
            new FraudDetectionService(Mock.Of<ILogger<FraudDetectionService>>()),
            Mock.Of<ILogger<EscrowService>>());

        var walletMock = new Mock<WalletService>(
            walletRepo, Mock.Of<IDistributedLockService>());

        return (escrowMock, walletMock);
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
    public async Task AutoRelease_WhenAdminReleaseSucceeds_CreditsSellerWalletAndSendsNotification()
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

        _walletService
            .Setup(w => w.CreditAsync(It.IsAny<CreditWalletCommand>()))
            .ReturnsAsync(Result.Success(new WalletResult(
                Guid.NewGuid(), 1000m, null, null, "NGN", "Active", DateTime.UtcNow)));

        var controller = CreateController();

        // Act
        var result = await controller.AutoRelease(_transactionId);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.Same(txResult, okResult.Value);

        // Verify wallet was credited to the seller with ARL reference prefix
        _walletService.Verify(w => w.CreditAsync(It.Is<CreditWalletCommand>(c =>
            c.UserId == _sellerId &&
            c.Amount == 1000m &&
            c.Currency == "NGN" &&
            c.Reference!.StartsWith("ARL-"))), Times.Once);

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

        // Wallet should NOT be credited on failure
        _walletService.Verify(w => w.CreditAsync(It.IsAny<CreditWalletCommand>()), Times.Never);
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

        _walletService.Verify(w => w.CreditAsync(It.IsAny<CreditWalletCommand>()), Times.Never);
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

        // Wallet should NOT be credited (detail fetch failed, so we have no seller info)
        _walletService.Verify(w => w.CreditAsync(It.IsAny<CreditWalletCommand>()), Times.Never);

        // SignalR notification should still be sent
        _clientProxy.Verify(p => p.SendCoreAsync(
            "TransactionUpdated",
            It.Is<object?[]>(args => args.Length == 1 && args[0] != null),
            It.IsAny<CancellationToken>()), Times.Once);
    }
}
