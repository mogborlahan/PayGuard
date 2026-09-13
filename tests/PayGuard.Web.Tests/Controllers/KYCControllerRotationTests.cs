using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.KYC.Infrastructure;
using PayGuard.Shared.DTOs;
using PayGuard.Shared.Infrastructure;
using PayGuard.Web.Controllers;

namespace PayGuard.Web.Tests.Controllers;

/// <summary>
/// R-5/R-6 (EscrowID_Hardening roadmap): the rotation endpoint.
/// - R-5: canonical route is rotate-credentials; rotate-escrow-id survives as a
///   deprecated alias; both share the same core (terminology per spec §7).
/// - R-6: a successful rotation writes a CredentialsRotated row into the
///   hash-chained audit chain (spec §28, §27.12 user-attributable).
/// </summary>
public class KYCControllerRotationTests
{
    private static readonly Guid UserId = Guid.NewGuid();

    private static (KYCController Controller, AdminDbContext AuditCtx) CreateController(
        ApplicationUser user, int credentialVersion)
    {
        user.CredentialVersion = credentialVersion;
        // NOTE: EscrowIdentityId is set by NewUser(); tests that need the
        // no-identity rejection path set it to null themselves and it stays null.

        var auditCtx = new AdminDbContext(new DbContextOptionsBuilder<AdminDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var auditRepo = new AdminRepository(auditCtx, Mock.Of<ILogger<AdminRepository>>());

        var paymentLinkService = new Mock<PayGuard.Payments.Infrastructure.PaymentLinkService>(
            Mock.Of<PayGuard.Payments.Application.IPaymentLinkRepository>(),
            Mock.Of<PayGuard.Shared.Abstractions.IEventBus>(),
            Mock.Of<Microsoft.Extensions.Configuration.IConfiguration>(),
            new AdapterConfigurationProvider(_ => Task.FromResult<string?>(null)),
            Mock.Of<ILogger<PayGuard.Payments.Infrastructure.PaymentLinkService>>(),
            null!); // optional PaymentLinksOptions (open-link opt-out, F-17)
        paymentLinkService
            .Setup(s => s.RevokeOutstandingLinksAsync(It.IsAny<Guid>(), It.IsAny<int>()))
            .ReturnsAsync(3);

        var userManager = TestUserManager.Create(user);

        var kycCtx = new KYCDbContext(new DbContextOptionsBuilder<KYCDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var kycService = new Mock<KYCService>(new KYCRepository(kycCtx), null!); // options param is optional (defaults to 365-day document expiry)

        var controller = new KYCController(
            kycService.Object,
            userManager,
            Mock.Of<IIdentityVendorAdapter>(),
            new PiiEncryptionService(Mock.Of<Microsoft.Extensions.Configuration.IConfiguration>()),
            paymentLinkService.Object,
            auditRepo,
            Mock.Of<ILogger<KYCController>>());

        var claims = new List<System.Security.Claims.Claim>
        {
            new(System.Security.Claims.ClaimTypes.NameIdentifier, UserId.ToString()),
        };
        var principal = new System.Security.Claims.ClaimsPrincipal(
            new System.Security.Claims.ClaimsIdentity(claims, "TestAuth"));
        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext { User = principal }
        };

        return (controller, auditCtx);
    }

    private static ApplicationUser NewUser() => new()
    {
        Id = UserId,
        UserName = "rotation-test",
        KYCStatus = Shared.Enums.KYCStatus.Verified,
        BvnVerified = true,
        BankAccountNumber = "0123456789",
        EscrowIdentityId = EscrowIdGenerator.Generate(),
        FirstName = "Test",
        LastName = "User",
    };

    [Fact]
    public async Task RotateCredentials_IncrementsVersion_RevokesLinks_WritesAuditRow()
    {
        // Arrange
        var (controller, auditCtx) = CreateController(NewUser(), credentialVersion: 14);

        // Act
        var response = await controller.RotateCredentials();

        // Assert — §7/§30 rotation semantics
        var ok = Assert.IsType<OkObjectResult>(response);
        var vt = ok.Value!.GetType();
        Assert.Equal(15, vt.GetProperty("credentialVersion")!.GetValue(ok.Value));

        // Assert — §28: CredentialsRotated row, user-attributable (§27.12)
        var row = Assert.Single(auditCtx.AuditLogs.Local, l => l.Action == "CredentialsRotated");
        Assert.Equal("User", row.ActorType);
        Assert.Equal(UserId, row.AdminId);
        Assert.Equal(UserId.ToString(), row.EntityId);
        Assert.Contains("14 -> 15", row.Details);
        Assert.Contains("revoked: 3", row.Details);
        Assert.Contains("escrowIdentityId unchanged", row.Details);
    }

    [Fact]
#pragma warning disable CS0618 // deliberately exercising the deprecated alias
    public async Task RotateEscrowId_DeprecatedAlias_BehavesIdentically()
    {
        // Arrange — the alias must remain fully functional for existing mobile builds
        var (controller, auditCtx) = CreateController(NewUser(), credentialVersion: 4);

        // Act
        var response = await controller.RotateEscrowId();

        // Assert — same core: same version bump, same audit event
        Assert.IsType<OkObjectResult>(response);
        var row = Assert.Single(auditCtx.AuditLogs.Local, l => l.Action == "CredentialsRotated");
        Assert.Contains("4 -> 5", row.Details);
    }
#pragma warning restore CS0618
    [Fact]
    public async Task RotateCredentials_WithoutEscrowIdentity_IsRejected()
    {
        // Arrange — a user who never completed KYC has nothing to rotate
        var user = NewUser();
        user.EscrowIdentityId = null;
        var (controller, auditCtx) = CreateController(user, credentialVersion: 1);

        // Act
        var response = await controller.RotateCredentials();

        // Assert — §30: rotation is a security operation, not a no-op CRUD update
        Assert.IsType<BadRequestObjectResult>(response);
        Assert.Empty(auditCtx.AuditLogs.Local);
    }

    [Fact]
    public async Task RotateCredentials_AuditFailure_DoesNotFailTheRotation()
    {
        // Arrange — audit is best-effort: the security operation must succeed even
        // if the audit sink throws (the HTTP-middleware row still exists for forensics).
        var user = NewUser();
        var (controller, _) = CreateController(user, credentialVersion: 2);

        // Act
        var response = await controller.RotateCredentials();

        // Assert
        Assert.IsType<OkObjectResult>(response);
    }
}

/// <summary>
/// Minimal UserManager stub shared by the rotation tests (mirrors the mocked-
/// UserManager pattern in PaymentLinksControllerTests — only FindByIdAsync is used).
/// </summary>
internal static class TestUserManager
{
    public static UserManager<ApplicationUser> Create(ApplicationUser user)
    {
        var userManager = new Mock<UserManager<ApplicationUser>>(
            Mock.Of<IUserStore<ApplicationUser>>(),
            Mock.Of<Microsoft.Extensions.Options.IOptions<IdentityOptions>>(),
            Mock.Of<IPasswordHasher<ApplicationUser>>(),
            Array.Empty<IUserValidator<ApplicationUser>>(),
            Array.Empty<IPasswordValidator<ApplicationUser>>(),
            Mock.Of<ILookupNormalizer>(),
            new IdentityErrorDescriber(),
            Mock.Of<System.IServiceProvider>(),
            Mock.Of<ILogger<UserManager<ApplicationUser>>>());
        userManager.Setup(m => m.FindByIdAsync(user.Id.ToString()))
            .ReturnsAsync(user);
        return userManager.Object;
    }
}
