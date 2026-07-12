using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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

        services.AddScoped<EscrowRepository>();
        services.AddScoped<EscrowService>();
        services.AddScoped<FraudDetectionService>();

        // RabbitMQ event bus — connection and bus are singletons.
        // RabbitMQ.Client 7.x is async-only.
        // Resilient connection: retries with exponential backoff on startup,
        // then returns a connection with AutomaticRecoveryEnabled so transient
        // failures after startup are handled by the client library automatically.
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

            // Retry up to 5 times with exponential backoff (1s, 2s, 4s, 8s).
            // The first 4 failures are caught and retried; the 5th lets the exception propagate.
            var loggerFactory = sp.GetRequiredService<ILoggerFactory>();
            var logger = loggerFactory.CreateLogger("PayGuard.Escrow.RabbitMQ");

            for (int attempt = 1; attempt <= 4; attempt++)
            {
                try
                {
                    return factory.CreateConnectionAsync()
                        .GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    var delay = TimeSpan.FromSeconds(Math.Pow(2, attempt - 1));
                    logger.LogWarning(ex,
                        "RabbitMQ connection attempt {Attempt}/5 failed. Retrying in {Delay}s...",
                        attempt, delay.TotalSeconds);
                    Thread.Sleep(delay);
                }
            }

            // Final attempt — let it throw if truly unreachable
            return factory.CreateConnectionAsync()
                .GetAwaiter().GetResult();
        });
        services.AddSingleton<IEventBus, RabbitMqEventBus>();

        // Background services for transaction lifecycle management
        services.AddHostedService<TransactionAutoCancelService>();
        services.AddHostedService<TransactionAutoReleaseService>();

        // Consumer that dispatches notifications based on transaction events
        services.AddHostedService<TransactionEventConsumer>();

        return services;
    }
}
