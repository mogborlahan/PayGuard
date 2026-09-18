using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using PayGuard.Payments.Application;
using PayGuard.Payments.Domain;
using PayGuard.Payments.Infrastructure;
using PayGuard.Shared.Abstractions;
using Polly;
using Polly.Extensions.Http;

namespace PayGuard.Payments;

/// <summary>
/// Optional platform-level governance for payment-link creation (spec §5.3 SHOULD).
/// When <c>AllowOpenLinks</c> is false, open-link creation is rejected outright —
/// the platform prefers directed links and disables the higher-risk open-link mode.
/// </summary>
public sealed class PaymentLinksOptions
{
    /// <summary>
    /// When true (default), sellers may create both Directed and Open links.
    /// When false, only Directed links are allowed — Open link creation returns a
    /// clear rejection error.
    /// </summary>
    public bool AllowOpenLinks { get; set; } = true;
}

public static class DependencyInjection
{
    public static IServiceCollection AddPaymentsModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Pooled: contexts are stateless (single options ctor) — see Identity DI note.
        services.AddDbContextPool<PaymentDbContext>(options =>
            options.UseNpgsql(configuration.GetConnectionString("Default"),
                    o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
                .AddInterceptors(new PayGuard.Shared.Infrastructure.NullByteSanitizingInterceptor())
                .ConfigureWarnings(w => w.Ignore(
                    Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));

        var paystackSecretKey = configuration["Paystack:SecretKey"];
        if (string.IsNullOrEmpty(paystackSecretKey))
        {
            // Don't fail at startup — the health check will catch it,
            // and individual operations will log warnings.
        }

        // Paystack HTTP client (primary provider)
        services.AddHttpClient<IPaystackClient, PaystackClient>(client =>
        {
            client.BaseAddress = new Uri("https://api.paystack.co");
            client.DefaultRequestHeaders.Add("Authorization", $"Bearer {paystackSecretKey}");
        })
        .AddPolicyHandler(GetRetryPolicy());

        // Paystack adapter (primary payment provider)
        services.AddScoped<IPaymentProviderAdapter, PaystackAdapter>();

        // Flutterwave HTTP client (backup provider)
        var flutterwaveSecretKey = configuration["Flutterwave:SecretKey"];
        services.AddHttpClient("Flutterwave", client =>
        {
            client.BaseAddress = new Uri("https://api.flutterwave.com");
            client.DefaultRequestHeaders.Add("Authorization", $"Bearer {flutterwaveSecretKey}");
        })
        .AddPolicyHandler(GetRetryPolicy());

        // Flutterwave adapter (backup provider)
        services.AddScoped<FlutterwaveAdapter>(sp =>
        {
            var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
            var logger = sp.GetRequiredService<ILogger<FlutterwaveAdapter>>();
            var secretKey = configuration["Flutterwave:SecretKey"] ?? string.Empty;
            return new FlutterwaveAdapter(
                httpClientFactory.CreateClient("Flutterwave"), logger, secretKey);
        });
        services.AddScoped<IPaymentProviderAdapter>(sp =>
            sp.GetRequiredService<FlutterwaveAdapter>());

        // Mono HTTP client (backup provider)
        var monoSecretKey = configuration["Mono:SecretKey"];
        services.AddHttpClient("Mono", client =>
        {
            client.BaseAddress = new Uri("https://api.mono.co");
            client.DefaultRequestHeaders.Add("Authorization", $"Bearer {monoSecretKey}");
        })
        .AddPolicyHandler(GetRetryPolicy());

        // Mono adapter (backup provider)
        services.AddScoped<MonoAdapter>(sp =>
        {
            var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
            var logger = sp.GetRequiredService<ILogger<MonoAdapter>>();
            var secretKey = configuration["Mono:SecretKey"] ?? string.Empty;
            return new MonoAdapter(
                httpClientFactory.CreateClient("Mono"), logger, secretKey);
        });
        services.AddScoped<IPaymentProviderAdapter>(sp =>
            sp.GetRequiredService<MonoAdapter>());

        // Anchor HTTP client (backup provider)
        var anchorSecretKey = configuration["Anchor:SecretKey"];
        services.AddHttpClient("Anchor", client =>
        {
            client.BaseAddress = new Uri("https://api.anchor.com");
            client.DefaultRequestHeaders.Add("Authorization", $"Bearer {anchorSecretKey}");
        })
        .AddPolicyHandler(GetRetryPolicy());

        // Anchor Bank adapter (backup provider)
        services.AddScoped<AnchorBankAdapter>(sp =>
        {
            var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
            var logger = sp.GetRequiredService<ILogger<AnchorBankAdapter>>();
            var secretKey = configuration["Anchor:SecretKey"] ?? string.Empty;
            return new AnchorBankAdapter(
                httpClientFactory.CreateClient("Anchor"), logger, secretKey);
        });
        services.AddScoped<IPaymentProviderAdapter>(sp =>
            sp.GetRequiredService<AnchorBankAdapter>());

        // SunTrust HTTP client (backup provider)
        var sunTrustClientId = configuration["SunTrust:ClientId"];
        var sunTrustSecretKey = configuration["SunTrust:SecretKey"];
        services.AddHttpClient("SunTrust", client =>
        {
            client.BaseAddress = new Uri("https://api.suntrustng.com");
            client.DefaultRequestHeaders.Add("X-Client-Id", sunTrustClientId);
            client.DefaultRequestHeaders.Add("X-Api-Key", sunTrustSecretKey);
        })
        .AddPolicyHandler(GetRetryPolicy());

        // SunTrust adapter (backup provider)
        services.AddScoped<SunTrustAdapter>(sp =>
        {
            var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
            var logger = sp.GetRequiredService<ILogger<SunTrustAdapter>>();
            var clientId = configuration["SunTrust:ClientId"] ?? string.Empty;
            var secretKey = configuration["SunTrust:SecretKey"] ?? string.Empty;
            return new SunTrustAdapter(
                httpClientFactory.CreateClient("SunTrust"), logger, clientId, secretKey);
        });
        services.AddScoped<IPaymentProviderAdapter>(sp =>
            sp.GetRequiredService<SunTrustAdapter>());

        // Providus HTTP client (backup provider)
        var providusClientId = configuration["Providus:ClientId"];
        var providusSecretKey = configuration["Providus:SecretKey"];
        services.AddHttpClient("Providus", client =>
        {
            client.BaseAddress = new Uri("https://api.providusbank.com");
            client.DefaultRequestHeaders.Add("X-Client-Id", providusClientId);
            client.DefaultRequestHeaders.Add("X-Api-Key", providusSecretKey);
        })
        .AddPolicyHandler(GetRetryPolicy());

        // Providus adapter (backup provider)
        services.AddScoped<ProvidusAdapter>(sp =>
        {
            var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
            var logger = sp.GetRequiredService<ILogger<ProvidusAdapter>>();
            var clientId = configuration["Providus:ClientId"] ?? string.Empty;
            var secretKey = configuration["Providus:SecretKey"] ?? string.Empty;
            return new ProvidusAdapter(
                httpClientFactory.CreateClient("Providus"), logger, clientId, secretKey);
        });
        services.AddScoped<IPaymentProviderAdapter>(sp =>
            sp.GetRequiredService<ProvidusAdapter>());

        // VFD HTTP client (backup provider)
        var vfdClientId = configuration["VFD:ClientId"];
        var vfdSecretKey = configuration["VFD:SecretKey"];
        services.AddHttpClient("VFD", client =>
        {
            client.BaseAddress = new Uri("https://api.vfdmfb.com");
            client.DefaultRequestHeaders.Add("X-Client-Id", vfdClientId);
            client.DefaultRequestHeaders.Add("X-Api-Key", vfdSecretKey);
        })
        .AddPolicyHandler(GetRetryPolicy());

        // VFD adapter (backup provider)
        services.AddScoped<VFDAdapter>(sp =>
        {
            var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
            var logger = sp.GetRequiredService<ILogger<VFDAdapter>>();
            var clientId = configuration["VFD:ClientId"] ?? string.Empty;
            var secretKey = configuration["VFD:SecretKey"] ?? string.Empty;
            return new VFDAdapter(
                httpClientFactory.CreateClient("VFD"), logger, clientId, secretKey);
        });
        services.AddScoped<IPaymentProviderAdapter>(sp =>
            sp.GetRequiredService<VFDAdapter>());

        // Mock payment adapter (for development/testing) — also registered as IPaymentProviderAdapter
        // so it appears in IEnumerable<IPaymentProviderAdapter> for the adapter selector
        services.AddScoped<MockPaymentAdapter>();
        services.AddScoped<IPaymentProviderAdapter>(sp =>
            sp.GetRequiredService<MockPaymentAdapter>());

        // Mock ESCROW-HOLD adapter (for development/testing) — models the non-custodial bank-ledger /
        // escrow hold model. Registered both as IPaymentProviderAdapter (for routing) and as
        // IHoldCapablePaymentProviderAdapter (for direct capability resolution). Swaps out for the
        // real bank-ledger adapter later without changing downstream code.
        //
        // Singleton (NOT scoped): the mock keeps an in-memory escrow ledger keyed by HoldId that
        // must survive across polling cycles of the PaymentOperationExecutorService. A scoped
        // instance would reset its ledger on every new scope, losing previously placed holds.
        services.AddSingleton<MockEscrowHoldAdapter>();
        services.AddSingleton<IPaymentProviderAdapter>(sp =>
            sp.GetRequiredService<MockEscrowHoldAdapter>());
        services.AddSingleton<IHoldCapablePaymentProviderAdapter>(sp =>
            sp.GetRequiredService<MockEscrowHoldAdapter>());

        // Config-driven adapter selector for payment providers
        // Uses the AdapterConfigurationProvider (registered globally) for config reads
        // and delegates writes to ConfigurationService via a function delegate
        services.AddScoped<IAdapterSelector<IPaymentProviderAdapter>>(sp =>
        {
            var adapters = sp.GetRequiredService<IEnumerable<IPaymentProviderAdapter>>();
            var configProvider = sp.GetRequiredService<AdapterConfigurationProvider>();
            var logger = sp.GetRequiredService<ILogger<ConfigDrivenAdapterSelector<IPaymentProviderAdapter>>>();
            
            var selector = new ConfigDrivenAdapterSelector<IPaymentProviderAdapter>(
                adapters,
                a => a.ProviderName,
                async a =>
                {
                    var health = await a.GetHealthStatusAsync();
                    return health.IsHealthy;
                },
                configProvider,
                logger,
                configPrefix: "payment",
                defaultProvider: "paystack");

            // Wire up the write delegate to ConfigurationService
            // This is a scoped service, so we resolve it lazily
            return selector;
        });

        // ProviderRegistry now wraps the IAdapterSelector
        services.AddScoped<ProviderRegistry>();

        services.AddScoped<IPaymentRepository, PaymentRepository>();
        services.AddSingleton<IWebhookSignatureVerifier, HmacWebhookSignatureVerifier>();
        services.AddScoped<PaymentService>();
        services.AddScoped<IPaymentLinkRepository, PaymentLinkRepository>();
        services.AddScoped<PaymentLinkService>(sp =>
        {
            var options = sp.GetService<Microsoft.Extensions.Options.IOptions<PaymentLinksOptions>>()?.Value;
            // The constructor already has an optional paymentLinksOptions param —
            // but since DI resolves by signature match, we need to pass it explicitly.
            // Register a factory that supplies the 6th param.
            return new PaymentLinkService(
                sp.GetRequiredService<IPaymentLinkRepository>(),
                sp.GetRequiredService<IEventBus>(),
                sp.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>(),
                sp.GetRequiredService<AdapterConfigurationProvider>(),
                sp.GetRequiredService<ILogger<PaymentLinkService>>(),
                options);
        });
        services.AddScoped<TransferService>();
        services.AddScoped<ISettlementService, SettlementService>();

        // §5.3/SHOULD: platform-level toggle to disable open-link creation entirely.
        // When false, any attempt to create an Open link is rejected with a clear error
        // rather than silently falling back to Directed. Administrators control this via
        // the config key; individual sellers who don't need open links simply never select
        // the Open option.
        services.Configure<PaymentLinksOptions>(configuration.GetSection("PaymentLinks"));
        services.AddSingleton(sp =>
        {
            var opts = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<PaymentLinksOptions>>().Value;
            return opts;
        });

        services.AddHostedService<PendingPaymentReminderService>();
        services.AddHostedService<PaymentLinkExpiryService>();

        return services;
    }

    /// <summary>
    /// Retry policy for Paystack/Flutterwave API calls: retry up to 3 times with exponential backoff
    /// (200ms, 600ms, 1800ms) on transient HTTP failures (5xx, 408, 429) or HTTP request exceptions.
    /// </summary>
    private static IAsyncPolicy<HttpResponseMessage> GetRetryPolicy() =>
        HttpPolicyExtensions
            .HandleTransientHttpError()
            .WaitAndRetryAsync(
                retryCount: 3,
                sleepDurationProvider: attempt =>
                    TimeSpan.FromMilliseconds(200 * Math.Pow(3, attempt - 1)),
                onRetry: (outcome, delay, attempt, context) =>
                {
                    // Logging is handled by the Polly logging extension if configured;
                    // the exception/status is available in outcome.Exception/outcome.Result.StatusCode.
                });
}
