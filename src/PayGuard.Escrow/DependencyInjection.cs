using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using PayGuard.Escrow.Application;
using PayGuard.Escrow.Domain;
using PayGuard.Escrow.Infrastructure;
using PayGuard.Escrow.Services;
using PayGuard.Shared.Abstractions;
using RabbitMQ.Client;

namespace PayGuard.Escrow;

public static class DependencyInjection
{
    public static IServiceCollection AddEscrowModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Pooled: contexts are stateless (single options ctor) — see Identity DI note.
        services.AddDbContextPool<EscrowDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default"),
                    o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
                .AddInterceptors(new PayGuard.Shared.Infrastructure.NullByteSanitizingInterceptor())
                .ConfigureWarnings(w => w.Ignore(
                    Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));

        services.AddSingleton<IBondCalculator, BondCalculator>();
        services.AddScoped<EscrowRepository>();
        services.AddScoped<EscrowService>();
        services.AddScoped<FraudDetectionService>();
        services.AddScoped<DeliveryService>();
        services.AddScoped<BondSettlementService>();
        services.AddScoped<PaymentReconciliationService>();

        // IVR Delivery Verification Services
        services.AddSingleton<PinSplitService>();
        services.AddSingleton<MockIvrGateway>();

        // Africa's Talking Voice gateway (primary IVR provider)
        services.AddHttpClient("AfricaTalkingVoice", client =>
        {
            client.BaseAddress = new Uri("https://voice.africastalking.com");
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.Add("Accept", "application/json");
        });
        services.AddSingleton<AfricaTalkingVoiceGateway>(sp =>
        {
            var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
            var logger = sp.GetRequiredService<ILogger<AfricaTalkingVoiceGateway>>();
            var cfg = configuration;
            return new AfricaTalkingVoiceGateway(
                httpClientFactory.CreateClient("AfricaTalkingVoice"),
                logger,
                cfg["AfricaTalking:Username"] ?? "sandbox",
                cfg["AfricaTalking:ApiKey"] ?? string.Empty,
                cfg["AfricaTalking:VoicePhoneNumber"] ?? "+234000000000");
        });

        // Twilio Voice gateway (backup IVR provider)
        services.AddHttpClient("TwilioVoice", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddSingleton<TwilioVoiceGateway>(sp =>
        {
            var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
            var logger = sp.GetRequiredService<ILogger<TwilioVoiceGateway>>();
            var cfg = configuration;
            return new TwilioVoiceGateway(
                httpClientFactory.CreateClient("TwilioVoice"),
                logger,
                cfg["Twilio:AccountSid"] ?? string.Empty,
                cfg["Twilio:AuthToken"] ?? string.Empty,
                cfg["Twilio:FromPhoneNumber"] ?? "+15005550006");
        });

        // Asterisk Voice gateway (self-hosted IVR lab — announce-only voice OTP).
        // Queues atomic .call files into the shared Asterisk spool; switch it active via
        // Admin → Adapters → IVR (provider "asterisk"). Requires the payguard-asterisk
        // compose service AND the asterisk_spool volume mounted into this container.
        services.AddSingleton<AsteriskIvrGateway>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<AsteriskIvrGateway>>();
            var overrides = configuration.GetSection("Asterisk:EndpointOverrides")
                .Get<Dictionary<string, string>>() ?? new Dictionary<string, string>();
            int.TryParse(configuration["Asterisk:MaxRetries"], out var maxRetries);
            int.TryParse(configuration["Asterisk:RetryTimeSeconds"], out var retryTime);
            int.TryParse(configuration["Asterisk:WaitTimeSeconds"], out var waitTime);
            return new AsteriskIvrGateway(
                logger,
                configuration["Asterisk:SpoolDirectory"] ?? "/var/spool/asterisk/outgoing",
                configuration["Asterisk:DefaultEndpoint"] ?? "rider-phone",
                overrides,
                configuration["Asterisk:FromDisplayNumber"] ?? "+2348000000000",
                maxRetries >= 0 ? maxRetries : 1,  // unset → 1 (dial + 1 retry); explicit 0 allowed (dial once)
                retryTime > 0 ? retryTime : 30,
                waitTime > 0 ? waitTime : 25);
        });

        // Asterisk WebRTC Voice gateway (in-browser rider verification — no softphone install).
        // Identical spool mechanics to the SIP lab, but dials the WSS/WebRTC endpoint by default.
        services.AddSingleton<AsteriskWebRtcGateway>(sp =>
        {
            var logger = sp.GetRequiredService<ILogger<AsteriskWebRtcGateway>>();
            var overrides = configuration.GetSection("Asterisk:EndpointOverrides")
                .Get<Dictionary<string, string>>() ?? new Dictionary<string, string>();
            int.TryParse(configuration["Asterisk:MaxRetries"], out var maxRetries);
            int.TryParse(configuration["Asterisk:RetryTimeSeconds"], out var retryTime);
            int.TryParse(configuration["Asterisk:WaitTimeSeconds"], out var waitTime);
            return new AsteriskWebRtcGateway(
                logger,
                configuration["Asterisk:SpoolDirectory"] ?? "/var/spool/asterisk/outgoing",
                overrides,
                configuration["Asterisk:FromDisplayNumber"] ?? "+2348000000000",
                maxRetries >= 0 ? maxRetries : 1,
                retryTime > 0 ? retryTime : 30,
                waitTime > 0 ? waitTime : 25,
                webRtcEndpoint: configuration["Asterisk:WebRtcEndpoint"]);
        });

        // Register all IIvrGateway implementations for the adapter selector pattern.
        // The adapter selector uses IEnumerable<IIvrGateway> to get all registered gateways.
        // IMPORTANT: Mock is registered LAST so that non-IEnumerable resolution returns Mock by default.
        // The AdminApi/Web Program.cs wires IAdapterSelector<IIvrGateway> to enable runtime switching.
        services.AddSingleton<IIvrGateway>(sp => sp.GetRequiredService<AfricaTalkingVoiceGateway>());
        services.AddSingleton<IIvrGateway>(sp => sp.GetRequiredService<TwilioVoiceGateway>());
        services.AddSingleton<IIvrGateway>(sp => sp.GetRequiredService<AsteriskIvrGateway>());
        services.AddSingleton<IIvrGateway>(sp => sp.GetRequiredService<AsteriskWebRtcGateway>());
        services.AddSingleton<IIvrGateway>(sp => sp.GetRequiredService<MockIvrGateway>());

        services.AddScoped<IvrRateLimiter>();
        services.AddScoped<EscrowRuleOverrideService>();

        // IVR recording storage — downloads from provider URL and stores in MinIO.
        // The named client is used by IvrRecordingService to download recordings from
        // the telephony provider (Africa's Talking / Twilio) before re-uploading to MinIO.
        services.AddHttpClient("IvrRecordingDownload", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(60);
        });
        services.AddScoped<IvrRecordingService>();

        // RabbitMQ event bus — connection and bus are singletons.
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

            return factory.CreateConnectionAsync()
                .GetAwaiter().GetResult();
        });
        // RabbitMQ is the only production event transport. The in-memory and mock buses
        // are intentionally not registered here; tests replace IEventBus explicitly.
        //
        // In rabbitmq mode the outbox decorator wraps the raw bus: events are committed to
        // escrow.queued_domain_events in the SAME transaction as the state change they announce,
        // and DomainEventOutboxWorker drains whatever the broker publish missed (§9 — the direct
        // post-commit publish could lose an event to a crash or an outage). The worker publishes
        // through IEventPublisher (raw), never through IEventBus, so a redrive cannot re-queue.
        var eventBusMode = configuration["EventBus:Mode"] ?? "rabbitmq";
        if (!eventBusMode.Equals("rabbitmq", StringComparison.OrdinalIgnoreCase))
        {
            services.AddSingleton<IEventBus>(sp =>
                eventBusMode.Equals("mock", StringComparison.OrdinalIgnoreCase)
                    ? sp.GetRequiredService<MockEventBus>()
                    : sp.GetRequiredService<InMemoryEventBus>());
            services.AddSingleton<InMemoryEventBus>();
            services.AddSingleton<MockEventBus>();
        }
        else
        {
            services.AddSingleton<RabbitMqEventBus>();
            services.AddSingleton<IEventPublisher>(sp => sp.GetRequiredService<RabbitMqEventBus>());
            services.AddScoped<IEventBus>(sp => new OutboxEventBus(
                sp.GetRequiredService<RabbitMqEventBus>(),
                sp.GetRequiredService<EscrowDbContext>(),
                sp.GetRequiredService<ILogger<OutboxEventBus>>()));
            services.AddHostedService<DomainEventOutboxWorker>();
        }

        // Background services
        services.AddHostedService<TransactionAutoCancelService>();
        services.AddHostedService<TransactionAutoReleaseService>();
        services.AddHostedService<TransactionEventConsumer>();
        services.AddHostedService<DeliveryOverdueCheckService>();
        services.AddHostedService<ReturnDeadlineCheckService>();
        services.AddHostedService<RiderReputationRollupService>();
        services.AddHostedService<IvrRecordingCleanupService>();
        services.AddHostedService<PaymentOperationExecutorService>();
        services.AddHostedService<LedgerSweepService>();

        return services;
    }
}
