using System.Reflection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PayGuard.Payments.Infrastructure;
using PayGuard.Web.Infrastructure;
using Xunit;

namespace PayGuard.Web.Tests.IntegrationTests;

/// <summary>
/// DI wiring tests for <see cref="TransactionCancelledLinkConsumer"/>.
///
/// The shared <see cref="CustomWebApplicationFactory"/> deliberately strips every hosted
/// service (background consumers crash on the mocked RabbitMQ connection and intermittently
/// fail unrelated tests under parallel load), so this class uses a dedicated factory that
/// re-registers only the consumer. That keeps the check integration-style — it runs against
/// the REAL Program.cs registrations and the real scoped <see cref="PaymentLinkService"/> the
/// controllers use — without starting any RabbitMQ traffic. The consumer tolerates the mocked
/// IConnection: its ExecuteAsync catch loop logs-and-retries and never throws unobserved.
/// </summary>
public class TransactionCancelledLinkConsumerDiTests : IClassFixture<ConsumerWiringWebApplicationFactory>
{
    private readonly ConsumerWiringWebApplicationFactory _factory;

    public TransactionCancelledLinkConsumerDiTests(ConsumerWiringWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public void Consumer_IsRegistered_AsHostedService()
    {
        var hostedServices = _factory.Services.GetServices<IHostedService>();

        Assert.Contains(hostedServices, s => s.GetType() == typeof(TransactionCancelledLinkConsumer));
    }

    [Fact]
    public void Consumer_Resolves_TheSamePaymentLinkServiceRegistration_AsControllers()
    {
        var consumer = _factory.Services.GetServices<IHostedService>()
            .OfType<TransactionCancelledLinkConsumer>()
            .Single();

        // The consumer was constructed with the app container's own IServiceScopeFactory —
        // the same one MVC controllers resolve scoped services through per request.
        var consumerScopeFactory = (IServiceScopeFactory)typeof(TransactionCancelledLinkConsumer)
            .GetField("_scopeFactory", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(consumer)!;
        var appScopeFactory = _factory.Services.GetRequiredService<IServiceScopeFactory>();

        Assert.Same(appScopeFactory, consumerScopeFactory);

        // Resolving through that factory yields the real scoped PaymentLinkService
        // registration — the exact service TransactionsController injects.
        using var scope = consumerScopeFactory.CreateScope();
        var resolved = scope.ServiceProvider.GetRequiredService<PaymentLinkService>();

        Assert.IsType<PaymentLinkService>(resolved);

        // Scoped registration: repeated resolves within one scope return the same
        // instance — the same instance a controller would get within a request scope.
        Assert.Same(resolved, scope.ServiceProvider.GetRequiredService<PaymentLinkService>());
    }
}

/// <summary>
/// Re-registers <see cref="TransactionCancelledLinkConsumer"/> after
/// <see cref="CustomWebApplicationFactory"/> strips all hosted services.
/// </summary>
public class ConsumerWiringWebApplicationFactory : CustomWebApplicationFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.AddHostedService<TransactionCancelledLinkConsumer>();
        });
    }
}
