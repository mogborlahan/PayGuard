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
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Application;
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
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;

namespace PayGuard.Web.Tests.Controllers;

public class PaymentLinksControllerTests
{
    private readonly Mock<PaymentLinkService> _paymentLinkService;

    /// <summary>
    /// Stub for the hash-chained audit sink (roadmap R-6): controllers write
    /// PaymentLinkCreated/Redeemed/CredentialsRotated rows through AdminRepository.
    /// Stubbed so lifecycle tests assert outcomes, not audit plumbing; the audit
    /// events themselves are covered by the dedicated R-6 tests below.
    /// </summary>
    private static Mock<PayGuard.Admin.Infrastructure.AdminRepository> NewAuditStub()
    {
        var ctx = new AdminDbContext(new DbContextOptionsBuilder<AdminDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var mock = new Mock<PayGuard.Admin.Infrastructure.AdminRepository>(
            ctx, Mock.Of<ILogger<PayGuard.Admin.Infrastructure.AdminRepository>>());
        mock.Setup(r => r.AddAuditLogAsync(It.IsAny<PayGuard.Admin.Domain.AuditLog>()))
            .Returns(Task.CompletedTask);
        return mock;
    }
    private readonly Mock<EscrowService> _escrowService;
    private readonly Mock<UserManager<ApplicationUser>> _userManager;
    private readonly Mock<ILogger<PaymentLinksController>> _logger;
    private readonly Mock<DelegationService> _delegationService;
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
            Mock.Of<ILogger<PaymentLinkService>>(),
            null!); // optional PaymentLinksOptions (open-link opt-out, F-17)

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
            EscrowIdentityId = sellerEscrowId,
            FirstName = "Test",
            LastName = "Seller"
        };
        var testBuyer = new ApplicationUser
        {
            Id = BuyerUserId,
            KYCStatus = Shared.Enums.KYCStatus.Verified,
            BvnVerified = true,
            BankAccountNumber = "9876543210",
            EscrowIdentityId = buyerEscrowId,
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
        _delegationService = CreateDelegationServiceMock();
        _controller = new PaymentLinksController(
            _paymentLinkService.Object, _escrowService.Object, escrowRepo, _userManager.Object,
            NewAuditStub().Object, _delegationService.Object, _logger.Object);

        // Set up a default authenticated user
        SetupUser(SellerUserId, "Seller");
    }

    /// <summary>
    /// Creates a mocked DelegationService (roadmap D-2/D-3/D-4): link-creation
    /// sponsorship resolves the sponsor via the §18 validation chain; here it is a
    /// stub the controller consults only when a SponsorPublicId is submitted.
    /// </summary>
    private static Mock<DelegationService> CreateDelegationServiceMock()
    {
        var ctx = new PayGuard.Identity.Infrastructure.IdentityDbContext(
            new DbContextOptionsBuilder<PayGuard.Identity.Infrastructure.IdentityDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        return new Mock<DelegationService>(
            new PayGuard.Identity.Infrastructure.DelegationRepository(ctx),
            new Mock<UserManager<ApplicationUser>>(
                Mock.Of<IUserStore<ApplicationUser>>(),
                Mock.Of<IOptions<IdentityOptions>>(),
                Mock.Of<IPasswordHasher<ApplicationUser>>(),
                Array.Empty<IUserValidator<ApplicationUser>>(),
                Array.Empty<IPasswordValidator<ApplicationUser>>(),
                Mock.Of<ILookupNormalizer>(),
                Mock.Of<IdentityErrorDescriber>(),
                Mock.Of<IServiceProvider>(),
                Mock.Of<ILogger<UserManager<ApplicationUser>>>()).Object,
            Mock.Of<PayGuard.Shared.Abstractions.IEmailService>(),
            Mock.Of<PayGuard.Shared.Abstractions.IEventBus>(),
            Options.Create(new DelegationIssuanceOptions()),
            Mock.Of<ILogger<DelegationService>>());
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

    // ── R-3/R-4 test infrastructure ─────────────────────────────────────

    /// <summary>
    /// Deterministic EscrowRepository stub for the lockout gate: the controller's
    /// constructor requires a concrete EscrowRepository, so subclass and override
    /// the virtual counter/append methods instead of mocking the class.
    /// </summary>
    private sealed class CountingEscrowRepository : EscrowRepository
    {
        public CountingEscrowRepository() : base(new EscrowDbContext(
            new DbContextOptionsBuilder<EscrowDbContext>().Options)) { }

        public int RecentFailures { get; set; }
        public bool ThrowOnCount { get; set; }
        public List<LinkAccessAttempt> RecordedAttempts { get; } = new();        public override Task<int> CountRecentLinkAttemptsAsync(
            string tokenHash, LinkAccessResult result, DateTime sinceUtc)
        {
            if (ThrowOnCount)
                throw new InvalidOperationException("simulated telemetry outage (R-3 fail-closed test)");

            return Task.FromResult(RecentFailures);
        }

        /// <summary>Bulk mismatch counts for the T-1 seller-visibility enrichment.</summary>
        public Dictionary<string, int> MismatchCounts { get; } = new();

        public override Task<IReadOnlyDictionary<string, int>> CountLinkAccessAttemptsByTokenHashesAsync(
            IReadOnlyCollection<string> tokenHashes, LinkAccessResult result)
        {
            if (ThrowOnCount)
                throw new InvalidOperationException("simulated telemetry outage (T-1 best-effort test)");

            var matches = tokenHashes
                .Where(MismatchCounts.ContainsKey)
                .ToDictionary(t => t, t => MismatchCounts[t]);
            return Task.FromResult<IReadOnlyDictionary<string, int>>(matches);
        }

        public override Task AddLinkAccessAttemptAsync(LinkAccessAttempt attempt)
        {
            RecordedAttempts.Add(attempt);
            return Task.CompletedTask;
        }
    }

    private static CountingEscrowRepository NewCountingRepo() => new();

    private PaymentLinksController NewControllerWith(CountingEscrowRepository repo)
    {
        var controller = new PaymentLinksController(
            _paymentLinkService.Object, _escrowService.Object, repo, _userManager.Object,
            NewAuditStub().Object, _delegationService.Object, _logger.Object);
        controller.ControllerContext = _controller.ControllerContext;
        return controller;
    }

    private static void AssertGenericRejection(IActionResult response)
    {
        var badRequest = Assert.IsType<BadRequestObjectResult>(response);
        var error = Assert.IsType<ErrorResponse>(badRequest.Value);
        Assert.Equal("This payment link cannot be redeemed", error.Error);
    }

    // ── R-2 brute-force lockout infrastructure (real counter repository) ──

    /// <summary>
    /// Uppercase SHA-256 hex, matching the controller's private audit hash exactly —
    /// the lockout counter must be seeded with the same representation the gate
    /// queries. (PaymentLink.TokenHash is lowercase by comparison; the two hash
    /// families are internally consistent per-table and never cross-compared.)
    /// </summary>
    private static string AuditTokenHash(string token) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(token)));

    private static EscrowDbContext NewEscrowDbContext() =>
        new(new DbContextOptionsBuilder<EscrowDbContext>()
            .UseInMemoryDatabase(databaseName: Guid.NewGuid().ToString())
            .Options);

    private PaymentLinksController NewControllerWithRealRepo(EscrowRepository repo)
    {
        var controller = new PaymentLinksController(
            _paymentLinkService.Object, _escrowService.Object, repo, _userManager.Object,
            NewAuditStub().Object, _delegationService.Object, _logger.Object);
        controller.ControllerContext = _controller.ControllerContext;
        return controller;
    }

    /// <summary>
    /// Seeds FailedRedeem audit rows through the REAL repository so the gate's
    /// windowed-count query is exercised end to end. BaseEntity.CreatedAt has a
    /// protected setter, so backdated rows are written via reflection — the same
    /// pattern the expired-window tests rely on.
    /// </summary>
    private static async Task SeedFailedRedeemsAsync(
        EscrowRepository repo, string tokenHash, int count, DateTime? createdAtUtc = null)
    {
        for (var i = 0; i < count; i++)
        {
            var attempt = new LinkAccessAttempt(
                tokenHash, null, null, LinkAccessResult.FailedRedeem, "203.0.113.9", "r2-bruteforce-test");
            if (createdAtUtc.HasValue)
                typeof(BaseEntity)
                    .GetProperty(nameof(BaseEntity.CreatedAt))!
                    .SetValue(attempt, createdAtUtc.Value);
            await repo.AddLinkAccessAttemptAsync(attempt);
        }
    }

    private void SetupSuccessfulRedeem(string token)
    {
        var txnResult = new TransactionResult(
            Guid.NewGuid(), $"PG-{Guid.NewGuid():N}"[..15], "AwaitingFunding", 1000m, "NGN", "Escrow",
            DateTime.UtcNow, null, null, null);
        _escrowService.Setup(s => s.CreateTransactionAsync(It.IsAny<CreateTransactionCommand>()))
            .ReturnsAsync(Result.Success(txnResult));
        _paymentLinkService.Setup(s => s.ClaimLinkAsync(token, BuyerUserId, txnResult.Id))
            .ReturnsAsync(Result.Success(MakeLinkResult()));
    }

    private void SetupOpenLink(string token)
    {
        _paymentLinkService.Setup(s => s.GetLinkAsync(token))
            .ReturnsAsync(Result.Success(MakeLinkResult() with { LinkType = "Open" }));
        _paymentLinkService.Setup(s => s.GetLockedBuyerIdAsync(token)).ReturnsAsync((Guid?)null);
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

    // ── §27.11/T-1 anti-phishing guidance ──────────────────────────────────

    [Fact]
    public async Task CreateLink_WhenDirected_ReturnsAntiPhishingNotice()
    {
        // Arrange — the default CreateLink request is a DIRECTED link (BuyerPublicId set)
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

        // Assert — directed links carry the "send only to the intended buyer" guidance (§27.11)
        var okResult = Assert.IsType<OkObjectResult>(response);
        var result = Assert.IsType<PaymentLinkResult>(okResult.Value);
        Assert.NotNull(result.CreationNotice);
        Assert.Contains("intended buyer", result.CreationNotice!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CreateLink_WhenOpen_NoAntiPhishingNotice()
    {
        // Arrange — an OPEN link has no intended buyer to protect
        var linkResult = MakeLinkResult();
        _paymentLinkService.Setup(s => s.CreateLinkAsync(It.IsAny<CreatePaymentLinkCommand>()))
            .ReturnsAsync(Result.Success(linkResult));

        var request = new CreatePaymentLinkRequest(
            "Test Item", "Detailed description for test item", "Electronics", 1, 1000m, "NGN", null, 48)
        {
            LinkType = "Open"
        };

        // Act
        var response = await _controller.CreateLink(request);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(response);
        var result = Assert.IsType<PaymentLinkResult>(okResult.Value);
        Assert.Null(result.CreationNotice);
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
    public async Task RedeemLink_WhenSellerRedeemsOwnLink_ReturnsGenericRejection()
    {
        // Arrange — user is the seller of this link (R-4: same generic response as
        // every other rejection — the reason is audited, not disclosed)
        var linkResult = MakeLinkResult();
        _paymentLinkService.Setup(s => s.GetLinkAsync("token"))
            .ReturnsAsync(Result.Success(linkResult));

        // Act — SellerUserId is the current user AND the link's seller
        var response = await _controller.RedeemLink("token");

        // Assert
        var badRequest = Assert.IsType<BadRequestObjectResult>(response);
        var error = Assert.IsType<ErrorResponse>(badRequest.Value);
        Assert.Equal("This payment link cannot be redeemed", error.Error);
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

        _paymentLinkService.Setup(s => s.ClaimLinkAsync("token", BuyerUserId, txnResult.Id))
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

        _paymentLinkService.Setup(s => s.ClaimLinkAsync("token", BuyerUserId, txnResult.Id))
            .ReturnsAsync(Result.Success(linkResult));

        // Set form content type on the request
        _controller.ControllerContext.HttpContext.Request.ContentType = "application/x-www-form-urlencoded";

        // Act
        var response = await _controller.RedeemLink("token");

        // Assert — redirect to landing page
        var redirectResult = Assert.IsType<RedirectResult>(response);
        Assert.Contains($"/pay/token?success=true&txn={txnResult.Id:N}", redirectResult.Url);
    }

    // ── RedeemLink: R-3 lockout fail-mode + R-4 error homogeneity ─────────

    [Fact]
    public async Task RedeemLink_OpenLink_WhenLockoutThresholdReached_RejectsWithGenericResponse()
    {
        // Arrange — OPEN link, 10 FailedRedeem attempts in the window (§6.3 threshold)
        SetupUser(BuyerUserId, "Buyer");
        var repo = NewCountingRepo();
        repo.RecentFailures = 10;
        var controller = NewControllerWith(repo);

        var link = MakeLinkResult() with { LinkType = "Open" };
        _paymentLinkService.Setup(s => s.GetLinkAsync("token")).ReturnsAsync(Result.Success(link));
        _paymentLinkService.Setup(s => s.GetLockedBuyerIdAsync("token")).ReturnsAsync((Guid?)null);

        // Act
        var response = await controller.RedeemLink("token");

        // Assert — generic body (R-4); audited as RateLimited, NOT FailedRedeem
        // (lockout rejections must not extend the lockout window themselves)
        AssertGenericRejection(response);
        var attempt = Assert.Single(repo.RecordedAttempts);
        Assert.Equal(LinkAccessResult.RateLimited, attempt.Result);
    }

    [Fact]
    public async Task RedeemLink_OpenLink_WhenLockoutCounterUnreadable_FailsClosed()
    {
        // Arrange — R-3: an unreadable attempt counter fails CLOSED (reject) rather
        // than open — an OPEN link has no identity backstop against guessing
        SetupUser(BuyerUserId, "Buyer");
        var repo = NewCountingRepo();
        repo.ThrowOnCount = true;
        var controller = NewControllerWith(repo);

        var link = MakeLinkResult() with { LinkType = "Open" };
        _paymentLinkService.Setup(s => s.GetLinkAsync("token")).ReturnsAsync(Result.Success(link));
        _paymentLinkService.Setup(s => s.GetLockedBuyerIdAsync("token")).ReturnsAsync((Guid?)null);

        // Act
        var response = await controller.RedeemLink("token");

        // Assert — rejected with the same generic response; never proceeds to escrow
        AssertGenericRejection(response);
        Assert.Single(repo.RecordedAttempts);
        _escrowService.Verify(s => s.CreateTransactionAsync(It.IsAny<CreateTransactionCommand>()), Times.Never);
    }

    [Fact]
    public async Task RedeemLink_OpenLink_WhenUnderThreshold_ProceedsToRedeem()
    {
        // Arrange — negative control: 9 failures is below the 10-failure threshold
        SetupUser(BuyerUserId, "Buyer");
        var repo = NewCountingRepo();
        repo.RecentFailures = 9;
        var controller = NewControllerWith(repo);

        var link = MakeLinkResult() with { LinkType = "Open" };
        _paymentLinkService.Setup(s => s.GetLinkAsync("token")).ReturnsAsync(Result.Success(link));
        _paymentLinkService.Setup(s => s.GetLockedBuyerIdAsync("token")).ReturnsAsync((Guid?)null);

        var txnResult = new TransactionResult(
            Guid.NewGuid(), "PG-REF-OPEN", "AwaitingFunding", 1000m, "NGN", "Escrow",
            DateTime.UtcNow, null, null, null);
        _escrowService.Setup(s => s.CreateTransactionAsync(It.IsAny<CreateTransactionCommand>()))
            .ReturnsAsync(Result.Success(txnResult));
        _paymentLinkService.Setup(s => s.ClaimLinkAsync("token", BuyerUserId, txnResult.Id))
            .ReturnsAsync(Result.Success(link));

        // Act
        var response = await controller.RedeemLink("token");

        // Assert — redemption proceeds, no rejection audited
        Assert.IsType<OkObjectResult>(response);
        Assert.Empty(repo.RecordedAttempts);
    }

    [Fact]
    public async Task RedeemLink_WhenStaleAuthorization_ReturnsGenericRejectionAndRevokesLink()
    {
        // Arrange — creator rotated credentials after minting the link (§7.2/§23)
        SetupUser(BuyerUserId, "Buyer");
        var repo = NewCountingRepo();
        var controller = NewControllerWith(repo);

        var link = MakeLinkResult(); // Directed, AuthorizationVersion 1
        _paymentLinkService.Setup(s => s.GetLinkAsync("token")).ReturnsAsync(Result.Success(link));
        _paymentLinkService.Setup(s => s.GetLockedBuyerIdAsync("token")).ReturnsAsync(BuyerUserId);

        var rotatedSeller = new ApplicationUser
        {
            Id = SellerUserId,
            KYCStatus = Shared.Enums.KYCStatus.Verified,
            BvnVerified = true,
            BankAccountNumber = "0123456789",
            EscrowIdentityId = PayGuard.Shared.Infrastructure.EscrowIdGenerator.Generate(),
            CredentialVersion = 2
        };
        _userManager.Setup(m => m.FindByIdAsync(SellerUserId.ToString())).ReturnsAsync(rotatedSeller);
        _paymentLinkService.Setup(s => s.RevokeLinkAsync(link.Id, SellerUserId))
            .ReturnsAsync(Result.Success());

        // Act
        var response = await controller.RedeemLink("token");

        // Assert — generic response; link revoked; reason audited, not disclosed
        AssertGenericRejection(response);
        _paymentLinkService.Verify(s => s.RevokeLinkAsync(link.Id, SellerUserId), Times.Once);
        var attempt = Assert.Single(repo.RecordedAttempts);
        Assert.Equal(LinkAccessResult.FailedRedeem, attempt.Result);
    }

    [Fact]
    public async Task RedeemLink_WhenBuyerLockMismatch_ReturnsGenericRejection()
    {
        // Arrange — directed link locked to a different buyer (§4). Previously a
        // distinguishable 403 with a unique message — now homogeneous (R-4)
        SetupUser(BuyerUserId, "Buyer");
        var repo = NewCountingRepo();
        var controller = NewControllerWith(repo);

        _paymentLinkService.Setup(s => s.GetLinkAsync("token")).ReturnsAsync(Result.Success(MakeLinkResult()));
        _paymentLinkService.Setup(s => s.GetLockedBuyerIdAsync("token")).ReturnsAsync(Guid.NewGuid());

        // Act
        var response = await controller.RedeemLink("token");

        // Assert
        AssertGenericRejection(response);
        var attempt = Assert.Single(repo.RecordedAttempts);
        Assert.Equal(LinkAccessResult.Mismatch, attempt.Result);
    }

    [Fact]
    public async Task RedeemLink_WhenLinkNotFound_ReturnsGenericRejection()
    {
        // Arrange — unknown token
        SetupUser(BuyerUserId, "Buyer");
        var repo = NewCountingRepo();
        var controller = NewControllerWith(repo);

        _paymentLinkService.Setup(s => s.GetLinkAsync("missing"))
            .ReturnsAsync(Result.Failure<PaymentLinkResult>("Payment link not found"));

        // Act
        var response = await controller.RedeemLink("missing");

        // Assert
        AssertGenericRejection(response);
        var attempt = Assert.Single(repo.RecordedAttempts);
        Assert.Null(attempt.TransactionId);
    }

    [Fact]
    public async Task RedeemLink_AllFailureReasons_ReturnIdenticalResponse()
    {
        // R-4/Test 21 core: not-found, own-link, and buyer-mismatch rejections are
        // byte-identical — no oracle to classify tokens by response shape
        var repo = NewCountingRepo();
        var controller = NewControllerWith(repo);

        // 1. not-found (seller principal — irrelevant to the outcome)
        _paymentLinkService.Setup(s => s.GetLinkAsync("missing"))
            .ReturnsAsync(Result.Failure<PaymentLinkResult>("Payment link not found"));
        var r1 = await controller.RedeemLink("missing");

        // 2. own link
        _paymentLinkService.Setup(s => s.GetLinkAsync("own"))
            .ReturnsAsync(Result.Success(MakeLinkResult()));
        var r2 = await controller.RedeemLink("own");

        // 3. buyer-lock mismatch
        SetupUser(BuyerUserId, "Buyer");
        controller.ControllerContext = _controller.ControllerContext;
        _paymentLinkService.Setup(s => s.GetLinkAsync("locked"))
            .ReturnsAsync(Result.Success(MakeLinkResult()));
        _paymentLinkService.Setup(s => s.GetLockedBuyerIdAsync("locked")).ReturnsAsync(Guid.NewGuid());
        var r3 = await controller.RedeemLink("locked");

        var b1 = Assert.IsType<BadRequestObjectResult>(r1);
        var b2 = Assert.IsType<BadRequestObjectResult>(r2);
        var b3 = Assert.IsType<BadRequestObjectResult>(r3);
        var e1 = Assert.IsType<ErrorResponse>(b1.Value);
        var e2 = Assert.IsType<ErrorResponse>(b2.Value);
        var e3 = Assert.IsType<ErrorResponse>(b3.Value);

        Assert.Equal(e1.Error, e2.Error);
        Assert.Equal(e1.Error, e3.Error);
        Assert.Equal("This payment link cannot be redeemed", e1.Error);
    }

    // ── R-2: Open-link brute-force lockout (Test 20, §6.3) ───────────────
    // End-to-end through the REAL repository counter: FailedRedeem rows are seeded
    // via EscrowRepository and the gate's actual windowed-count query decides the
    // outcome — proving the query semantics, not just the gate logic.

    [Fact]
    public async Task RedeemLink_OpenLink_AtThresholdWithRealRepository_LocksOut()
    {
        // Arrange — seed exactly 10 FailedRedeem rows for THIS token's audit hash.
        // Test 20 (§42): lockout engages at the threshold; 10 guesses must be a
        // vanishing fraction of the 256-bit credential space.
        SetupUser(BuyerUserId, "Buyer");
        await using var ctx = NewEscrowDbContext();
        var repo = new EscrowRepository(ctx);
        var controller = NewControllerWithRealRepo(repo);

        SetupOpenLink("bruteforced-token");
        await SeedFailedRedeemsAsync(repo, AuditTokenHash("bruteforced-token"), 10);

        // Act
        var response = await controller.RedeemLink("bruteforced-token");

        // Assert — generic rejection (R-4) and audited as RateLimited, NOT
        // FailedRedeem (lockout rejections must not extend the window)
        AssertGenericRejection(response);
        _escrowService.Verify(s => s.CreateTransactionAsync(It.IsAny<CreateTransactionCommand>()), Times.Never);

        var rejection = await ctx.LinkAccessAttempts
            .Where(a => a.TokenHash == AuditTokenHash("bruteforced-token") && a.Result == LinkAccessResult.RateLimited)
            .ToListAsync();
        Assert.Single(rejection);
    }

    [Fact]
    public async Task RedeemLink_OpenLink_UnderThresholdWithRealRepository_Proceeds()
    {
        // Arrange — negative control (R-2's "Done when" both-paths check): 9 seeded
        // failures is below the threshold; a legitimate redemption goes through.
        SetupUser(BuyerUserId, "Buyer");
        await using var ctx = NewEscrowDbContext();
        var repo = new EscrowRepository(ctx);
        var controller = NewControllerWithRealRepo(repo);

        SetupOpenLink("healthy-token");
        SetupSuccessfulRedeem("healthy-token");
        await SeedFailedRedeemsAsync(repo, AuditTokenHash("healthy-token"), 9);

        // Act
        var response = await controller.RedeemLink("healthy-token");

        // Assert
        Assert.IsType<OkObjectResult>(response);
        Assert.DoesNotContain(ctx.LinkAccessAttempts.Local,
            a => a.Result == LinkAccessResult.RateLimited);
    }

    [Fact]
    public async Task RedeemLink_OpenLink_FailuresOutsideWindow_DoNotLockOut()
    {
        // Arrange — the counter is a sliding 5-minute window: 10 failures older than
        // the window must NOT engage the lockout (backdated via CreatedAt).
        SetupUser(BuyerUserId, "Buyer");
        await using var ctx = NewEscrowDbContext();
        var repo = new EscrowRepository(ctx);
        var controller = NewControllerWithRealRepo(repo);

        SetupOpenLink("stale-window-token");
        SetupSuccessfulRedeem("stale-window-token");
        await SeedFailedRedeemsAsync(
            repo, AuditTokenHash("stale-window-token"), 10,
            DateTime.UtcNow.AddMinutes(-6)); // just outside the 5-minute window

        // Act
        var response = await controller.RedeemLink("stale-window-token");

        // Assert
        Assert.IsType<OkObjectResult>(response);
    }

    [Fact]
    public async Task RedeemLink_OpenLink_LockoutIsPerLink_NotPerAttacker()
    {
        // Arrange — failures on a DIFFERENT link must not lock this link (the gate
        // counts by token hash, so blast radius is one link, not one IP/user).
        SetupUser(BuyerUserId, "Buyer");
        await using var ctx = NewEscrowDbContext();
        var repo = new EscrowRepository(ctx);
        var controller = NewControllerWithRealRepo(repo);

        SetupOpenLink("victims-token");
        SetupSuccessfulRedeem("victims-token");
        await SeedFailedRedeemsAsync(repo, AuditTokenHash("some-other-token"), 25);

        // Act
        var response = await controller.RedeemLink("victims-token");

        // Assert — 25 failures elsewhere; this link still redeems
        Assert.IsType<OkObjectResult>(response);
    }

    [Fact]
    public async Task RedeemLink_OpenLink_MixedAuditResults_OnlyFailedRedeemCountsTowardLockout()
    {
        // Arrange — the counter sums FailedRedeem only: Match/RateLimited rows must
        // not push a link over the threshold (9 FailedRedeem + 5 other results = 9).
        SetupUser(BuyerUserId, "Buyer");
        await using var ctx = NewEscrowDbContext();
        var repo = new EscrowRepository(ctx);
        var controller = NewControllerWithRealRepo(repo);

        SetupOpenLink("mixed-token");
        SetupSuccessfulRedeem("mixed-token");
        await SeedFailedRedeemsAsync(repo, AuditTokenHash("mixed-token"), 9);
        for (var i = 0; i < 5; i++)
        {
            await repo.AddLinkAccessAttemptAsync(new LinkAccessAttempt(
                AuditTokenHash("mixed-token"), null, null, LinkAccessResult.RateLimited, "203.0.113.9", "r2-test"));
            await repo.AddLinkAccessAttemptAsync(new LinkAccessAttempt(
                AuditTokenHash("mixed-token"), null, null, LinkAccessResult.Match, "203.0.113.9", "r2-test"));
        }

        // Act
        var response = await controller.RedeemLink("mixed-token");

        // Assert — 9 counted failures: under threshold, redemption proceeds
        Assert.IsType<OkObjectResult>(response);
    }

    [Fact]
    public async Task RedeemLink_DirectedLink_IsNeverLockoutGated()
    {
        // Arrange — the gate exists because OPEN links lack an identity backstop;
        // DIRECTED links always have the identity match, so even 50 seeded failures
        // must not block the intended buyer (§5.3 vs §6.3 scope check).
        SetupUser(BuyerUserId, "Buyer");
        await using var ctx = NewEscrowDbContext();
        var repo = new EscrowRepository(ctx);
        var controller = NewControllerWithRealRepo(repo);

        _paymentLinkService.Setup(s => s.GetLinkAsync("directed-token"))
            .ReturnsAsync(Result.Success(MakeLinkResult())); // LinkType defaults to Directed
        _paymentLinkService.Setup(s => s.GetLockedBuyerIdAsync("directed-token"))
            .ReturnsAsync(BuyerUserId);
        SetupSuccessfulRedeem("directed-token");
        await SeedFailedRedeemsAsync(repo, AuditTokenHash("directed-token"), 50);

        // Act
        var response = await controller.RedeemLink("directed-token");

        // Assert
        Assert.IsType<OkObjectResult>(response);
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

    [Fact]
    public async Task GetSellerLinks_WhenDirectedLinkHasMismatches_SurfacesToSeller()
    {
        // Arrange — two DIRECTED links; token1 has 3 wrong-recipient access attempts
        // (audited LinkAccessAttempt rows), token2 has none.
        var repo = NewCountingRepo();
        repo.MismatchCounts[AuditTokenHash("token1")] = 3;
        var controller = NewControllerWith(repo);

        var links = new List<PaymentLinkListItemResult>
        {
            new(Guid.NewGuid(), "Link1", "Electronics", 1010m, 1000m, "NGN", "Active", 0,
                DateTime.UtcNow, DateTime.UtcNow.AddDays(7), null, null, "/pay/token1",
                DeliveryFee: 0, LinkType: "Directed"),
            new(Guid.NewGuid(), "Link2", "Fashion", 2020m, 2000m, "NGN", "Active", 5,
                DateTime.UtcNow, DateTime.UtcNow.AddDays(14), null, null, "/pay/token2",
                DeliveryFee: 0, LinkType: "Directed"),
        };

        _paymentLinkService.Setup(s => s.GetSellerLinksAsync(SellerUserId, null))
            .ReturnsAsync(Result.Success<IReadOnlyList<PaymentLinkListItemResult>>(links));

        // Act
        var response = await controller.GetSellerLinks(null);

        // Assert — the seller sees the red flag on Link1, silence on Link2
        var okResult = Assert.IsType<OkObjectResult>(response);
        var result = Assert.IsType<List<PaymentLinkListItemResult>>(okResult.Value);
        Assert.Equal(3, result[0].MismatchAttemptCount);
        Assert.Equal(0, result[1].MismatchAttemptCount);
    }

    [Fact]
    public async Task GetSellerLinks_WhenCounterUnavailable_StillReturnsList()
    {
        // Arrange — mismatch enrichment is best-effort: an unreadable counter must
        // never break the seller's link listing (T-1 non-goal: fail the list).
        var links = new List<PaymentLinkListItemResult>
        {
            new(Guid.NewGuid(), "Link1", "Electronics", 1010m, 1000m, "NGN", "Active", 0,
                DateTime.UtcNow, DateTime.UtcNow.AddDays(7), null, null, "/pay/token1",
                DeliveryFee: 0, LinkType: "Directed"),
        };

        _paymentLinkService.Setup(s => s.GetSellerLinksAsync(SellerUserId, null))
            .ReturnsAsync(Result.Success<IReadOnlyList<PaymentLinkListItemResult>>(links));

        // A real repo backed by an options-less context — the bulk count throws on
        // a missing service provider, which the controller must swallow.
        var controller = NewControllerWith(new CountingEscrowRepository
        {
            ThrowOnCount = true
        });

        // Act
        var response = await controller.GetSellerLinks(null);

        // Assert
        var okResult = Assert.IsType<OkObjectResult>(response);
        var result = Assert.IsType<List<PaymentLinkListItemResult>>(okResult.Value);
        Assert.Single(result);
        Assert.Equal(0, result[0].MismatchAttemptCount);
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

    // ── R-6: §28 audit events + §29 token redaction ─────────────────────────

    /// <summary>
    /// Real hash-chained audit sink over InMemory (AddAuditLogAsync's non-Npgsql
    /// path: rechain + insert + outbox) so R-6 tests assert actual persisted rows.
    /// </summary>
    private (AdminRepository Repo, AdminDbContext Ctx) NewAuditRepo()
    {
        var ctx = new AdminDbContext(new DbContextOptionsBuilder<AdminDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        return (new AdminRepository(ctx, Mock.Of<ILogger<AdminRepository>>()), ctx);
    }

    private static string HexToken() =>
        Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();

    [Fact]
    public async Task RedeemLink_Success_WritesRedemptionAuditRowWithClaimant()
    {
        // Arrange — §28: escrow-link redemption must be audited including the claimant
        // (for open links, the recorded claimant is the §5.3 forensics anchor).
        SetupUser(BuyerUserId, "Buyer");
        var (auditRepo, auditCtx) = NewAuditRepo();
        var link = MakeLinkResult();
        _paymentLinkService.Setup(s => s.GetLinkAsync("token")).ReturnsAsync(Result.Success(link));
        var txnResult = new TransactionResult(Guid.NewGuid(), "PG-REF-R6", "AwaitingFunding", 1000m, "NGN", "Escrow",
            DateTime.UtcNow, null, null, null);
        _escrowService.Setup(s => s.CreateTransactionAsync(It.IsAny<CreateTransactionCommand>()))
            .ReturnsAsync(Result.Success(txnResult));
        _paymentLinkService.Setup(s => s.ClaimLinkAsync("token", BuyerUserId, txnResult.Id))
            .ReturnsAsync(Result.Success(link));
        var controller = new PaymentLinksController(
            _paymentLinkService.Object, _escrowService.Object, NewCountingRepo(), _userManager.Object,
            auditRepo, _delegationService.Object, _logger.Object);
        controller.ControllerContext = _controller.ControllerContext;

        // Act
        var response = await controller.RedeemLink("token");

        // Assert
        Assert.IsType<OkObjectResult>(response);
        var row = Assert.Single(auditCtx.AuditLogs.Local,
            l => l.Action == "PaymentLinkRedeemed");
        Assert.Equal("PaymentLink", row.EntityType);
        Assert.Equal(link.Id.ToString(), row.EntityId);
        Assert.Equal(BuyerUserId, row.AdminId);
        Assert.Equal("User", row.ActorType);
        Assert.Contains($"claimant={BuyerUserId}", row.Details);
        Assert.Contains("linkType=Directed", row.Details);
        Assert.Contains($"transaction={txnResult.Id}", row.Details);
    }

    [Fact]
    public async Task CreateLink_Success_WritesCreationAuditRowWithTypeAndVersion()
    {
        // Arrange — §28: escrow-link creation audited with directed/open classification
        // and the authorization version minted into the link (the rotation-reconciliation anchor).
        var (auditRepo, auditCtx) = NewAuditRepo();
        var linkResult = MakeLinkResult();
        _paymentLinkService.Setup(s => s.CreateLinkAsync(It.IsAny<CreatePaymentLinkCommand>()))
            .ReturnsAsync(Result.Success(linkResult));
        var request = new CreatePaymentLinkRequest(
            "Test Item", "Detailed description for test item", "Electronics", 1, 1000m, "NGN", null, 48)
        {
            BuyerPublicId = TestBuyerEscrowId
        };
        var controller = new PaymentLinksController(
            _paymentLinkService.Object, _escrowService.Object, NewCountingRepo(), _userManager.Object,
            auditRepo, _delegationService.Object, _logger.Object);
        controller.ControllerContext = _controller.ControllerContext;

        // Act
        var response = await controller.CreateLink(request);

        // Assert
        Assert.IsType<OkObjectResult>(response);
        var row = Assert.Single(auditCtx.AuditLogs.Local, l => l.Action == "PaymentLinkCreated");
        Assert.Equal("PaymentLink", row.EntityType);
        Assert.Equal(linkResult.Id.ToString(), row.EntityId);
        Assert.Equal(SellerUserId, row.AdminId);
        Assert.Contains("linkType=Directed", row.Details);
        Assert.Contains("authorizationVersion=", row.Details);
    }

    [Fact]
    public async Task RedeemLink_Success_AuditRowsNeverContainRawToken()
    {
        // Arrange — §29: no raw escrow-link token may enter the audit chain. The token
        // here is a real-shaped 256-bit hex secret; every audit row written during the
        // redemption must carry only hashes/ids.
        SetupUser(BuyerUserId, "Buyer");
        var (auditRepo, auditCtx) = NewAuditRepo();
        var token = HexToken();
        var link = MakeLinkResult() with { LinkType = "Open" };
        _paymentLinkService.Setup(s => s.GetLinkAsync(token)).ReturnsAsync(Result.Success(link));
        _paymentLinkService.Setup(s => s.GetLockedBuyerIdAsync(token)).ReturnsAsync((Guid?)null);
        var txnResult = new TransactionResult(Guid.NewGuid(), "PG-REF-R6B", "AwaitingFunding", 1000m, "NGN", "Escrow",
            DateTime.UtcNow, null, null, null);
        _escrowService.Setup(s => s.CreateTransactionAsync(It.IsAny<CreateTransactionCommand>()))
            .ReturnsAsync(Result.Success(txnResult));
        _paymentLinkService.Setup(s => s.ClaimLinkAsync(token, BuyerUserId, txnResult.Id))
            .ReturnsAsync(Result.Success(link));
        var controller = new PaymentLinksController(
            _paymentLinkService.Object, _escrowService.Object, NewCountingRepo(), _userManager.Object,
            auditRepo, _delegationService.Object, _logger.Object);
        controller.ControllerContext = _controller.ControllerContext;

        // Act
        var response = await controller.RedeemLink(token);

        // Assert
        Assert.IsType<OkObjectResult>(response);
        Assert.NotEmpty(auditCtx.AuditLogs.Local);
        Assert.All(auditCtx.AuditLogs.Local, row => Assert.DoesNotContain(token, row.Action));
        Assert.All(auditCtx.AuditLogs.Local, row => Assert.DoesNotContain(token, row.Details));
    }

    [Theory]
    [InlineData("/api/v1/payment-links/abc12345abc12345abc12345abc12345abc12345abc12345abc12345abc12345/redeem")]
    [InlineData("/api/v1/payment-links/abc12345abc12345abc12345abc12345abc12345abc12345abc12345abc12345/decline")]
    [InlineData("/pay/abc12345abc12345abc12345abc12345abc12345abc12345abc12345abc12345?success=true")]
    public void MiddlewareAuditPath_RedactsRawLinkTokens(string path)
    {
        // §29 (roadmap R-6): the middleware's action string must carry the route SHAPE,
        // never the 64-hex token — the audit chain is append-only, so a leaked secret
        // could not even be edited out afterwards.
        var redacted = UserAuditLoggingMiddleware.RedactLinkTokens(path);
        Assert.DoesNotContain("abc12345", redacted.Replace("/abc12345", "/"));
        Assert.Contains("<redacted>", redacted);
    }

    [Fact]
    public void MiddlewareAuditPath_LeavesNonTokenRoutesUnchanged()
    {
        var path = "/api/v1/payment-links/analytics";
        Assert.Equal(path, UserAuditLoggingMiddleware.RedactLinkTokens(path));
    }
}
