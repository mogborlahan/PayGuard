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
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Identity.Application;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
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
    private readonly Mock<DelegationService> _delegationService;

    private readonly Guid _transactionId = Guid.NewGuid();
    private readonly Guid _sellerId = Guid.NewGuid();
    private readonly Guid _adminId = Guid.NewGuid();

    public TransactionsControllerTests()
    {
        _escrowService = CreateEscrowServiceMock();
        _delegationService = CreateDelegationServiceMock();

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

    private TransactionsController CreateController() => CreateControllerWith(CreateAdminRepositoryMock());

    private TransactionsController CreateControllerWith(AdminRepository adminRepository)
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
            Mock.Of<ILogger<PaymentLinkService>>(),
            null!); // optional PaymentLinksOptions (open-link opt-out, F-17)

        var controller = new TransactionsController(
            _escrowService.Object,
            _hubContext.Object,
            CreateUserManagerMock().Object,
            paymentLinkService.Object,
            CreateDisputeServiceMock(),
            _delegationService.Object,
            adminRepository,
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

    // ── D-2 sponsorship wiring (spec §18/§33, roadmap D-2) ───────────────
    // The full §18 checklist is unit-tested on DelegationService; these tests pin the
    // controller contract: a submitted sponsor public ID is resolved + validated BEFORE
    // any escrow creation, and a failed check blocks the operation entirely (§33).

    [Fact]
    public async Task Create_WithoutSponsor_DoesNotInvokeDelegationValidation()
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

        Assert.IsType<OkObjectResult>(result);
        _delegationService.Verify(
            d => d.ValidateForOperationAsync(It.IsAny<DelegationService.ValidateForOperationCommand>()),
            Times.Never);
    }

    [Fact]
    public async Task Create_WithSponsor_WhenValidationSucceeds_CreatesEscrow()
    {
        var txResult = new TransactionResult(
            _transactionId, "PG-250701-ABCD", "Created",
            1000m, "NGN", "Test transaction",
            DateTime.UtcNow, null, null, null);
        _escrowService
            .Setup(e => e.CreateTransactionAsync(It.IsAny<CreateTransactionCommand>()))
            .ReturnsAsync(Result.Success(txResult));

        // A valid delegation (Test 7's "perform an in-scope operation" half): the
        // sponsor resolved to a real user and the §18 chain passed.
        var sponsorId = Guid.NewGuid();
        var delegation = new Delegation(
            sponsorId, _adminId, "cover my shop orders", DelegationScope.UseReputation,
            DateTime.UtcNow.AddHours(4), authorizationVersion: 7);
        _delegationService
            .Setup(d => d.ValidateForOperationAsync(It.Is<DelegationService.ValidateForOperationCommand>(
                c => c.DelegateUserId == _adminId
                     && c.SponsorPublicId == "PG-SPONSOR-0001"
                     && c.RequiredScope == DelegationScope.UseReputation)))
            .ReturnsAsync(Result.Success(new DelegationService.ValidatedDelegation(
                delegation, sponsorId, 7)));

        var controller = CreateController();

        var result = await controller.Create(new CreateTransactionRequest(
            _sellerId, 1000m, "NGN", "Test item", 7, SponsorPublicId: "PG-SPONSOR-0001"));

        var okResult = Assert.IsType<OkObjectResult>(result);
        Assert.Same(txResult, okResult.Value);
        // The validated delegation is the §19 audit anchor — the caller used it.
        _delegationService.Verify(
            d => d.ValidateForOperationAsync(It.Is<DelegationService.ValidateForOperationCommand>(
                c => c.RequiredScope == DelegationScope.UseReputation)), Times.Once);
    }

    /// <summary>
    /// D-3 stamping: when a sponsor is validated, the escrow command carries the
    /// sponsor's identity + delegation id + the authenticated initiator — so the
    /// resulting transaction truthfully labels "Reputation Sponsor ≠ participant"
    /// (spec §17).
    /// </summary>
    [Fact]
    public async Task Create_WithSponsor_PassesSponsorshipMetadataIntoEscrowCommand()
    {
        var txResult = new TransactionResult(
            _transactionId, "PG-250701-ABCD", "Created",
            1000m, "NGN", "Test transaction",
            DateTime.UtcNow, null, null, null);
        _escrowService
            .Setup(e => e.CreateTransactionAsync(It.IsAny<CreateTransactionCommand>()))
            .ReturnsAsync(Result.Success(txResult));

        var sponsorId = Guid.NewGuid();
        var delegation = new Delegation(
            sponsorId, _adminId, "cover my shop orders", DelegationScope.UseReputation,
            DateTime.UtcNow.AddHours(4), authorizationVersion: 7);
        _delegationService
            .Setup(d => d.ValidateForOperationAsync(It.IsAny<DelegationService.ValidateForOperationCommand>()))
            .ReturnsAsync(Result.Success(new DelegationService.ValidatedDelegation(
                delegation, sponsorId, 7)));

        var controller = CreateController();

        await controller.Create(new CreateTransactionRequest(
            _sellerId, 1000m, "NGN", "Test item", 7, SponsorPublicId: "PG-SPONSOR-0001"));

        _escrowService.Verify(e => e.CreateTransactionAsync(
            It.Is<CreateTransactionCommand>(c =>
                c.SponsorUserId == sponsorId
                && c.DelegationId == delegation.Id
                && c.CreatedByUserId == _adminId)), Times.Once);
    }

    /// <summary>
    /// D-3 §19: a sponsored transaction writes the authorization-chain audit record
    /// (initiator, reputation owner, delegation, scope) into the hash-chained log
    /// and notifies the reputation owner that their delegation was exercised (§16).
    /// </summary>
    [Fact]
    public async Task Create_WithSponsor_WritesSponsorshipAuditAndNotifiesDelegator()
    {
        var txResult = new TransactionResult(
            _transactionId, "PG-250701-ABCD", "Created",
            1000m, "NGN", "Test transaction",
            DateTime.UtcNow, null, null, null);
        _escrowService
            .Setup(e => e.CreateTransactionAsync(It.IsAny<CreateTransactionCommand>()))
            .ReturnsAsync(Result.Success(txResult));

        var sponsorId = Guid.NewGuid();
        var delegation = new Delegation(
            sponsorId, _adminId, "cover my shop orders", DelegationScope.UseReputation,
            DateTime.UtcNow.AddHours(4), authorizationVersion: 7);
        _delegationService
            .Setup(d => d.ValidateForOperationAsync(It.IsAny<DelegationService.ValidateForOperationCommand>()))
            .ReturnsAsync(Result.Success(new DelegationService.ValidatedDelegation(
                delegation, sponsorId, 7)));

        // Stub the audit sink so AddAuditLogAsync doesn't hit a real store.
        var adminCtx = new AdminDbContext(new DbContextOptionsBuilder<AdminDbContext>().Options);
        var adminRepo = new Mock<AdminRepository>(adminCtx, Mock.Of<ILogger<AdminRepository>>());
        adminRepo.Setup(a => a.AddAuditLogAsync(It.IsAny<AuditLog>())).Returns(Task.CompletedTask);

        var controller = CreateControllerWith(adminRepo.Object);

        await controller.Create(new CreateTransactionRequest(
            _sellerId, 1000m, "NGN", "Test item", 7, SponsorPublicId: "PG-SPONSOR-0001"));

        adminRepo.Verify(a => a.AddAuditLogAsync(It.Is<AuditLog>(l =>
            l.Action == "transaction.sponsorship"
            && l.EntityType == "Transaction"
            && l.EntityId == _transactionId.ToString()
            && l.ActorType == "User"
            && l.Details!.Contains(sponsorId.ToString())
            && l.Details.Contains(delegation.Id.ToString()))), Times.Once);

        // §16 "whenever it is exercised": the reputation owner gets the notification.
        _delegationService.Verify(d => d.NotifyExercisedAsync(
            It.Is<DelegationService.ValidatedDelegation>(v =>
                v.SponsorUserId == sponsorId && v.Delegation.Id == delegation.Id),
            _transactionId, "PG-250701-ABCD"), Times.Once);
    }

    /// <summary>
    /// No sponsor submitted → no sponsorship metadata, no §19 audit, no delegator
    /// notification. An ordinary transaction is never labeled as sponsored (§17).
    /// </summary>
    [Fact]
    public async Task Create_WithoutSponsor_NoSponsorshipAuditOrNotification()
    {
        var txResult = new TransactionResult(
            _transactionId, "PG-250701-ABCD", "Created",
            1000m, "NGN", "Test transaction",
            DateTime.UtcNow, null, null, null);
        _escrowService
            .Setup(e => e.CreateTransactionAsync(It.IsAny<CreateTransactionCommand>()))
            .ReturnsAsync(Result.Success(txResult));

        var adminCtx = new AdminDbContext(new DbContextOptionsBuilder<AdminDbContext>().Options);
        var adminRepo = new Mock<AdminRepository>(adminCtx, Mock.Of<ILogger<AdminRepository>>());
        adminRepo.Setup(a => a.AddAuditLogAsync(It.IsAny<AuditLog>())).Returns(Task.CompletedTask);

        var controller = CreateControllerWith(adminRepo.Object);

        await controller.Create(new CreateTransactionRequest(
            _sellerId, 1000m, "NGN", "Test item", 7));

        adminRepo.Verify(a => a.AddAuditLogAsync(It.IsAny<AuditLog>()), Times.Never);
        _delegationService.Verify(d => d.NotifyExercisedAsync(
            It.IsAny<DelegationService.ValidatedDelegation>(), It.IsAny<Guid>(), It.IsAny<string>()), Times.Never);

        _escrowService.Verify(e => e.CreateTransactionAsync(
            It.Is<CreateTransactionCommand>(c =>
                c.SponsorUserId == null && c.DelegationId == null && c.CreatedByUserId == null)), Times.Once);
    }

    /// <summary>
    /// Covers Tests 8 (no delegation), 9 (expired), 10 (revoked) and 15 (scope
    /// violation) at the wiring level: whatever the §18 chain rejects, the escrow
    /// creation MUST NOT happen (§33 "If any authorization check fails, the
    /// operation MUST fail").
    /// </summary>
    [Theory]
    [InlineData("This sponsor has not delegated authority to you for this operation")]
    [InlineData("The delegation from this sponsor has expired — ask them to issue a new one")]
    [InlineData("The delegation from this sponsor has been revoked")]
    [InlineData("This delegation does not include the required scope (UseReputation)")]
    [InlineData("This delegation's authorization version was invalidated by a credential rotation")]
    [InlineData("Invalid sponsor Escrow ID")]
    public async Task Create_WithSponsor_WhenValidationFails_BlocksEscrowCreation(string validationError)
    {
        _delegationService
            .Setup(d => d.ValidateForOperationAsync(It.IsAny<DelegationService.ValidateForOperationCommand>()))
            .ReturnsAsync(Result.Failure<DelegationService.ValidatedDelegation>(validationError));

        var controller = CreateController();

        var result = await controller.Create(new CreateTransactionRequest(
            _sellerId, 1000m, "NGN", "Test item", 7, SponsorPublicId: "PG-SPONSOR-0001"));

        var badRequest = Assert.IsType<BadRequestObjectResult>(result);
        var error = Assert.IsType<ErrorResponse>(badRequest.Value);
        Assert.Contains(validationError, error.Error);
        _escrowService.Verify(e => e.CreateTransactionAsync(It.IsAny<CreateTransactionCommand>()), Times.Never);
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
    /// Creates a mocked AdminRepository for the §19 sponsorship-audit sink.
    /// (roadmap D-3: the controller writes a hash-chained authorization-chain record
    /// for sponsored transactions, best-effort — a stub sink is fine here.)
    /// </summary>
    private static AdminRepository CreateAdminRepositoryMock()
    {
        var adminCtx = new AdminDbContext(new DbContextOptionsBuilder<AdminDbContext>().Options);
        return new Mock<AdminRepository>(adminCtx, Mock.Of<ILogger<AdminRepository>>()).Object;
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
    /// Creates a mocked DelegationService (roadmap D-2). The §18 validation chain is
    /// unit-tested in DelegationServiceTests; here it is a stub the controller consults
    /// before any sponsorship attaches.
    /// </summary>
    private static Mock<DelegationService> CreateDelegationServiceMock()
    {
        var ctx = new IdentityDbContext(new DbContextOptionsBuilder<IdentityDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        return new Mock<DelegationService>(
            new DelegationRepository(ctx),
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
            Mock.Of<IEmailService>(),
            Mock.Of<IEventBus>(),
            Options.Create(new DelegationIssuanceOptions()),
            Mock.Of<ILogger<DelegationService>>());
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
