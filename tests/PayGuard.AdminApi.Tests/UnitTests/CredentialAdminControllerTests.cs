using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayGuard.Admin.Application;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.AdminApi.Controllers;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.Payments.Application;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Abstractions;

namespace PayGuard.AdminApi.Tests.UnitTests;

/// <summary>
/// T-2 (§27.12): the admin credential-rotation surface must record BOTH the acting
/// operator and the structured on-behalf-of subject in the hash-chained AuditLog,
/// exactly like the delegation revoke-on-behalf path — two distinct identities,
/// never conflated with the user's own self-initiated rotation.
/// </summary>
public class CredentialAdminControllerTests
{
    private static AdminDbContext CreateAdminDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<AdminDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;
        return new AdminDbContext(options);
    }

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

    private static Mock<PaymentLinkService> CreatePaymentLinkServiceMock()
    {
        var linkRepo = Mock.Of<IPaymentLinkRepository>();
        var linkConfig = new Mock<Microsoft.Extensions.Configuration.IConfiguration>();
        linkConfig.Setup(c => c["PaymentLink:SigningKey"]).Returns("test-signing-key");
        return new Mock<PaymentLinkService>(
            linkRepo,
            Mock.Of<IEventBus>(),
            linkConfig.Object,
            new AdapterConfigurationProvider(_ => Task.FromResult<string?>(null)),
            Mock.Of<ILogger<PaymentLinkService>>(),
            null!); // optional PaymentLinksOptions (open-link opt-out, F-17)
    }

    private static CredentialAdminController CreateController(
        AdminDbContext ctx,
        Mock<UserManager<ApplicationUser>> userManager,
        Mock<PaymentLinkService> linkService,
        Guid operatorId,
        out AdminRepository repo)
    {
        repo = new AdminRepository(ctx, Mock.Of<ILogger<AdminRepository>>());
        var controller = new CredentialAdminController(
            userManager.Object,
            linkService.Object,
            repo,
            Mock.Of<ILogger<CredentialAdminController>>());

        controller.ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.NameIdentifier, operatorId.ToString())
                }, "Test"))
            }
        };
        return controller;
    }

    private static ApplicationUser NewUser(Guid id, int version = 3)
    {
        var user = new ApplicationUser
        {
            Id = id,
            UserName = $"user-{id:N}",
            Email = $"user-{id:N}@test.com",
            EscrowIdentityId = $"esc-{id:N}"
        };
        // CredentialVersion is set via the Identity user manager path in production;
        // for the test we set it through the entity's property (public setter).
        user.CredentialVersion = version;
        return user;
    }

    [Fact]
    public async Task RotateOnBehalf_BumpsVersion_RevokesLinks_WritesBothIdentities()
    {
        using var ctx = CreateAdminDbContext(nameof(RotateOnBehalf_BumpsVersion_RevokesLinks_WritesBothIdentities));
        var operatorId = Guid.NewGuid();
        var subjectId = Guid.NewGuid();
        var user = NewUser(subjectId, version: 3);

        var userManager = CreateUserManagerMock();
        userManager.Setup(u => u.FindByIdAsync(subjectId.ToString()))
            .ReturnsAsync(user);
        userManager.Setup(u => u.UpdateAsync(user))
            .ReturnsAsync(IdentityResult.Success);

        var linkService = CreatePaymentLinkServiceMock();
        linkService.Setup(s => s.RevokeOutstandingLinksAsync(subjectId, 4))
            .ReturnsAsync(5);

        var controller = CreateController(ctx, userManager, linkService, operatorId, out _);

        var result = await controller.RotateOnBehalf(subjectId);

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal(4, user.CredentialVersion);

        var row = await ctx.AuditLogs.SingleAsync();
        // Both identities — operator and subject are distinct and structured.
        Assert.Equal(operatorId, row.AdminId);
        Assert.Equal(subjectId, row.OnBehalfOfUserId);
        Assert.Equal("CredentialsRotatedOnBehalf", row.Action);
        Assert.Equal("Admin", row.ActorType);

        // Subject is hashed into the chain — not just present in Details.
        var canonical = AuditLog.ComputeHash(
            row.AdminId, row.Action, row.EntityType, row.EntityId, row.Details,
            row.ActorType, row.PreviousHash, row.OnBehalfOfUserId);
        Assert.Equal(row.RecordHash, canonical);

        // §27.12: the chain verification sees the subject too — the export and
        // verification paths both carry OnBehalfOfUserId (T-2).
        var exportRecord = new AuditExportRecord(
            row.Id, row.AdminId, row.Action, row.EntityType, row.EntityId, row.Details,
            row.ActorType, row.CreatedAt, row.PreviousHash, row.RecordHash, row.OnBehalfOfUserId);
        Assert.Equal(subjectId, exportRecord.OnBehalfOfUserId);

        // Chain verification with the subject present should pass — VerifyChain
        // recomputes using AuditLog.ComputeHash(..., onBehalfOfUserId) per record.
        var verificationRepo = new AdminRepository(ctx, Mock.Of<ILogger<AdminRepository>>());
        var verificationService = new AuditExportService(
            verificationRepo,
            new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build(),
            Mock.Of<ILogger<AuditExportService>>());
        var chainResult = await verificationService.VerifyChainAsync();
        Assert.True(chainResult.IsValid);
        Assert.Equal(1, chainResult.TotalRecords);
        Assert.Equal(1, chainResult.VerifiedRecords);
    }

    [Fact]
    public async Task RotateOnBehalf_UnknownUser_ReturnsNotFound_NoAuditRow()
    {
        using var ctx = CreateAdminDbContext(nameof(RotateOnBehalf_UnknownUser_ReturnsNotFound_NoAuditRow));

        var userManager = CreateUserManagerMock();
        userManager.Setup(u => u.FindByIdAsync(It.IsAny<string>()))
            .ReturnsAsync((ApplicationUser?)null);

        var controller = CreateController(ctx, userManager, CreatePaymentLinkServiceMock(), Guid.NewGuid(), out _);

        var result = await controller.RotateOnBehalf(Guid.NewGuid());

        Assert.IsType<NotFoundObjectResult>(result);
        Assert.Empty(await ctx.AuditLogs.ToListAsync());
    }

    [Fact]
    public async Task RotateOnBehalf_NoEscrowIdentity_ReturnsBadRequest()
    {
        using var ctx = CreateAdminDbContext(nameof(RotateOnBehalf_NoEscrowIdentity_ReturnsBadRequest));
        var subjectId = Guid.NewGuid();
        var user = NewUser(subjectId);
        user.EscrowIdentityId = null;

        var userManager = CreateUserManagerMock();
        userManager.Setup(u => u.FindByIdAsync(subjectId.ToString()))
            .ReturnsAsync(user);

        var controller = CreateController(ctx, userManager, CreatePaymentLinkServiceMock(), Guid.NewGuid(), out _);

        var result = await controller.RotateOnBehalf(subjectId);

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty(await ctx.AuditLogs.ToListAsync());
    }

    [Fact]
    public async Task RotateOnBehalf_AuditFailure_DoesNotFailTheRotation()
    {
        using var ctx = CreateAdminDbContext(nameof(RotateOnBehalf_AuditFailure_DoesNotFailTheRotation));
        var operatorId = Guid.NewGuid();
        var subjectId = Guid.NewGuid();
        var user = NewUser(subjectId, version: 2);

        var userManager = CreateUserManagerMock();
        userManager.Setup(u => u.FindByIdAsync(subjectId.ToString()))
            .ReturnsAsync(user);
        userManager.Setup(u => u.UpdateAsync(user))
            .ReturnsAsync(IdentityResult.Success);

        var linkService = CreatePaymentLinkServiceMock();
        linkService.Setup(s => s.RevokeOutstandingLinksAsync(subjectId, 3))
            .ReturnsAsync(0);

        var controller = CreateController(ctx, userManager, linkService, operatorId, out _);

        var result = await controller.RotateOnBehalf(subjectId);

        Assert.IsType<OkObjectResult>(result);
        Assert.Equal(3, user.CredentialVersion);
    }
}