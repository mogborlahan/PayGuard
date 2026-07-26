using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PayGuard.Admin.Application;
using PayGuard.AdminApi.Infrastructure;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Escrow.Services;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Abstractions;

namespace PayGuard.AdminApi.Tests.UnitTests;

/// <summary>
/// Failure injection tests for <see cref="DependencyHealthMonitor"/>.
/// 
/// These tests simulate each external dependency being unreachable, throwing exceptions,
/// or returning degraded health states — verifying that the monitor correctly detects
/// and reports degraded dependencies for the admin dashboard.
/// 
/// Covers the P1 "Failure injection testing" audit finding (item #12):
/// "Tests that simulate each external dependency being unreachable."
/// </summary>
public class DependencyHealthMonitorTests
{
    // ═════════════════════════════════════════════════════════════
    //  Helpers
    // ═════════════════════════════════════════════════════════════

    /// <summary>
    /// Builds a monitor whose configurable selector mocks all three adapter types.
    /// </summary>
    private static DependencyHealthMonitor BuildMonitor(
        Action<Mock<IAdapterSelector<IPaymentProviderAdapter>>>? configurePayment = null,
        Action<Mock<IAdapterSelector<IIdentityVendorAdapter>>?>? configureIdentity = null,
        Action<Mock<IAdapterSelector<IIvrGateway>>?>? configureIvr = null,
        IServiceScopeFactory? scopeFactory = null)
    {
        var paymentMock = new Mock<IAdapterSelector<IPaymentProviderAdapter>>();
        configurePayment?.Invoke(paymentMock);

        var identityMock = new Mock<IAdapterSelector<IIdentityVendorAdapter>>();
        configureIdentity?.Invoke(identityMock);

        var ivrMock = new Mock<IAdapterSelector<IIvrGateway>>();
        configureIvr?.Invoke(ivrMock);

        var logger = Mock.Of<ILogger<DependencyHealthMonitor>>();
        scopeFactory ??= Mock.Of<IServiceScopeFactory>();

        return new DependencyHealthMonitor(
            paymentMock.Object,
            identityMock.Object,
            ivrMock.Object,
            scopeFactory,
            logger);
    }

    /// <summary>
    /// Creates a mock scope factory that returns a scope whose service provider
    /// throws <see cref="InvalidOperationException"/> — simulating a DB failure.
    /// </summary>
    private static IServiceScopeFactory CreateFailingDbScopeFactory()
    {
        var scopeMock = new Mock<IServiceScope>();
        var spMock = new Mock<IServiceProvider>();
        spMock
            .Setup(sp => sp.GetService(typeof(EscrowDbContext)))
            .Throws(new InvalidOperationException("Cannot open database — PostgreSQL is unreachable"));
        scopeMock.Setup(s => s.ServiceProvider).Returns(spMock.Object);

        var factoryMock = new Mock<IServiceScopeFactory>();
        factoryMock.Setup(f => f.CreateScope()).Returns(scopeMock.Object);
        return factoryMock.Object;
    }

    /// <summary>
    /// Creates a mock scope factory that returns a healthy DB result.
    /// </summary>
    private static IServiceScopeFactory CreateHealthyDbScopeFactory()
    {
        var escrowDbMock = new Mock<EscrowDbContext>(
            new DbContextOptionsBuilder<EscrowDbContext>()
                .UseInMemoryDatabase($"healthy_db_{Guid.NewGuid()}")
                .Options);

        var scopeMock = new Mock<IServiceScope>();
        var spMock = new Mock<IServiceProvider>();
        spMock.Setup(sp => sp.GetService(typeof(EscrowDbContext))).Returns(escrowDbMock.Object);
        scopeMock.Setup(s => s.ServiceProvider).Returns(spMock.Object);

        var factoryMock = new Mock<IServiceScopeFactory>();
        factoryMock.Setup(f => f.CreateScope()).Returns(scopeMock.Object);
        return factoryMock.Object;
    }

    /// <summary>
    /// Returns a list of adapter provider infos with specific health statuses.
    /// </summary>
    private static List<AdapterProviderInfo> ProviderInfos(params (string name, bool healthy)[] providers)
    {
        return providers.Select((p, i) => new AdapterProviderInfo(
            p.name, true, i + 1, p.healthy,
            p.healthy ? "Healthy" : "Unhealthy — connection failed")).ToList();
    }

    // ═════════════════════════════════════════════════════════════
    //  1. All dependencies healthy — baseline
    // ═════════════════════════════════════════════════════════════

    [Fact]
    public async Task GetHealthStatusAsync_AllDependenciesHealthy_ReturnsNoDegraded()
    {
        // Arrange
        var monitor = BuildMonitor(
            configurePayment: m =>
            {
                m.Setup(x => x.GetAllAdapterInfos()).Returns(ProviderInfos(("paystack", true), ("flutterwave", true)));
                m.Setup(x => x.ActiveProviderName).Returns("paystack");
            },
            configureIdentity: m =>
            {
                m.Setup(x => x.GetAllAdapterInfos()).Returns(ProviderInfos(("prembly", true)));
                m.Setup(x => x.ActiveProviderName).Returns("prembly");
            },
            configureIvr: m =>
            {
                m.Setup(x => x.GetAllAdapterInfos()).Returns(ProviderInfos(("africa_talking", true)));
                m.Setup(x => x.ActiveProviderName).Returns("africa_talking");
            },
            scopeFactory: CreateHealthyDbScopeFactory());

        // Act
        var result = await monitor.GetHealthStatusAsync();

        // Assert
        Assert.False(result.HasDegradedDependencies);
        Assert.Equal(0, result.DegradedCount);
        Assert.True(result.TotalCount > 0);
    }

    // ═════════════════════════════════════════════════════════════
    //  2. Payment adapter unhealthy — fallback activated
    // ═════════════════════════════════════════════════════════════

    [Fact]
    public async Task GetHealthStatusAsync_PaymentAdapterDown_FallbackDetected()
    {
        // Arrange
        var monitor = BuildMonitor(
            configurePayment: m =>
            {
                m.Setup(x => x.GetAllAdapterInfos()).Returns(ProviderInfos(
                    ("paystack", false),
                    ("flutterwave", true)));
                m.Setup(x => x.ActiveProviderName).Returns("paystack");
            },
            configureIdentity: m =>
            {
                m.Setup(x => x.GetAllAdapterInfos()).Returns(ProviderInfos(("prembly", true)));
                m.Setup(x => x.ActiveProviderName).Returns("prembly");
            },
            configureIvr: m =>
            {
                m.Setup(x => x.GetAllAdapterInfos()).Returns(ProviderInfos(("africa_talking", true)));
                m.Setup(x => x.ActiveProviderName).Returns("africa_talking");
            },
            scopeFactory: CreateHealthyDbScopeFactory());

        // Act
        var result = await monitor.GetHealthStatusAsync();

        // Assert
        Assert.True(result.HasDegradedDependencies);
        Assert.True(result.DegradedCount >= 1);

        var paymentCategory = result.Dependencies.First(d => d.Category == "Payment");
        Assert.True(paymentCategory.IsFallbackActive);
        Assert.Contains("unhealthy", paymentCategory.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    // ═════════════════════════════════════════════════════════════
    //  3. All adapters throw exceptions — graceful degradation
    // ═════════════════════════════════════════════════════════════

    [Fact]
    public async Task GetHealthStatusAsync_AdaptersThrowExceptions_GracefulDegradation()
    {
        // Arrange
        var monitor = BuildMonitor(
            configurePayment: m =>
            {
                m.Setup(x => x.GetAllAdapterInfos()).Throws(
                    new HttpRequestException("Connection refused — payment gateway unreachable"));
            },
            configureIdentity: m =>
            {
                m.Setup(x => x.GetAllAdapterInfos()).Throws(
                    new TimeoutException("Identity provider timed out after 30s"));
            },
            configureIvr: m =>
            {
                m.Setup(x => x.GetAllAdapterInfos()).Throws(
                    new HttpRequestException("IVR gateway connection refused"));
            },
            scopeFactory: CreateFailingDbScopeFactory());

        // Act
        var result = await monitor.GetHealthStatusAsync();

        // Assert — all checks should fail gracefully without crashing
        Assert.True(result.HasDegradedDependencies);
        Assert.True(result.DegradedCount >= 3); // payment + identity + ivr

        var paymentCat = result.Dependencies.FirstOrDefault(d => d.Category == "Payment");
        Assert.NotNull(paymentCat);
        Assert.False(paymentCat.IsHealthy);
        Assert.Contains("Health check failed", paymentCat.ErrorMessage);

        var identityCat = result.Dependencies.FirstOrDefault(d => d.Category == "Identity");
        Assert.NotNull(identityCat);
        Assert.False(identityCat.IsHealthy);

        var infraCat = result.Dependencies.FirstOrDefault(d => d.Category == "Infrastructure");
        Assert.NotNull(infraCat);
        Assert.False(infraCat.IsHealthy);
    }

    // ═════════════════════════════════════════════════════════════
    //  4. Database unreachable — infrastructure degraded
    // ═════════════════════════════════════════════════════════════

    [Fact]
    public async Task GetHealthStatusAsync_DatabaseUnreachable_InfrastructureDegraded()
    {
        // Arrange — all adapters healthy, but scope factory throws
        var monitor = BuildMonitor(
            configurePayment: m =>
            {
                m.Setup(x => x.GetAllAdapterInfos()).Returns(ProviderInfos(("paystack", true)));
                m.Setup(x => x.ActiveProviderName).Returns("paystack");
            },
            configureIdentity: m =>
            {
                m.Setup(x => x.GetAllAdapterInfos()).Returns(ProviderInfos(("prembly", true)));
                m.Setup(x => x.ActiveProviderName).Returns("prembly");
            },
            configureIvr: m =>
            {
                m.Setup(x => x.GetAllAdapterInfos()).Returns(ProviderInfos(("africa_talking", true)));
                m.Setup(x => x.ActiveProviderName).Returns("africa_talking");
            },
            scopeFactory: CreateFailingDbScopeFactory());

        // Act
        var result = await monitor.GetHealthStatusAsync();

        // Assert
        Assert.True(result.HasDegradedDependencies);
        Assert.True(result.DegradedCount >= 1);

        var infra = result.Dependencies.FirstOrDefault(d => d.Category == "Infrastructure");
        Assert.NotNull(infra);
        Assert.False(infra.IsHealthy);
        Assert.Contains("PostgreSQL", infra.Name, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(infra.ErrorMessage);
    }

    // ═════════════════════════════════════════════════════════════
    //  5. Identity selector not configured — graceful skip
    // ═════════════════════════════════════════════════════════════

    [Fact]
    public async Task GetHealthStatusAsync_IdentitySelectorNull_ReportsNotConfigured()
    {
        // Arrange
        var monitor = new DependencyHealthMonitor(
            CreatePaymentMock(true).Object,
            null!, // identity selector explicitly null
            CreateIvrMock(true).Object,
            CreateHealthyDbScopeFactory(),
            Mock.Of<ILogger<DependencyHealthMonitor>>());

        // Act
        var result = await monitor.GetHealthStatusAsync();

        // Assert
        var identity = result.Dependencies.FirstOrDefault(d => d.Category == "Identity");
        Assert.NotNull(identity);
        Assert.False(identity.IsHealthy); // not configured => not healthy
        Assert.Contains("not configured", identity.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    // ═════════════════════════════════════════════════════════════
    //  6. IVR selector not configured — graceful skip
    // ═════════════════════════════════════════════════════════════

    [Fact]
    public async Task GetHealthStatusAsync_IvrSelectorNull_ReportsNotConfigured()
    {
        // Arrange
        var monitor = new DependencyHealthMonitor(
            CreatePaymentMock(true).Object,
            CreateIdentityMock(true).Object,
            null!, // IVR selector explicitly null
            CreateHealthyDbScopeFactory(),
            Mock.Of<ILogger<DependencyHealthMonitor>>());

        // Act
        var result = await monitor.GetHealthStatusAsync();

        // Assert
        var ivr = result.Dependencies.FirstOrDefault(d => d.Category == "Telephony");
        Assert.NotNull(ivr);
        Assert.False(ivr.IsHealthy);
        Assert.Contains("not configured", ivr.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }

    // ═════════════════════════════════════════════════════════════
    //  7. All but one provider unhealthy — partial degradation
    // ═════════════════════════════════════════════════════════════

    [Fact]
    public async Task GetHealthStatusAsync_MixedHealth_PartialDegradation()
    {
        // Arrange
        var monitor = BuildMonitor(
            configurePayment: m =>
            {
                m.Setup(x => x.GetAllAdapterInfos()).Returns(ProviderInfos(
                    ("paystack", true),   // healthy
                    ("flutterwave", false), // unhealthy
                    ("mock", false)));      // unhealthy
                m.Setup(x => x.ActiveProviderName).Returns("paystack");
            },
            configureIdentity: m =>
            {
                m.Setup(x => x.GetAllAdapterInfos()).Returns(ProviderInfos(
                    ("prembly", false))); // unhealthy
                m.Setup(x => x.ActiveProviderName).Returns("prembly");
            },
            configureIvr: m =>
            {
                m.Setup(x => x.GetAllAdapterInfos()).Returns(ProviderInfos(
                    ("africa_talking", true))); // healthy
                m.Setup(x => x.ActiveProviderName).Returns("africa_talking");
            },
            scopeFactory: CreateHealthyDbScopeFactory());

        // Act
        var result = await monitor.GetHealthStatusAsync();

        // Assert — 2 degraded out of 4 gateways: flutterwave + mock (payment sub-providers)
        // The overall payment category should be healthy because paystack is alive
        Assert.True(result.HasDegradedDependencies);

        var paymentCategory = result.Dependencies.First(d => d.Category == "Payment" && d.ActiveProvider != null);
        Assert.True(paymentCategory.IsHealthy); // paystack is alive
        Assert.False(paymentCategory.IsFallbackActive);
    }

    // ═════════════════════════════════════════════════════════════
    //  8. Cache returns same data within TTL
    // ═════════════════════════════════════════════════════════════

    [Fact]
    public async Task GetHealthStatusAsync_CacheReturnsSameDataWithinTtl()
    {
        // Arrange
        var callCount = 0;
        var paymentMock = new Mock<IAdapterSelector<IPaymentProviderAdapter>>();
        paymentMock.Setup(x => x.GetAllAdapterInfos())
            .Returns(() =>
            {
                callCount++;
                return ProviderInfos(("paystack", true));
            });
        paymentMock.Setup(x => x.ActiveProviderName).Returns("paystack");

        var monitor = new DependencyHealthMonitor(
            paymentMock.Object,
            CreateIdentityMock(true).Object,
            CreateIvrMock(true).Object,
            CreateHealthyDbScopeFactory(),
            Mock.Of<ILogger<DependencyHealthMonitor>>());

        // Act
        var first = await monitor.GetHealthStatusAsync();
        var second = await monitor.GetHealthStatusAsync(); // should use cache

        // Assert
        Assert.Equal(1, callCount); // only called once — second hit the cache
        Assert.False(first.HasDegradedDependencies);
        Assert.False(second.HasDegradedDependencies);
    }

    // ═════════════════════════════════════════════════════════════
    //  9. Cache hides recovery within TTL
    // ═════════════════════════════════════════════════════════════

    [Fact]
    public async Task GetHealthStatusAsync_CacheHidesRecoveryWithinTtl()
    {
        // Arrange — start with adapter being unhealthy
        var healthyFlag = false;
        var paymentMock = new Mock<IAdapterSelector<IPaymentProviderAdapter>>();
        paymentMock.Setup(x => x.GetAllAdapterInfos())
            .Returns(() => ProviderInfos(("paystack", healthyFlag)));
        paymentMock.Setup(x => x.ActiveProviderName).Returns("paystack");

        var monitor = new DependencyHealthMonitor(
            paymentMock.Object,
            CreateIdentityMock(true).Object,
            CreateIvrMock(true).Object,
            CreateHealthyDbScopeFactory(),
            Mock.Of<ILogger<DependencyHealthMonitor>>());

        // Act - first call captures unhealthy state
        var first = await monitor.GetHealthStatusAsync();
        Assert.False(first.Dependencies.First(d => d.Name == "paystack").IsHealthy);

        // Now recover — but cache hasn't expired yet (30s TTL)
        healthyFlag = true;

        // Second call returns cached data (still shows unhealthy)
        var second = await monitor.GetHealthStatusAsync();
        Assert.False(second.Dependencies.First(d => d.Name == "paystack").IsHealthy);
    }

    // ═════════════════════════════════════════════════════════════
    //  10. No adapters registered at all
    // ═════════════════════════════════════════════════════════════

    [Fact]
    public async Task GetHealthStatusAsync_NoAdaptersRegistered_StillReturnsResults()
    {
        // Arrange
        var monitor = new DependencyHealthMonitor(
            CreatePaymentMock(true, Array.Empty<AdapterProviderInfo>()).Object,
            CreateIdentityMock(false).Object,
            CreateIvrMock(false).Object,
            CreateFailingDbScopeFactory(),
            Mock.Of<ILogger<DependencyHealthMonitor>>());

        // Act
        var result = await monitor.GetHealthStatusAsync();

        // Assert
        Assert.True(result.HasDegradedDependencies);
        Assert.True(result.TotalCount > 0);
        // Should include payments (even if empty) and infrastructure
        Assert.Contains(result.Dependencies, d => d.Category == "Infrastructure");
    }

    // ═════════════════════════════════════════════════════════════
    //  Mock helpers
    // ═════════════════════════════════════════════════════════════

    private static Mock<IAdapterSelector<IPaymentProviderAdapter>> CreatePaymentMock(
        bool healthy, IReadOnlyList<AdapterProviderInfo>? infos = null)
    {
        var mock = new Mock<IAdapterSelector<IPaymentProviderAdapter>>();
        mock.Setup(x => x.GetAllAdapterInfos()).Returns(
            infos ?? ProviderInfos(("paystack", healthy)));
        mock.Setup(x => x.ActiveProviderName).Returns("paystack");
        return mock;
    }

    private static Mock<IAdapterSelector<IIdentityVendorAdapter>> CreateIdentityMock(bool healthy)
    {
        var mock = new Mock<IAdapterSelector<IIdentityVendorAdapter>>();
        mock.Setup(x => x.GetAllAdapterInfos()).Returns(ProviderInfos(("prembly", healthy)));
        mock.Setup(x => x.ActiveProviderName).Returns("prembly");
        return mock;
    }

    private static Mock<IAdapterSelector<IIvrGateway>> CreateIvrMock(bool healthy)
    {
        var mock = new Mock<IAdapterSelector<IIvrGateway>>();
        mock.Setup(x => x.GetAllAdapterInfos()).Returns(ProviderInfos(("africa_talking", healthy)));
        mock.Setup(x => x.ActiveProviderName).Returns("africa_talking");
        return mock;
    }
}
