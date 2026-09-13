using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayGuard.Admin.Domain;
using PayGuard.Admin.Infrastructure;
using PayGuard.AdminApi.Controllers;
using PayGuard.Identity.Application;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.Abstractions;

namespace PayGuard.AdminApi.Tests.UnitTests;

/// <summary>
/// T-2 (§27.12): the admin revoke-on-behalf surface must record BOTH the acting
/// operator and the structured on-behalf-of subject in the hash-chained AuditLog —
/// two distinct identities, never conflated, both covered by the record hash.
/// </summary>
public class DelegationAdminControllerTests
{
    private static AdminDbContext CreateDbContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<AdminDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;
        return new AdminDbContext(options);
    }

    private static Mock<DelegationService> CreateDelegationServiceMock()
    {
        // DelegationService has no parameterless ctor — build a Mock with real
        // stand-ins, mirroring the Web controller-test convention.
        var ctx = new IdentityDbContext(
            new DbContextOptionsBuilder<IdentityDbContext>().Options);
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

    private static DelegationAdminController CreateController(
        AdminDbContext ctx,
        DelegationService delegationService,
        Guid operatorId,
        out AdminRepository repo)
    {
        repo = new AdminRepository(ctx, Mock.Of<ILogger<AdminRepository>>());
        var controller = new DelegationAdminController(
            delegationService,
            repo,
            Mock.Of<ILogger<DelegationAdminController>>());

        // Authenticated operator identity (ClaimTypes.NameIdentifier = GetUserId()).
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

    [Fact]
    public async Task RevokeOnBehalf_WritesBothIdentities_ToHashChainedAuditLog()
    {
        using var ctx = CreateDbContext(nameof(RevokeOnBehalf_WritesBothIdentities_ToHashChainedAuditLog));
        var operatorId = Guid.NewGuid();
        var subjectId = Guid.NewGuid();
        var delegationId = Guid.NewGuid();

        var service = CreateDelegationServiceMock();
        service.Setup(s => s.AdminRevokeAsync(delegationId, operatorId))
            .ReturnsAsync(Result.Success(subjectId));

        var controller = CreateController(ctx, service.Object, operatorId, out _);

        var result = await controller.RevokeOnBehalf(delegationId);

        Assert.IsType<OkObjectResult>(result);

        var row = await ctx.AuditLogs.SingleAsync();
        // Both identities recorded — operator and subject are distinct and structured.
        Assert.Equal(operatorId, row.AdminId);
        Assert.Equal(subjectId, row.OnBehalfOfUserId);
        Assert.Equal("delegation.admin_revoke", row.Action);
        Assert.Equal(delegationId.ToString(), row.EntityId);

        // The subject is hashed into the chain — not just present in Details.
        var canonical = AuditLog.ComputeHash(
            row.AdminId, row.Action, row.EntityType, row.EntityId, row.Details,
            row.ActorType, row.PreviousHash, row.OnBehalfOfUserId);
        Assert.Equal(row.RecordHash, canonical);
    }

    [Fact]
    public async Task RevokeOnBehalf_NotFound_ReturnsBadRequest_NoAuditRow()
    {
        using var ctx = CreateDbContext(nameof(RevokeOnBehalf_NotFound_ReturnsBadRequest_NoAuditRow));

        var service = CreateDelegationServiceMock();
        service.Setup(s => s.AdminRevokeAsync(It.IsAny<Guid>(), It.IsAny<Guid>()))
            .ReturnsAsync(Result.Failure<Guid>("Delegation not found"));

        var controller = CreateController(ctx, service.Object, Guid.NewGuid(), out _);

        var result = await controller.RevokeOnBehalf(Guid.NewGuid());

        Assert.IsType<BadRequestObjectResult>(result);
        Assert.Empty(await ctx.AuditLogs.ToListAsync());
    }
}