using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Abstractions;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Shared.Abstractions;
using RabbitMQ.Client;

namespace PayGuard.Escrow;

public static class DependencyInjection
{
    public static IServiceCollection AddEscrowModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddDbContext<EscrowDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default")));

        services.AddScoped<IEscrowRepository, EscrowRepository>();
        services.AddScoped<IEscrowService, EscrowService>();
        services.AddScoped<IFraudDetectionService, FraudDetectionService>();

        // RabbitMQ event bus — connection and bus are singletons.
        // RabbitMQ.Client 7.x is async-only; GetAwaiter().GetResult() is safe here
        // because DI factory lambdas run on a thread-pool thread with no SynchronizationContext.
        services.AddSingleton<IConnection>(sp =>
        {
            var config = configuration.GetConnectionString("RabbitMQ");
            if (string.IsNullOrEmpty(config))
                config = "amqp://localhost:5672";

            var factory = new ConnectionFactory
            {
                Uri = new Uri(config),
                AutomaticRecoveryEnabled = true,
                NetworkRecoveryInterval = TimeSpan.FromSeconds(10)
            };

            return factory.CreateConnectionAsync()
                .GetAwaiter().GetResult();
        });
        services.AddSingleton<IEventBus, RabbitMqEventBus>();

        // Channel setup wrapper (isolates non-mockable RabbitMQ extension methods)
        services.AddSingleton<IChannelSetup, RabbitMqChannelSetup>();

        // Background services for transaction lifecycle management
        services.AddHostedService<TransactionAutoCancelService>();
        services.AddHostedService<TransactionAutoReleaseService>();

        // Consumer that dispatches notifications based on transaction events
        services.AddHostedService<TransactionEventConsumer>();

        return services;
    }
}
