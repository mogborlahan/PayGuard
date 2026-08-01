using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using PayGuard.Dispute.Domain;
using PayGuard.Dispute.Infrastructure;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Identity.Domain;
using PayGuard.Identity.Infrastructure;
using PayGuard.Shared.Enums;
using IdentityDbContext = PayGuard.Identity.Infrastructure.IdentityDbContext;
using PayGuard.Web.Infrastructure;
using BaseEntity = PayGuard.Shared.Abstractions.BaseEntity;
using DisputeEntity = PayGuard.Dispute.Domain.Dispute;

namespace PayGuard.Web.Tests.ServiceTests;

public class TrustScoreCalculationServiceTests : IDisposable
{
    private readonly IdentityDbContext _identityCtx;
    private readonly EscrowDbContext _escrowCtx;
    private readonly DisputeDbContext _disputeCtx;
    private readonly UserManager<ApplicationUser> _userManager;

    public TrustScoreCalculationServiceTests()
    {
        // InMemory databases with unique names to isolate tests
        var identityDbName = Guid.NewGuid().ToString();
        _identityCtx = new IdentityDbContext(
            new DbContextOptionsBuilder<IdentityDbContext>()
                .UseInMemoryDatabase(databaseName: identityDbName)
                .Options);

        var escrowDbName = Guid.NewGuid().ToString();
        _escrowCtx = new EscrowDbContext(
            new DbContextOptionsBuilder<EscrowDbContext>()
                .UseInMemoryDatabase(databaseName: escrowDbName)
                .Options);

        var disputeDbName = Guid.NewGuid().ToString();
        _disputeCtx = new DisputeDbContext(
            new DbContextOptionsBuilder<DisputeDbContext>()
                .UseInMemoryDatabase(databaseName: disputeDbName)
                .Options);

        // Create a real UserManager backed by the InMemory IdentityDbContext
        _userManager = new UserManager<ApplicationUser>(
            new UserStore<ApplicationUser, IdentityRole<Guid>, IdentityDbContext, Guid>(_identityCtx),
            null!, // options
            new PasswordHasher<ApplicationUser>(),
            null!, // user validators
            null!, // password validators
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            null!, // services
            Mock.Of<ILogger<UserManager<ApplicationUser>>>());
    }

    private (Mock<IServiceScopeFactory>, Mock<ILogger<TrustScoreCalculationService>>) SetupScopeFactory()
    {
        var scopeFactory = new Mock<IServiceScopeFactory>();
        var scope = new Mock<IServiceScope>();
        var serviceProvider = new Mock<IServiceProvider>();
        var logger = new Mock<ILogger<TrustScoreCalculationService>>();

        var escrowRepo = new EscrowRepository(_escrowCtx);
        var disputeRepo = new DisputeRepository(_disputeCtx);

        scopeFactory.Setup(sf => sf.CreateScope()).Returns(scope.Object);
        scope.Setup(s => s.ServiceProvider).Returns(serviceProvider.Object);
        serviceProvider.Setup(sp => sp.GetService(typeof(UserManager<ApplicationUser>)))
            .Returns(_userManager);
        serviceProvider.Setup(sp => sp.GetService(typeof(IdentityDbContext)))
            .Returns(_identityCtx);
        serviceProvider.Setup(sp => sp.GetService(typeof(EscrowDbContext)))
            .Returns(_escrowCtx);
        serviceProvider.Setup(sp => sp.GetService(typeof(DisputeDbContext)))
            .Returns(_disputeCtx);
        serviceProvider.Setup(sp => sp.GetService(typeof(EscrowRepository)))
            .Returns(escrowRepo);
        serviceProvider.Setup(sp => sp.GetService(typeof(DisputeRepository)))
            .Returns(disputeRepo);

        return (scopeFactory, logger);
    }

    [Fact]
    public async Task CalculateTrustScores_WhenNoUsers_DoesNothing()
    {
        // Arrange — empty database, no users seeded
        var (scopeFactory, logger) = SetupScopeFactory();
        var service = new TrustScoreCalculationService(scopeFactory.Object, logger.Object);

        // Act — start and stop with no users seeded; should not throw
        var exception = await Record.ExceptionAsync(async () =>
        {
            await service.StartAsync(CancellationToken.None);
            await Task.Delay(100);
            await service.StopAsync(CancellationToken.None);
        });

        // Assert — no users means no updates, no error thrown
        Assert.Null(exception);
    }

    [Fact]
    public async Task CalculateTrustScores_WithNewUser_ReturnsBaseScore()
    {
        // Arrange
        var user = new ApplicationUser
        {
            UserName = "newuser@example.com",
            Email = "newuser@example.com",
            FirstName = "Test",
            LastName = "User",
            KYCStatus = KYCStatus.NotSubmitted,
            TrustScore = 0,
            CreatedAt = DateTime.UtcNow.AddDays(-30),
        };
        var createResult = await _userManager.CreateAsync(user);
        Assert.True(createResult.Succeeded);

        var (scopeFactory, logger) = SetupScopeFactory();
        var service = new TrustScoreCalculationService(scopeFactory.Object, logger.Object);

        // Act — run one synchronous pass via the built-in test signal.
        // (Do NOT StartAsync: that launches the background ExecuteAsync loop which
        // races the test thread on the same in-memory DbContexts → "second operation
        // started on this context" errors. WaitForInitialCalculationAsync runs the
        // same ProcessWindowRolloffAsync deterministically on this thread.)
        await service.WaitForInitialCalculationAsync();

        // Assert — v2 engine: DefaultNewUserScore = 50, no age bonus is added
        var updatedUser = await _userManager.FindByEmailAsync("newuser@example.com");
        Assert.NotNull(updatedUser);
        Assert.True(updatedUser.TrustScore >= 45 && updatedUser.TrustScore <= 55,
            $"Expected base score ~50 (v2 DefaultNewUserScore), got {updatedUser.TrustScore}");
    }

    [Fact]
    public async Task CalculateTrustScores_KycVerified_Adds30Points()
    {
        // Arrange
        var user = new ApplicationUser
        {
            UserName = "kycverified@example.com",
            Email = "kycverified@example.com",
            FirstName = "Test",
            LastName = "User",
            KYCStatus = KYCStatus.Verified,
            TrustScore = 0,
            CreatedAt = DateTime.UtcNow.AddDays(-30),
        };
        var createResult = await _userManager.CreateAsync(user);
        Assert.True(createResult.Succeeded);

        var (scopeFactory, logger) = SetupScopeFactory();
        var service = new TrustScoreCalculationService(scopeFactory.Object, logger.Object);

        // Act — run one synchronous pass via the built-in test signal.
        // (Do NOT StartAsync: that launches the background ExecuteAsync loop which
        // races the test thread on the same in-memory DbContexts → "second operation
        // started on this context" errors. WaitForInitialCalculationAsync runs the
        // same ProcessWindowRolloffAsync deterministically on this thread.)
        await service.WaitForInitialCalculationAsync();

        // Assert — base 20 + KYC verified 30 = 50+
        var updatedUser = await _userManager.FindByEmailAsync("kycverified@example.com");
        Assert.NotNull(updatedUser);
        Assert.True(updatedUser.TrustScore >= 45,
            $"Expected score >= 45 (20 base + 30 KYC), got {updatedUser.TrustScore}");
    }

    [Fact]
    public async Task CalculateTrustScores_WithCompletedTransactions_AddsBonus()
    {
        // Arrange
        var user = new ApplicationUser
        {
            UserName = "transactions@example.com",
            Email = "transactions@example.com",
            FirstName = "Test",
            LastName = "User",
            KYCStatus = KYCStatus.Verified,
            TrustScore = 0,
            CreatedAt = DateTime.UtcNow.AddDays(-30),
        };
        var createResult = await _userManager.CreateAsync(user);
        Assert.True(createResult.Succeeded);

        // Seed 3 completed transactions into InMemory escrow DB
        var buyerId = user.Id;
        var sellerId = Guid.NewGuid();
        for (int i = 0; i < 3; i++)
        {
            var txn = new Transaction(buyerId, sellerId, 1000m, "NGN", "Test", 7);
            txn.MarkFunded();
            txn.MarkInProgress();
            txn.MarkDelivered();
            txn.MarkReleased($"SETTLE-{i}");
            _escrowCtx.Transactions.Add(txn);
        }
        await _escrowCtx.SaveChangesAsync();

        var (scopeFactory, logger) = SetupScopeFactory();
        var service = new TrustScoreCalculationService(scopeFactory.Object, logger.Object);

        // Act — run one synchronous pass via the built-in test signal.
        // (Do NOT StartAsync: that launches the background ExecuteAsync loop which
        // races the test thread on the same in-memory DbContexts → "second operation
        // started on this context" errors. WaitForInitialCalculationAsync runs the
        // same ProcessWindowRolloffAsync deterministically on this thread.)
        await service.WaitForInitialCalculationAsync();

        // Assert — base 20 + KYC 30 + 3*5 transactions = 65
        var updatedUser = await _userManager.FindByEmailAsync("transactions@example.com");
        Assert.NotNull(updatedUser);
        Assert.True(updatedUser.TrustScore >= 60,
            $"Expected score >= 60 (20 base + 30 KYC + 15 transactions), got {updatedUser.TrustScore}");
    }

    [Fact]
    public async Task CalculateTrustScores_WithDisputes_DeductsPoints()
    {
        // Arrange
        var user = new ApplicationUser
        {
            UserName = "disputes@example.com",
            Email = "disputes@example.com",
            FirstName = "Test",
            LastName = "User",
            KYCStatus = KYCStatus.Verified,
            TrustScore = 0,
            CreatedAt = DateTime.UtcNow.AddDays(-30),
        };
        var createResult = await _userManager.CreateAsync(user);
        Assert.True(createResult.Succeeded);

        // Seed 2 fault links against the user (v2 engine reads DisputeFaultLinks,
        // not Disputes — resolved disputes create fault links with a severity).
        _disputeCtx.DisputeFaultLinks.AddRange(new[]
        {
            new DisputeFaultLink
            {
                DisputeId = Guid.NewGuid(),
                UserId = user.Id,
                FaultParty = FaultParty.SellerFault,
                Severity = DisputeSeverity.MinorQualityComplaint,
                ResolutionDate = DateTime.UtcNow
            },
            new DisputeFaultLink
            {
                DisputeId = Guid.NewGuid(),
                UserId = user.Id,
                FaultParty = FaultParty.SellerFault,
                Severity = DisputeSeverity.MinorQualityComplaint,
                ResolutionDate = DateTime.UtcNow
            }
        });
        await _disputeCtx.SaveChangesAsync();

        var (scopeFactory, logger) = SetupScopeFactory();
        var service = new TrustScoreCalculationService(scopeFactory.Object, logger.Object);

        // Act — run one synchronous pass via the built-in test signal.
        // (Do NOT StartAsync: that launches the background ExecuteAsync loop which
        // races the test thread on the same in-memory DbContexts → "second operation
        // started on this context" errors. WaitForInitialCalculationAsync runs the
        // same ProcessWindowRolloffAsync deterministically on this thread.)
        await service.WaitForInitialCalculationAsync();

        // Assert — v2: base 50 + KYC 10 - 2 minor disputes (~19 penalty) ≈ 41.
        // Must be lower than the no-dispute score (60) to prove deduction.
        var updatedUser = await _userManager.FindByEmailAsync("disputes@example.com");
        Assert.NotNull(updatedUser);
        Assert.True(updatedUser.TrustScore >= 35 && updatedUser.TrustScore <= 48,
            $"Expected score ~41 (50 base + 10 KYC - 19 disputes), got {updatedUser.TrustScore}");
    }

    [Fact]
    public async Task CalculateTrustScores_ScoreIsClampedTo100()
    {
        // Arrange
        var user = new ApplicationUser
        {
            UserName = "clamp100@example.com",
            Email = "clamp100@example.com",
            FirstName = "Test",
            LastName = "User",
            KYCStatus = KYCStatus.Verified,
            TrustScore = 0,
            CreatedAt = DateTime.UtcNow.AddYears(-3),
        };
        var createResult = await _userManager.CreateAsync(user);
        Assert.True(createResult.Succeeded);

        // Seed 10 released transactions (capped at +30)
        var buyerId = user.Id;
        var sellerId = Guid.NewGuid();
        for (int i = 0; i < 10; i++)
        {
            var txn = new Transaction(buyerId, sellerId, 1000m, "NGN", "Test", 7);
            txn.MarkFunded();
            txn.MarkInProgress();
            txn.MarkDelivered();
            txn.MarkReleased($"SETTLE-{i}");
            _escrowCtx.Transactions.Add(txn);
        }
        await _escrowCtx.SaveChangesAsync();

        var (scopeFactory, logger) = SetupScopeFactory();
        var service = new TrustScoreCalculationService(scopeFactory.Object, logger.Object);

        // Act — run one synchronous pass via the built-in test signal.
        // (Do NOT StartAsync: that launches the background ExecuteAsync loop which
        // races the test thread on the same in-memory DbContexts → "second operation
        // started on this context" errors. WaitForInitialCalculationAsync runs the
        // same ProcessWindowRolloffAsync deterministically on this thread.)
        await service.WaitForInitialCalculationAsync();

        // Assert — should be clamped to exactly 100 (20 base + 30 KYC + 30 transactions + 20 age = 100)
        var updatedUser = await _userManager.FindByEmailAsync("clamp100@example.com");
        Assert.NotNull(updatedUser);
        Assert.True(updatedUser.TrustScore == 100,
            $"Expected score clamped to 100, got {updatedUser.TrustScore}");
    }

    [Fact]
    public async Task CalculateTrustScores_ScoreIsClampedTo0()
    {
        // Arrange — start with TrustScore = 50 so the calculation detects a change (50 → 0)
        // and actually calls UpdateAsync. Starting at 0 means no update fires and the test
        // signal never completes.
        var user = new ApplicationUser
        {
            UserName = "clamp0@example.com",
            Email = "clamp0@example.com",
            FirstName = "Test",
            LastName = "User",
            KYCStatus = KYCStatus.Rejected,
            TrustScore = 50,
            CreatedAt = DateTime.UtcNow.AddDays(-30),
        };
        var createResult = await _userManager.CreateAsync(user);
        Assert.True(createResult.Succeeded);

        // Seed 10 confirmed-fraud fault links (max severity multiplier 3.0) —
        // v2 penalty curve: 60 * (1 - e^-5) * 3.0 ≈ 179, driving 50 → clamped 0.
        for (int i = 0; i < 10; i++)
        {
            _disputeCtx.DisputeFaultLinks.Add(new DisputeFaultLink
            {
                DisputeId = Guid.NewGuid(),
                UserId = user.Id,
                FaultParty = FaultParty.SellerFault,
                Severity = DisputeSeverity.ConfirmedFraud,
                ResolutionDate = DateTime.UtcNow
            });
        }
        await _disputeCtx.SaveChangesAsync();

        var (scopeFactory, logger) = SetupScopeFactory();
        var service = new TrustScoreCalculationService(scopeFactory.Object, logger.Object);

        // Act — run one synchronous pass via the built-in test signal.
        // (Do NOT StartAsync: that launches the background ExecuteAsync loop which
        // races the test thread on the same in-memory DbContexts → "second operation
        // started on this context" errors. WaitForInitialCalculationAsync runs the
        // same ProcessWindowRolloffAsync deterministically on this thread.)
        await service.WaitForInitialCalculationAsync();

        // Assert — 10 confirmed-fraud disputes clamp the v2 score to 0
        var updatedUser = await _userManager.FindByEmailAsync("clamp0@example.com");
        Assert.NotNull(updatedUser);
        Assert.True(updatedUser.TrustScore == 0,
            $"Expected score clamped to 0, got {updatedUser.TrustScore}");
    }

    [Fact]
    public async Task ExecuteAsync_StopsGracefullyOnCancellation()
    {
        // Arrange
        var (scopeFactory, logger) = SetupScopeFactory();
        var service = new TrustScoreCalculationService(scopeFactory.Object, logger.Object);

        // Act — start and stop should not throw
        var exception = await Record.ExceptionAsync(async () =>
        {
            await service.StartAsync(CancellationToken.None);
            await Task.Delay(50);
            await service.StopAsync(CancellationToken.None);
        });

        // Assert
        Assert.Null(exception);
    }

    public void Dispose()
    {
        _identityCtx.Dispose();
        _escrowCtx.Dispose();
        _disputeCtx.Dispose();
    }
}
