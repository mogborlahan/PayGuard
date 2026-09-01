using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.Notifications.Infrastructure;
using PayGuard.Payments.Application;
using PayGuard.Payments.Domain;
using PayGuard.Shared.DTOs;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Web.Controllers;
using PayGuard.Web.Middleware;
using PayGuard.Web.Models;

namespace PayGuard.Web.Tests.Controllers;

public class PaymentLinksControllerTests
{
    private readonly Mock<PaymentLinkService> _paymentLinkService;
    private readonly Mock<EscrowService> _escrowService;
    private readonly Mock<UserManager<ApplicationUser>> _userManager;
    private readonly Mock<ILogger<PaymentLinksController>> _logger;
    private readonly PaymentLinksController _controller;

    private static readonly Guid SellerUserId = Guid.NewGuid();
    private static readonly Guid BuyerUserId = Guid.NewGuid();
    private static readonly string TestBuyerEscrowId = PayGuard.Shared.Infrastructure.EscrowIdGenerator.Generate();

    public PaymentLinksControllerTests()
    {
        var linkConfig = new Mock<IConfiguration>();
        linkConfig.Setup(c => c["PaymentLink:SigningKey"]).Returns("test-signing-key-for-unit-tests");

        // Config registry provider returning null values → GetIntAsync falls back
        // to the 100 bps (1%) default inside PaymentLinkService.
        var feeConfigProvider = new AdapterConfigurationProvider(_ => Task.FromResult<string?>(null));

        _paymentLinkService = new Mock<PaymentLinkService>(
            Mock.Of<PayGuard.Payments.Application.IPaymentLinkRepository>(),
            Mock.Of<PayGuard.Shared.Abstractions.IEventBus>(),
            linkConfig.Object,
            feeConfigProvider,
            Mock.Of<ILogger<PaymentLinkService>>());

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

        _escrowService = new Mock<EscrowService>(
            escrowRepo, Mock.Of<IDistributedLockService>(),
            notifService, Mock.Of<IEventBus>(),
            new FraudDetectionService(Mock.Of<ILogger<FraudDetectionService>>()),
            Mock.Of<IKycStatusCheck>(),
            Mock.Of<IKillSwitchCheck>(),
            Mock.Of<ISettlementService>(),
            new EscrowRuleOverrideService(escrowCtx, Mock.Of<ILogger<EscrowRuleOverrideService>>()),
            escrowCtx,
            Mock.Of<ILogger<EscrowService>>());

        var userStore = Mock.Of<IUserStore<ApplicationUser>>();
        var identityOptions = Mock.Of<IOptions<IdentityOptions>>();
        var passwordHasher = Mock.Of<IPasswordHasher<ApplicationUser>>();
        var userValidators = new List<IUserValidator<ApplicationUser>>();
        var passwordValidators = new List<IPasswordValidator<ApplicationUser>>();
        var keyNormalizer = Mock.Of<ILookupNormalizer>();
        var errorDescriber = new IdentityErrorDescriber();
        var serviceProvider = Mock.Of<IServiceProvider>();
        var userManagerLogger = Mock.Of<ILogger<UserManager<ApplicationUser>>>();

        _userManager = new Mock<UserManager<ApplicationUser>>(
            userStore, identityOptions, passwordHasher,
            userValidators, passwordValidators, keyNormalizer,
            errorDescriber, serviceProvider, userManagerLogger);

        // Generate valid EscrowIds that pass checksum validation
        var sellerEscrowId = PayGuard.Shared.Infrastructure.EscrowIdGenerator.Generate();
        var buyerEscrowId = TestBuyerEscrowId;

        // Set up UserManager to return valid users with KYC + EscrowID
        var testSeller = new ApplicationUser
        {
            Id = SellerUserId,
            KYCStatus = Shared.Enums.KYCStatus.Verified,
            BvnVerified = true,
            BankAccountNumber = "0123456789",
            EscrowId = sellerEscrowId,
            FirstName = "Test",
            LastName = "Seller"
        };
        var testBuyer = new ApplicationUser
        {
            Id = BuyerUserId,
            KYCStatus = Shared.Enums.KYCStatus.Verified,
            BvnVerified = true,
            BankAccountNumber = "9876543210",
            EscrowId = buyerEscrowId,
            BuyerEscrowId = buyerEscrowId,
            FirstName = "Test",
            LastName = "Buyer"
        };

        _userManager.Setup(m => m.FindByIdAsync(SellerUserId.ToString()))
            .ReturnsAsync(testSeller);
        _userManager.Setup(m => m.FindByIdAsync(BuyerUserId.ToString()))
            .ReturnsAsync(testBuyer);

        // Users IQueryable backed by in-memory DbContext for EF Core async query support
        var identityOptionsInMemory = new DbContextOptionsBuilder<PayGuard.Identity.Infrastructure.IdentityDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        var identityCtx = new PayGuard.Identity.Infrastructure.IdentityDbContext(identityOptionsInMemory);
        identityCtx.Users.AddRange(testSeller, testBuyer);
        identityCtx.SaveChanges();
        _userManager.Setup(m => m.Users).Returns(identityCtx.Users);

        _logger = new Mock<ILogger<PaymentLinksController>>();
        _controller = new PaymentLinksController(
            _paymentLinkService.Object, _escrowService.Object, escrowRepo, _userManager.Object, _logger.Object);

        // Set up a default authenticated user
        SetupUser(SellerUserId, "Seller");
    }

    private void SetupUser(Guid userId, string role)
    {
        var claims = new List<System.Security.Claims.Claim>
        {
            new(System.Security.Claims.ClaimTypes.NameIdentifier, userId.ToString()),
            new(System.Security.Claims.ClaimTypes.Role, role)
        };
        var identity = new System.Security.Claims.ClaimsIdentity(claims, "TestAuth");
        var principal = new System.Security.Claims.ClaimsPrincipal(identity);

        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal }
        };
    }

    private static PaymentLinkResult MakeLinkResult(PaymentLinkStatus status = PaymentLinkStatus.Active)
    {
        return new PaymentLinkResult(
            Guid.NewGuid(), SellerUserId, "Test Item", "Detailed description for test item", "Electronics", 48,
            1, 1000m,
            1000m, 10m, 1010m, 10m, 990m, 20m,
            "NGN", status.ToString(), "/pay/testtoken123", 0,
            DateTime.UtcNow, DateTime.UtcNow.AddDays(7), null, null, null);
    }

    // ── CreateLink ─────────────────────────────────────────────────────────

    [Fact]
    public async Task CreateLink_WhenValid_ReturnsOk()
    {
        // Arrange
        var linkResult = MakeLinkResult();
        _paymentLinkService.Setup(s => s.CreateLinkAsync(It.IsAny<CreatePaymentLinkCommand>()))
            .ReturnsAsync(Result.Success(linkResult));

        var request = new CreatePaymentLinkRequest(
            "Test Item", "Detailed description for test item", "Electronics", 1, 1000m, "NGN", null, 48)
        {
            BuyerPublicId = TestBuyerEscrowId
        };

        // Act
        var response = await _controller.CreateLink(request);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(response);
        var result = Assert.IsType<PaymentLinkResult>(okResult.Value);
        Assert.Equal("Test Item", result.Description);
        Assert.Equal(1000m, result.EscrowAmount);
    }

    [Fact]
    public async Task CreateLink_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        _paymentLinkService.Setup(s => s.CreateLinkAsync(It.IsAny<CreatePaymentLinkCommand>()))
            .ReturnsAsync(Result.Failure<PaymentLinkResult>("Quantity must be greater than zero"));

        var request = new CreatePaymentLinkRequest("Test", "Detailed description for test", "Electronics", 0, 1000m, "NGN", null, 48)
        {
            BuyerPublicId = TestBuyerEscrowId
        };

        // Act
        var response = await _controller.CreateLink(request);

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(response);
        var error = Assert.IsType<ErrorResponse>(badRequest.Value);
        Assert.Contains("Quantity must be greater than zero", error.Error);
    }

    // ── GetLink ────────────────────────────────────────────────────────────

    [Fact]
    public async Task GetLink_WhenFound_ReturnsOk()
    {
        // Arrange
        var linkResult = MakeLinkResult();
        _paymentLinkService.Setup(s => s.GetLinkAsync("valid-token"))
            .ReturnsAsync(Result.Success(linkResult));

        // Act
        var response = await _controller.GetLink("valid-token");

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(response);
        var result = Assert.IsType<PaymentLinkResult>(okResult.Value);
        Assert.Equal("Test Item", result.Description);
    }

    [Fact]
    public async Task GetLink_WhenNotFound_ReturnsNotFound()
    {
        // Arrange
        _paymentLinkService.Setup(s => s.GetLinkAsync("invalid"))
            .ReturnsAsync(Result.Failure<PaymentLinkResult>("Payment link not found"));

        // Act
        var response = await _controller.GetLink("invalid");

        // Assert
        var notFound = Assert.IsType<NotFoundObjectResult>(response);
        var error = Assert.IsType<ErrorResponse>(notFound.Value);
        Assert.Contains("Payment link not found", error.Error);
    }

    [Fact]
    public async Task GetLink_WhenAuthenticatedUserHasIncompleteKyc_ReturnsForbidden()
    {
        // Arrange — an authenticated user whose KYC components are incomplete
        // (no payout bank account) must NOT be able to verify a payment link.
        const string incompleteUserId = "00000000-0000-0000-0000-0000000000aa";
        var incompleteBuyer = new ApplicationUser
        {
            Id = Guid.Parse(incompleteUserId),
            KYCStatus = Shared.Enums.KYCStatus.Pending,
            BvnVerified = true,
            FirstName = "Incomplete",
            LastName = "Buyer"
        };
        _userManager.Setup(m => m.FindByIdAsync(incompleteUserId))
            .ReturnsAsync(incompleteBuyer);
        SetupUser(Guid.Parse(incompleteUserId), "Buyer");

        _paymentLinkService.Setup(s => s.GetLinkAsync("valid-token"))
            .ReturnsAsync(Result.Success(MakeLinkResult()));

        // Act
        var response = await _controller.GetLink("valid-token");

        // Assert — denied before the link is even fetched
        var statusCode = Assert.IsType<ObjectResult>(response);
        Assert.Equal(403, statusCode.StatusCode);
        var error = Assert.IsType<ErrorResponse>(statusCode.Value);
        Assert.Contains("KYC verification", error.Error);
        _paymentLinkService.Verify(s => s.GetLinkAsync(It.IsAny<string>()), Times.Never);
    }

    // ── RedeemLink ─────────────────────────────────────────────────────────

    [Fact]
    public async Task RedeemLink_WhenSellerRedeemsOwnLink_ReturnsBadRequest()
    {
        // Arrange — user is the seller of this link
        var linkResult = MakeLinkResult();
        _paymentLinkService.Setup(s => s.GetLinkAsync("token"))
            .ReturnsAsync(Result.Success(linkResult));

        // Act — SellerUserId is the current user AND the link's seller
        var response = await _controller.RedeemLink("token");

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(response);
        var error = Assert.IsType<ErrorResponse>(badRequest.Value);
        Assert.Contains("You cannot redeem your own payment link", error.Error);
    }

    [Fact]
    public async Task RedeemLink_WhenBuyerRedeems_CreatesEscrowAndMarksRedeemed()
    {
        // Arrange — user is a buyer (different from the link's seller)
        SetupUser(BuyerUserId, "Buyer");

        var linkResult = MakeLinkResult();
        _paymentLinkService.Setup(s => s.GetLinkAsync("token"))
            .ReturnsAsync(Result.Success(linkResult));

        var txnResult = new TransactionResult(
            Guid.NewGuid(), "PG-REF-001", "AwaitingFunding", 1000m, "NGN", "Escrow",
            DateTime.UtcNow, null, null, null);

        _escrowService.Setup(s => s.CreateTransactionAsync(It.IsAny<CreateTransactionCommand>()))
            .ReturnsAsync(Result.Success(txnResult));

        _paymentLinkService.Setup(s => s.RedeemLinkAsync("token", BuyerUserId, txnResult.Id))
            .ReturnsAsync(Result.Success(linkResult));

        // Act
        var response = await _controller.RedeemLink("token");

        // Assert — since this is not a form post, should return JSON
        var okResult = Assert.IsType<OkObjectResult>(response);
        var value = okResult.Value!;
        var vt = value.GetType();
        Assert.Equal(txnResult.Id, vt.GetProperty("transactionId")!.GetValue(value));
        Assert.Equal(txnResult.Reference, vt.GetProperty("reference")!.GetValue(value));
        Assert.Equal("awaiting_payment", vt.GetProperty("status")!.GetValue(value));
    }

    [Fact]
    public async Task RedeemLink_WhenFormPost_RedirectsToLandingPage()
    {
        // Arrange — user is buyer, simulate form content type
        SetupUser(BuyerUserId, "Buyer");

        var linkResult = MakeLinkResult();
        _paymentLinkService.Setup(s => s.GetLinkAsync("token"))
            .ReturnsAsync(Result.Success(linkResult));

        var txnResult = new TransactionResult(
            Guid.NewGuid(), "PG-REF-002", "AwaitingFunding", 1000m, "NGN", "Escrow",
            DateTime.UtcNow, null, null, null);

        _escrowService.Setup(s => s.CreateTransactionAsync(It.IsAny<CreateTransactionCommand>()))
            .ReturnsAsync(Result.Success(txnResult));

        _paymentLinkService.Setup(s => s.RedeemLinkAsync("token", BuyerUserId, txnResult.Id))
            .ReturnsAsync(Result.Success(linkResult));

        // Set form content type on the request
        _controller.ControllerContext.HttpContext.Request.ContentType = "application/x-www-form-urlencoded";

        // Act
        var response = await _controller.RedeemLink("token");

        // Assert — redirect to landing page
        var redirectResult = Assert.IsType<RedirectResult>(response);
        Assert.Contains($"/pay/token?success=true&txn={txnResult.Id:N}", redirectResult.Url);
    }

    // ── GetSellerLinks ─────────────────────────────────────────────────────

    [Fact]
    public async Task GetSellerLinks_ReturnsList()
    {
        // Arrange
        var links = new List<PaymentLinkListItemResult>
        {
            new(Guid.NewGuid(), "Link1", "Electronics", 1010m, 1000m, "NGN", "Active", 0,
                DateTime.UtcNow, DateTime.UtcNow.AddDays(7), null, null, "/pay/token1"),
            new(Guid.NewGuid(), "Link2", "Fashion", 2020m, 2000m, "NGN", "Active", 5,
                DateTime.UtcNow, DateTime.UtcNow.AddDays(14), null, null, "/pay/token2"),
        };

        _paymentLinkService.Setup(s => s.GetSellerLinksAsync(SellerUserId, null))
            .ReturnsAsync(Result.Success<IReadOnlyList<PaymentLinkListItemResult>>(links));

        // Act
        var response = await _controller.GetSellerLinks(null);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(response);
        var result = Assert.IsType<List<PaymentLinkListItemResult>>(okResult.Value);
        Assert.Equal(2, result.Count);
    }

    // ── GetAnalytics ───────────────────────────────────────────────────────

    [Fact]
    public async Task GetAnalytics_ReturnsAnalytics()
    {
        // Arrange
        var analytics = new PaymentLinkAnalyticsResult(
            5, 2, 1, 1, 10, 2, 20.0, 5000m, 100m);
        _paymentLinkService.Setup(s => s.GetAnalyticsAsync(SellerUserId))
            .ReturnsAsync(Result.Success(analytics));

        // Act
        var response = await _controller.GetAnalytics();

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(response);
        var result = Assert.IsType<PaymentLinkAnalyticsResult>(okResult.Value);
        Assert.Equal(5, result.TotalLinks);
        Assert.Equal(20.0, result.ConversionRate);
    }

    // ── CancelLink ─────────────────────────────────────────────────────────

    [Fact]
    public async Task CancelLink_WhenOwner_ReturnsOk()
    {
        // Arrange
        _paymentLinkService.Setup(s => s.CancelLinkAsync(It.IsAny<Guid>(), SellerUserId))
            .ReturnsAsync(Result.Success());

        // Act
        var response = await _controller.CancelLink(Guid.NewGuid());

        // Assert
        Assert.IsType<OkObjectResult>(response);
    }

    [Fact]
    public async Task CancelLink_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        _paymentLinkService.Setup(s => s.CancelLinkAsync(It.IsAny<Guid>(), SellerUserId))
            .ReturnsAsync(Result.Failure("Cannot cancel"));

        // Act
        var response = await _controller.CancelLink(Guid.NewGuid());

        // Assert
        Assert.IsType<BadRequestObjectResult>(response);
    }

    // ── LandingPage ────────────────────────────────────────────────────────

    [Fact]
    public async Task LandingPage_WhenLinkFound_ReturnsView()
    {
        // Arrange
        var linkResult = MakeLinkResult();
        _paymentLinkService.Setup(s => s.GetLinkAsync("token"))
            .ReturnsAsync(Result.Success(linkResult));

        // Act
        var response = await _controller.LandingPage("token", null, null);

        // Assert
        var viewResult = Assert.IsType<ViewResult>(response);
        Assert.Equal("PaymentLinkLanding", viewResult.ViewName);
        var model = Assert.IsType<PaymentLinkLandingViewModel>(viewResult.Model);
        Assert.False(model.RedeemedSuccessfully);
        Assert.Null(model.TransactionId);
    }

    [Fact]
    public async Task LandingPage_WhenLinkNotFound_ReturnsErrorView()
    {
        // Arrange
        _paymentLinkService.Setup(s => s.GetLinkAsync("invalid"))
            .ReturnsAsync(Result.Failure<PaymentLinkResult>("Payment link not found"));

        // Act
        var response = await _controller.LandingPage("invalid", null, null);

        // Assert
        var viewResult = Assert.IsType<ViewResult>(response);
        Assert.Equal("PaymentLinkError", viewResult.ViewName);
        var model = Assert.IsType<ErrorResponse>(viewResult.Model);
        Assert.Contains("Payment link not found", model.Error);
    }

    [Fact]
    public async Task LandingPage_WhenBuyerMismatch_ReturnsErrorView()
    {
        // Arrange — link is locked to a different buyer than current user
        var linkResult = MakeLinkResult();
        _paymentLinkService.Setup(s => s.GetLinkAsync("token"))
            .ReturnsAsync(Result.Success(linkResult));

        // The link is locked to BuyerUserId, but the current user is SellerUserId
        _paymentLinkService.Setup(s => s.GetLockedBuyerIdAsync("token"))
            .ReturnsAsync(BuyerUserId);

        // Setup user manager to return a user for the lookup in LandingPage's match+recheck
        var buyerUser = new ApplicationUser { KYCStatus = Shared.Enums.KYCStatus.Verified };
        _userManager.Setup(m => m.FindByIdAsync(BuyerUserId.ToString()))
            .ReturnsAsync(buyerUser);

        // Act
        var response = await _controller.LandingPage("token", null, null);

        // Assert — should return HTML error view, not JSON
        var viewResult = Assert.IsType<ViewResult>(response);
        Assert.Equal("PaymentLinkError", viewResult.ViewName);
        var model = Assert.IsType<ErrorResponse>(viewResult.Model);
        Assert.Contains("not provisioned for you", model.Error);
    }

    // ── Dashboard ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Dashboard_ReturnsViewWithLinksAndAnalytics()
    {
        // Arrange
        var links = new List<PaymentLinkListItemResult>
        {
            new(Guid.NewGuid(), "Item", "Electronics", 1010m, 1000m, "NGN", "Active", 3,
                DateTime.UtcNow, DateTime.UtcNow.AddDays(7), null, null, "/pay/tok"),
        };
        var analytics = new PaymentLinkAnalyticsResult(1, 1, 0, 0, 3, 0, 0, 0m, 0m);

        _paymentLinkService.Setup(s => s.GetSellerLinksAsync(SellerUserId, null))
            .ReturnsAsync(Result.Success<IReadOnlyList<PaymentLinkListItemResult>>(links));
        _paymentLinkService.Setup(s => s.GetAnalyticsAsync(SellerUserId))
            .ReturnsAsync(Result.Success(analytics));

        // Act
        var response = await _controller.Dashboard();

        // Assert
        var viewResult = Assert.IsType<ViewResult>(response);
        Assert.Equal("Dashboard", viewResult.ViewName);
        var model = Assert.IsType<PaymentLinkDashboardViewModel>(viewResult.Model);
        Assert.Single(model.Links);
        Assert.Equal(1, model.Analytics.TotalLinks);
        Assert.Equal(SellerUserId, model.UserId);
    }

    // ── DashboardCancelLink ───────────────────────────────────────────────

    [Fact]
    public async Task DashboardCancelLink_RedirectsOnSuccess()
    {
        // Arrange
        _paymentLinkService.Setup(s => s.CancelLinkAsync(It.IsAny<Guid>(), SellerUserId))
            .ReturnsAsync(Result.Success());

        // Act
        var response = await _controller.DashboardCancelLink(Guid.NewGuid());

        // Assert
        var redirect = Assert.IsType<RedirectResult>(response);
        Assert.Contains("success=Link+cancelled", redirect.Url);
    }

    // ── DashboardExtendLink ───────────────────────────────────────────────

    [Fact]
    public async Task DashboardExtendLink_RedirectsOnSuccess()
    {
        // Arrange
        _paymentLinkService.Setup(s => s.ExtendLinkExpiryAsync(
                It.IsAny<Guid>(), SellerUserId, TimeSpan.FromDays(7)))
            .ReturnsAsync(Result.Success());

        // Act
        var response = await _controller.DashboardExtendLink(Guid.NewGuid(), 7);

        // Assert
        var redirect = Assert.IsType<RedirectResult>(response);
        Assert.Contains("success=Expiry", redirect.Url);
    }
}
