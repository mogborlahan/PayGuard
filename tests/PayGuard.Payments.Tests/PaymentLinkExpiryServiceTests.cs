using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using PayGuard.Payments.Application;
using PayGuard.Payments.Domain;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Abstractions;

namespace PayGuard.Payments.Tests;

public class PaymentLinkExpiryServiceTests : IDisposable
{
    private readonly PaymentDbContext _ctx;
    private readonly IPaymentLinkRepository _repo;
    private readonly PaymentLinkService _service;
    private readonly Mock<IServiceScopeFactory> _scopeFactory;
    private readonly Mock<IServiceScope> _scope;
    private readonly Mock<IServiceProvider> _serviceProvider;
    private readonly Mock<ILogger<PaymentLinkExpiryService>> _logger;

    private static readonly Guid SellerUserId = Guid.NewGuid();

    public PaymentLinkExpiryServiceTests()
    {
        var dbName = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<PaymentDbContext>()
            .UseInMemoryDatabase(databaseName: dbName)
            .Options;
        _ctx = new PaymentDbContext(options);
        _repo = new PaymentLinkRepository(_ctx);
        var configuration = new Mock<IConfiguration>();
        configuration.Setup(c => c["PaymentLink:SigningKey"]).Returns("test-signing-key-for-unit-tests");
        var configProvider = new AdapterConfigurationProvider(_ => Task.FromResult<string?>(null));
        _service = new PaymentLinkService(_repo, Mock.Of<IEventBus>(), configuration.Object, configProvider, Mock.Of<ILogger<PaymentLinkService>>());

        _scopeFactory = new Mock<IServiceScopeFactory>();
        _scope = new Mock<IServiceScope>();
        _serviceProvider = new Mock<IServiceProvider>();
        _logger = new Mock<ILogger<PaymentLinkExpiryService>>();

        _scopeFactory.Setup(sf => sf.CreateScope()).Returns(_scope.Object);
        _scope.Setup(s => s.ServiceProvider).Returns(_serviceProvider.Object);
        _serviceProvider.Setup(sp => sp.GetService(typeof(PaymentLinkService))).Returns(_service);
    }

    private PaymentLink CreateLink(DateTime expiresAt)
    {
        var link = new PaymentLink(SellerUserId, "Test Item", "Test item description", "Electronics", 1, 1000m, "NGN", expiresAt, 48);
        _ctx.PaymentLinks.Add(link);
        _ctx.SaveChanges();
        return link;
    }

    [Fact]
    public async Task ExecuteAsync_WhenNoExpiredLinks_DoesNothing()
    {
        // Arrange
        var service = new PaymentLinkExpiryService(_scopeFactory.Object, _logger.Object);

        // Act — start and immediately stop
        await service.StartAsync(CancellationToken.None);
        await Task.Delay(100);
        await service.StopAsync(CancellationToken.None);

        // Assert — no exception, nothing expired
        var allLinks = await _ctx.PaymentLinks.ToListAsync();
        Assert.All(allLinks, l => Assert.NotEqual(PaymentLinkStatus.Expired, l.Status));
    }

    [Fact]
    public async Task ExecuteAsync_WhenExpiredLinkExists_ExpiresIt()
    {
        // Arrange — seed an expired link (created 2 days ago, expires in 1 day from creation)
        var link = CreateLink(DateTime.UtcNow.AddDays(-1)); // already expired

        var service = new PaymentLinkExpiryService(_scopeFactory.Object, _logger.Object);

        // Act
        await service.StartAsync(CancellationToken.None);
        await Task.Delay(500);
        await service.StopAsync(CancellationToken.None);

        // Assert
        var processedLink = await _ctx.PaymentLinks.FindAsync(link.Id);
        Assert.NotNull(processedLink);
        Assert.Equal(PaymentLinkStatus.Expired, processedLink!.Status);
    }

    [Fact]
    public async Task ExecuteAsync_WhenMultipleExpired_ExpiresAll()
    {
        // Arrange — seed 3 expired links
        var link1 = CreateLink(DateTime.UtcNow.AddDays(-1));
        var link2 = CreateLink(DateTime.UtcNow.AddDays(-2));
        var link3 = CreateLink(DateTime.UtcNow.AddDays(-3));

        var service = new PaymentLinkExpiryService(_scopeFactory.Object, _logger.Object);

        // Act
        await service.StartAsync(CancellationToken.None);
        await Task.Delay(500);
        await service.StopAsync(CancellationToken.None);

        // Assert — all 3 should be expired
        var expiredCount = await _ctx.PaymentLinks.CountAsync(l => l.Status == PaymentLinkStatus.Expired);
        Assert.Equal(3, expiredCount);
    }

    [Fact]
    public async Task ExecuteAsync_SkipsActiveNonExpiredLinks()
    {
        // Arrange — 1 expired + 1 valid
        var expired = CreateLink(DateTime.UtcNow.AddDays(-1)); // expired
        var valid = CreateLink(DateTime.UtcNow.AddDays(30));   // valid for 30 more days

        var service = new PaymentLinkExpiryService(_scopeFactory.Object, _logger.Object);

        // Act
        await service.StartAsync(CancellationToken.None);
        await Task.Delay(500);
        await service.StopAsync(CancellationToken.None);

        // Assert — only expired doc should be marked
        var expiredLinks = await _ctx.PaymentLinks
            .Where(l => l.Status == PaymentLinkStatus.Expired).ToListAsync();
        Assert.Contains(expiredLinks, l => l.Id == expired.Id);
        Assert.DoesNotContain(expiredLinks, l => l.Id == valid.Id);
    }

    [Fact]
    public async Task ExecuteAsync_StopsGracefullyOnCancellation()
    {
        // Arrange
        var service = new PaymentLinkExpiryService(_scopeFactory.Object, _logger.Object);

        // Act — start and immediately stop should not throw
        await service.StartAsync(CancellationToken.None);
        await Task.Delay(50);
        var stopTask = service.StopAsync(CancellationToken.None);
        await stopTask;

        // Assert
        Assert.True(stopTask.IsCompletedSuccessfully);
    }

    public void Dispose()
    {
        _ctx.Dispose();
    }
}
