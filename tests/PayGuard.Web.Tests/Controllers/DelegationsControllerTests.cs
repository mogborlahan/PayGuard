using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using PayGuard.Identity.Application;
using PayGuard.Identity.Domain;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Abstractions;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Extensions;
using PayGuard.Web.Controllers;

namespace PayGuard.Web.Tests.Controllers;

/// <summary>
/// D-1 (EscrowID_Hardening roadmap): DelegationsController wiring — authenticated
/// delegator-only endpoints over the (fully unit-tested) DelegationService.
/// </summary>
public class DelegationsControllerTests
{
    private readonly Mock<DelegationService> _service;
    private readonly DelegationsController _controller;

    private static readonly Guid UserId = Guid.NewGuid();

    public DelegationsControllerTests()
    {
        var ctx = new PayGuard.Identity.Infrastructure.IdentityDbContext(
            new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<PayGuard.Identity.Infrastructure.IdentityDbContext>()
                .Options); // options-less like PaymentLinksControllerTests' EscrowDbContext — queries never execute (service is mocked)
        _service = new Mock<DelegationService>(
            new PayGuard.Identity.Infrastructure.DelegationRepository(ctx),
            new Mock<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>(
                Mock.Of<Microsoft.AspNetCore.Identity.IUserStore<ApplicationUser>>(),
                Mock.Of<Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Identity.IdentityOptions>>(),
                Mock.Of<Microsoft.AspNetCore.Identity.IPasswordHasher<ApplicationUser>>(),
                Array.Empty<Microsoft.AspNetCore.Identity.IUserValidator<ApplicationUser>>(),
                Array.Empty<Microsoft.AspNetCore.Identity.IPasswordValidator<ApplicationUser>>(),
                Mock.Of<Microsoft.AspNetCore.Identity.ILookupNormalizer>(),
                Mock.Of<Microsoft.AspNetCore.Identity.IdentityErrorDescriber>(),
                Mock.Of<System.IServiceProvider>(),
                Mock.Of<ILogger<Microsoft.AspNetCore.Identity.UserManager<ApplicationUser>>>()).Object,
            Mock.Of<IEmailService>(),
            Mock.Of<IEventBus>(),
            Microsoft.Extensions.Options.Options.Create(new DelegationIssuanceOptions()),
            Mock.Of<ILogger<DelegationService>>());

        var linkRepo = Mock.Of<PayGuard.Payments.Application.IPaymentLinkRepository>();
        var linkConfig = new Mock<Microsoft.Extensions.Configuration.IConfiguration>();
        linkConfig.Setup(c => c["PaymentLink:SigningKey"]).Returns("test-signing-key");
        var linkService = new Mock<PaymentLinkService>(
            linkRepo,
            Mock.Of<IEventBus>(),
            linkConfig.Object,
            new PayGuard.Shared.Abstractions.AdapterConfigurationProvider(_ => Task.FromResult<string?>(null)),
            Mock.Of<ILogger<PaymentLinkService>>(),
            null!); // optional PaymentLinksOptions (open-link opt-out, F-17)

        // G-1: high-risk scopes demand a fresh step-up credential. Default mock
        // accepts any token; individual tests override to exercise rejections.
        var stepUpService = new Mock<IStepUpService>();
        stepUpService.Setup(s => s.ValidateStepUpTokenAsync(
                It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        _stepUpService = stepUpService;
        _userManager = CreateUserManagerMock();

        _controller = new DelegationsController(
            _service.Object, linkService.Object, _stepUpService.Object, _userManager.Object,
            Mock.Of<ILogger<DelegationsController>>());
        var claims = new List<System.Security.Claims.Claim>
        {
            new(System.Security.Claims.ClaimTypes.NameIdentifier, UserId.ToString()),
        };
        _controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new System.Security.Claims.ClaimsPrincipal(
                    new System.Security.Claims.ClaimsIdentity(claims, "TestAuth"))
            }
        };
    }

    private readonly Mock<IStepUpService> _stepUpService;
    private readonly Mock<UserManager<ApplicationUser>> _userManager;

    /// <summary>
    /// Creates a mockable UserManager (Castle can't proxy UserManager via Mock.Of).
    /// </summary>
    private static Mock<UserManager<ApplicationUser>> CreateUserManagerMock()
    {
        return new Mock<UserManager<ApplicationUser>>(
            Mock.Of<IUserStore<ApplicationUser>>(),
            Mock.Of<IOptions<IdentityOptions>>(),
            Mock.Of<IPasswordHasher<ApplicationUser>>(),
            Array.Empty<IUserValidator<ApplicationUser>>(),
            Array.Empty<IPasswordValidator<ApplicationUser>>(),
            Mock.Of<ILookupNormalizer>(),
            Mock.Of<IdentityErrorDescriber>(),
            Mock.Of<IServiceProvider>(),
            Mock.Of<ILogger<UserManager<ApplicationUser>>>());
    }

    private static DelegationService.DelegationResult NewResult() => new(
        Guid.NewGuid(), UserId, Guid.NewGuid(), "purpose",
        DelegationScope.CreateEscrow, false, 7, "Active",
        DateTime.UtcNow, DateTime.UtcNow.AddHours(4), null);

    [Fact]
    public async Task Create_WhenServiceSucceeds_ReturnsOkWithResult()
    {
        var expected = NewResult();
        _service.Setup(s => s.CreateAsync(It.IsAny<DelegationService.CreateDelegationCommand>()))
            .ReturnsAsync(Result.Success(expected));

        // CreateEscrow is high-risk (G-1) — supply a valid step-up token so this
        // issuance-plumbing test reaches the service.
        _controller.ControllerContext.HttpContext.Request.Headers["X-Step-Up-Token"] = "valid-token";

        var response = await _controller.Create(
            new CreateDelegationRequest("PG-ABC-12345", "Cover my shop orders", DelegationScope.CreateEscrow, null));

        var ok = Assert.IsType<OkObjectResult>(response);
        Assert.Equal(expected, ok.Value);
        // §11: the delegator is the AUTHENTICATED user, not anything client-supplied
        _service.Verify(s => s.CreateAsync(It.Is<DelegationService.CreateDelegationCommand>(
            c => c.DelegatorUserId == UserId)), Times.Once);
    }

    [Fact]
    public async Task Create_WhenServiceFails_ReturnsBadRequest()
    {
        _service.Setup(s => s.CreateAsync(It.IsAny<DelegationService.CreateDelegationCommand>()))
            .ReturnsAsync(Result.Failure<DelegationService.DelegationResult>(
                "A delegation may not live longer than 24 hours from now (issuance ceiling, §16)"));

        // CreateEscrow is high-risk (G-1) — supply a valid step-up token so this
        // ceiling-plumbing test reaches the service.
        _controller.ControllerContext.HttpContext.Request.Headers["X-Step-Up-Token"] = "valid-token";

        var response = await _controller.Create(
            new CreateDelegationRequest("PG-ABC-12345", "purpose", DelegationScope.CreateEscrow,
                DateTime.UtcNow.AddHours(72)));

        var badRequest = Assert.IsType<BadRequestObjectResult>(response);
        var error = Assert.IsType<ErrorResponse>(badRequest.Value);
        Assert.Contains("ceiling", error.Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("hi")]
    public async Task Create_WithInvalidPurpose_IsRejectedBeforeService(string purpose)
    {
        var response = await _controller.Create(
            new CreateDelegationRequest("PG-ABC-12345", purpose, DelegationScope.CreateEscrow, null));

        Assert.IsType<BadRequestObjectResult>(response);
        _service.Verify(s => s.CreateAsync(It.IsAny<DelegationService.CreateDelegationCommand>()), Times.Never);
    }

    [Fact]
    public async Task GetGranted_ReturnsOkWithRows()
    {
        var rows = new List<DelegationService.DelegationResult> { NewResult() };
        _service.Setup(s => s.GetGrantedAsync(UserId))
            .ReturnsAsync(Result.Success<IReadOnlyList<DelegationService.DelegationResult>>(rows));

        var response = await _controller.GetGranted();

        var ok = Assert.IsType<OkObjectResult>(response);
        Assert.Equal(rows, ok.Value);
    }

    [Fact]
    public async Task GetReceived_ReturnsOkWithRows()
    {
        var rows = new List<DelegationService.DelegationResult> { NewResult() };
        _service.Setup(s => s.GetReceivedAsync(UserId))
            .ReturnsAsync(Result.Success<IReadOnlyList<DelegationService.DelegationResult>>(rows));

        var response = await _controller.GetReceived();

        var ok = Assert.IsType<OkObjectResult>(response);
        Assert.Equal(rows, ok.Value);
    }

    [Fact]
    public async Task Revoke_WhenServiceSucceeds_ReturnsOk()
    {
        _service.Setup(s => s.RevokeAsync(It.IsAny<Guid>(), UserId)).ReturnsAsync(Result.Success());

        var response = await _controller.Revoke(Guid.NewGuid());

        Assert.IsType<OkObjectResult>(response);
    }

    [Fact]
    public async Task Revoke_WhenNotDelegator_ReturnsBadRequest()
    {
        // §14/§27.4: only the delegator revokes — the service enforces it, the
        // controller surfaces the failure.
        _service.Setup(s => s.RevokeAsync(It.IsAny<Guid>(), It.IsAny<Guid>()))
            .ReturnsAsync(Result.Failure("Only the delegator can revoke a delegation"));

        var response = await _controller.Revoke(Guid.NewGuid());

        var badRequest = Assert.IsType<BadRequestObjectResult>(response);
        var error = Assert.IsType<ErrorResponse>(badRequest.Value);
        Assert.Contains("Only the delegator", error.Error);
    }

    // ── G-1: step-up authentication for high-risk scopes (spec §16, roadmap G-1) ──

    [Fact]
    public async Task Create_HighRiskScope_WithoutStepUp_ReturnsUnauthorized()
    {
        // §27.10: a hijacked session must not mint USE_REPUTATION authority without
        // a fresh step-up credential.
        var response = await _controller.Create(
            new CreateDelegationRequest("PG-ABC-12345", "purpose", DelegationScope.UseReputation, null));

        Assert.IsType<UnauthorizedObjectResult>(response);
        _service.Verify(s => s.CreateAsync(It.IsAny<DelegationService.CreateDelegationCommand>()), Times.Never);
    }

    [Fact]
    public async Task Create_UnrestrictedCreateEscrow_WithoutStepUp_ReturnsUnauthorized()
    {
        // Unrestricted CREATE_ESCROW is high-risk per G-1 (no counterparty/transaction pin).
        var response = await _controller.Create(
            new CreateDelegationRequest("PG-ABC-12345", "purpose", DelegationScope.CreateEscrow, null));

        Assert.IsType<UnauthorizedObjectResult>(response);
        _service.Verify(s => s.CreateAsync(It.IsAny<DelegationService.CreateDelegationCommand>()), Times.Never);
    }

    [Fact]
    public async Task Create_HighRiskScope_WithValidStepUpToken_Proceeds()
    {
        _service.Setup(s => s.CreateAsync(It.IsAny<DelegationService.CreateDelegationCommand>()))
            .ReturnsAsync(Result.Success(NewResult()));

        _controller.ControllerContext.HttpContext.Request.Headers["X-Step-Up-Token"] = "valid-token";

        var response = await _controller.Create(
            new CreateDelegationRequest("PG-ABC-12345", "purpose", DelegationScope.UseReputation, null));

        Assert.IsType<OkObjectResult>(response);
        _stepUpService.Verify(s => s.ValidateStepUpTokenAsync(
            UserId, "valid-token", "create_delegation", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Create_HighRiskScope_WithValidPassword_Proceeds()
    {
        _service.Setup(s => s.CreateAsync(It.IsAny<DelegationService.CreateDelegationCommand>()))
            .ReturnsAsync(Result.Success(NewResult()));

        var user = new ApplicationUser { Id = UserId, UserName = "delegator" };
        _userManager.Setup(m => m.FindByIdAsync(UserId.ToString())).ReturnsAsync(user);
        _userManager.Setup(m => m.CheckPasswordAsync(user, "correct-password")).ReturnsAsync(true);

        _controller.ControllerContext.HttpContext.Request.Headers["X-Step-Up-Password"] = "correct-password";

        var response = await _controller.Create(
            new CreateDelegationRequest("PG-ABC-12345", "purpose", DelegationScope.CreateEscrow, null));

        Assert.IsType<OkObjectResult>(response);
    }

    [Fact]
    public async Task Create_HighRiskScope_WithInvalidStepUpToken_ReturnsUnauthorized()
    {
        _stepUpService.Setup(s => s.ValidateStepUpTokenAsync(
                It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        _controller.ControllerContext.HttpContext.Request.Headers["X-Step-Up-Token"] = "expired-token";

        var response = await _controller.Create(
            new CreateDelegationRequest("PG-ABC-12345", "purpose", DelegationScope.UseReputation, null));

        Assert.IsType<UnauthorizedObjectResult>(response);
        _service.Verify(s => s.CreateAsync(It.IsAny<DelegationService.CreateDelegationCommand>()), Times.Never);
    }

    [Fact]
    public async Task Create_LowRiskScope_WithoutStepUp_Proceeds()
    {
        // CreateEscrowLink (or any counterparty-pinned scope) is low-risk — no step-up.
        _service.Setup(s => s.CreateAsync(It.IsAny<DelegationService.CreateDelegationCommand>()))
            .ReturnsAsync(Result.Success(NewResult()));

        var response = await _controller.Create(
            new CreateDelegationRequest("PG-ABC-12345", "purpose", DelegationScope.CreateEscrowLink, null));

        Assert.IsType<OkObjectResult>(response);
        _stepUpService.Verify(s => s.ValidateStepUpTokenAsync(
            It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
